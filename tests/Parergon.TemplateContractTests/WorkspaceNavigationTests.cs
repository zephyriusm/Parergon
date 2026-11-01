using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WorkspaceNavigationTests {
    [Fact]
    public Task Navigation_preserves_photo_instance_and_independent_studio_draft() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        var gallery = workspace.Gallery.Session;
        var size = new RasterImageSize(100, 100);
        var photo = new ImageItemViewModel(new ImageProbe("photo.jpg", new ImageFileVersion(1, 1), "photo.jpg",
            ImageFileFormat.Jpeg, size, size, 1), 100);
        var instance = services.GetRequiredService<GalleryInstanceService>().Apply(StudioTestFixtures.Document(), photo.PhotoId);
        photo.V8WatermarkInstance = instance;
        gallery.Images.Add(photo);
        gallery.SelectedImage = photo;
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.Studio.OpenDraft(draft);
        draft.SetInputBuffer("name", "Pending Studio input");

        workspace.ShowStudioCommand.Execute(null);
        workspace.ShowGalleryCommand.Execute(null);

        Assert.Same(workspace, services.GetRequiredService<WorkspaceViewModel>());
        Assert.Same(gallery, services.GetRequiredService<MainViewModel>());
        Assert.True(workspace.IsGalleryActive);
        Assert.Same(photo, gallery.SelectedImage);
        Assert.Same(instance, workspace.Gallery.ActiveInstance);
        Assert.Null(photo.WatermarkInstance);
        Assert.Same(draft, workspace.Studio.ActiveDraft);
        Assert.False(draft.IsClosed);
        Assert.Equal("Pending Studio input", draft.InputBuffers["name"]);
        Assert.Equal(0, instance.EditRevision);
        Assert.Equal(0, draft.EditRevision);
    });

    [Fact]
    public Task Saving_allows_workspace_switches_but_blocks_exit_and_never_switches_back_on_completion() => AvaloniaTestRuntime.RunAsync(async () => {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        using var services = CreateServices(repository);
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        workspace.Studio.OpenDraft(StudioDraft.FromLibrary(source));
        workspace.ShowStudioCommand.Execute(null);
        workspace.Studio.SaveAsCommand.Execute(null);
        Assert.False(workspace.CanSwitchWorkspace);
        workspace.Studio.SaveName = "Published copy";
        var saving = workspace.Studio.ConfirmNameCommand.ExecuteAsync(null);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(workspace.Studio.IsSaving);
        Assert.False(workspace.Studio.IsModalOpen);
        Assert.False(workspace.RequestClose());
        Assert.False(workspace.IsCloseConfirmationOpen);
        Assert.True(workspace.ShowGalleryCommand.CanExecute(null));
        workspace.ShowGalleryCommand.Execute(null);
        repository.Release.TrySetResult();
        await saving;
        Assert.True(workspace.IsGalleryActive);
        Assert.False(workspace.Studio.IsSaving);
        Assert.Equal("Published copy", workspace.Studio.DraftDisplayName);
        if (workspace.Gallery.RefreshLibraryCommand.ExecutionTask is { } refresh) await refresh;
        Assert.Contains(workspace.Gallery.LibraryEntries, entry => entry.Name == "Published copy");
        Assert.True(workspace.RequestClose());
    });

    [Fact]
    public Task Returning_to_gallery_refreshes_entries_published_in_studio() => AvaloniaTestRuntime.RunAsync(async () => {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source);
        using var services = CreateServices(repository);
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        await workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
        workspace.ShowStudioCommand.Execute(null);
        workspace.Studio.OpenDraft(StudioDraft.FromLibrary(source));
        workspace.Studio.SaveAsCommand.Execute(null);
        workspace.Studio.SaveName = "Studio library copy";
        await workspace.Studio.ConfirmNameCommand.ExecuteAsync(null);
        Assert.DoesNotContain(workspace.Gallery.LibraryEntries, entry => entry.Name == "Studio library copy");

        workspace.ShowGalleryCommand.Execute(null);
        if (workspace.Gallery.RefreshLibraryCommand.ExecutionTask is { } refresh) await refresh;
        Assert.Contains(workspace.Gallery.LibraryEntries, entry => entry.Name == "Studio library copy");
        Assert.False(workspace.Gallery.HasError, workspace.Gallery.Error);
    });

    [Fact]
    public Task Empty_gallery_cannot_open_an_invisible_template_edit_session_or_manage_library_entries() => AvaloniaTestRuntime.RunAsync(async () => {
        using var services = CreateServices();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        var gallery = workspace.Gallery.Session;
        var template = LoadClassic(services);
        Assert.Throws<InvalidOperationException>(() => gallery.SetActiveTemplate(template.Template, template.Capabilities));

        Assert.Empty(gallery.Images);
        Assert.Null(gallery.ActiveTemplateEntryId);
        Assert.Null(gallery.ActiveWatermarkInstance);
        Assert.False(gallery.CanManageTemplateLibrary);
        Assert.False(gallery.TemplateBrowser.SaveCommand.CanExecute(null));
        Assert.False(gallery.TemplateBrowser.SaveAsCommand.CanExecute(null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => gallery.SaveActiveTemplateAsAsync("Forbidden", TestContext.Current.CancellationToken));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Studio_exit_protection_runs_in_either_workspace_and_cancel_preserves_the_draft(bool showStudio) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var services = CreateServices();
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
            workspace.Studio.OpenDraft(draft);
            draft.SetInputBuffer("name", "pending");
            if (showStudio) workspace.ShowStudioCommand.Execute(null);

            Assert.False(workspace.RequestClose());
            Assert.True(workspace.IsCloseConfirmationOpen);
            Assert.False(workspace.ShowStudioCommand.CanExecute(null));
            workspace.ShowGalleryCommand.Execute(null);
            Assert.Equal(showStudio, workspace.IsStudioActive);
            workspace.CancelCloseCommand.Execute(null);
            Assert.False(workspace.IsCloseConfirmationOpen);
            Assert.False(draft.IsClosed);
            Assert.True(draft.HasUnsavedChanges);

            var confirmed = false;
            workspace.CloseRequested += () => confirmed = workspace.RequestClose();
            Assert.False(workspace.RequestClose());
            workspace.DiscardAndCloseCommand.Execute(null);
            Assert.True(confirmed);
            Assert.False(workspace.RequestClose()); // A rejected window close needs a fresh confirmation.
        });

    [Fact]
    public Task Window_close_cancels_for_dirty_studio_and_closes_the_session_only_after_confirmation() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.Studio.OpenDraft(draft);
        draft.SetInputBuffer("name", "pending");
        var window = new MainWindow { DataContext = workspace };
        window.Close();
        Assert.True(workspace.IsCloseConfirmationOpen);
        Assert.False(draft.IsClosed);
        workspace.CancelCloseCommand.Execute(null);
        Assert.False(draft.IsClosed);
        window.Close();
        workspace.DiscardAndCloseCommand.Execute(null);
        Assert.True(draft.IsClosed);
    });

    [Fact]
    public Task Retired_gallery_dialog_state_does_not_lock_workspace_navigation_or_window_close() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var gallery = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        gallery.SetActiveTemplate(template.Template, template.Capabilities);
        gallery.ApplyPropertyEdit(new PropertyEditCommand(new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black)));
        Assert.True(gallery.HasAnyUnsavedTemplateChanges);
        Assert.False(gallery.TemplateBrowser.RequestClose());
        Assert.True(gallery.TemplateBrowser.IsDialogOpen);
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        var window = new MainWindow { DataContext = workspace };
        try {
            Assert.True(workspace.CanSwitchWorkspace);
            workspace.ShowStudioCommand.Execute(null);
            Assert.True(workspace.IsStudioActive);
            Assert.True(workspace.RequestClose());
            Assert.False(workspace.IsCloseConfirmationOpen);
            window.Close();
            Assert.True(gallery.TemplateBrowser.IsDialogOpen);
            Assert.True(workspace.IsStudioActive);
        } finally {
            window.DataContext = null;
            window.Close();
        }
    });

    [Fact]
    public Task Shell_tabs_keep_both_views_alive_and_close_confirmation_is_global() => AvaloniaTestRuntime.RunAsync(() => {
        using var services = CreateServices();
        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        services.GetRequiredService<ILocalizationService>().Initialize();
        var window = new MainWindow { DataContext = workspace };
        try {
            Arrange(window);
            var gallery = window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var studio = window.FindControl<StudioView>("StudioWorkspaceView")!;
            var studioTab = window.FindControl<RadioButton>("StudioWorkspaceTab")!;
            Assert.True(gallery.IsVisible);
            Assert.False(studio.IsVisible);
            Assert.Same(workspace.Gallery.Session, gallery.DataContext);
            Assert.Same(workspace.Studio, studio.DataContext);
            Capture(window, "gallery");

            studioTab.Command!.Execute(studioTab.CommandParameter);
            Arrange(window);
            Assert.True(workspace.IsStudioActive);
            Assert.False(gallery.IsVisible);
            Assert.True(studio.IsVisible);
            Assert.True(studio.Bounds.Height > 0d);
            Assert.Same(gallery, window.FindControl<GalleryView>("GalleryWorkspaceView"));
            Assert.Same(studio, window.FindControl<StudioView>("StudioWorkspaceView"));
            Capture(window, "studio");

            var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
            workspace.Studio.OpenDraft(draft);
            draft.SetInputBuffer("name", "pending");
            workspace.Studio.RefreshDraftState();
            workspace.ShowGalleryCommand.Execute(null);
            Assert.False(workspace.RequestClose());
            Arrange(window);
            Assert.True(window.FindControl<Border>("StudioExitConfirmation")!.IsVisible);
            Capture(window, "studio-exit");
            workspace.CancelCloseCommand.Execute(null);
        } finally {
            window.DataContext = null;
            window.Close();
        }
    });

    private static ServiceProvider CreateServices(ITemplateLibraryRepository? repository = null) {
        var registrations = new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .AddSingleton(new TemplateExitPreferences(preferencePath: null));
        if (repository is not null) registrations.AddSingleton(repository);
        return registrations.BuildServiceProvider();
    }

    private static TemplateLoadResult LoadClassic(IServiceProvider services) => services.GetRequiredService<TemplateLoader>()
        .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));

    private static void Arrange(Window window) {
        window.Measure(new Size(1280, 780));
        window.Arrange(new Rect(0, 0, 1280, 780));
        window.UpdateLayout();
        var content = (Control)window.Content!;
        // Hidden test windows do not schedule layout passes when a workspace becomes visible.
        foreach (var child in content.GetVisualDescendants().OfType<Layoutable>()) {
            child.InvalidateMeasure();
            child.InvalidateArrange();
        }
        content.InvalidateMeasure();
        content.InvalidateArrange();
        content.Measure(new Size(1280, 780));
        content.Arrange(new Rect(0, 0, 1280, 780));
        content.UpdateLayout();
    }

    private static void Capture(Window window, string name) {
        var directory = Environment.GetEnvironmentVariable("PARERGON_WORKSPACE_REVIEW_DIRECTORY");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
        bitmap.Render((Visual)window.Content!);
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
