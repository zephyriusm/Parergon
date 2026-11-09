using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioInteractionViewTests {
    [Fact]
    public Task Toolbar_and_draft_feedback_remain_available_when_the_library_is_collapsed() => AvaloniaTestRuntime.RunAsync(async () => {
        var localization = new LocalizationService("en-US", preferencePath: null);
        localization.Initialize();
        using var studio = StudioMinimumLoopTests.CreateWorkspace();
        await studio.InitializeAsync(TestContext.Current.CancellationToken);
        studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        var view = new StudioView { DataContext = studio };
        var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
        try {
            window.Show();
            Arrange(window, view);
            Assert.False(studio.IsLibraryExpanded);
            Assert.True(view.FindControl<Button>("StudioNewButton")!.IsEffectivelyVisible);
            Assert.True(view.FindControl<Button>("StudioTemplatesButton")!.IsEffectivelyVisible);
            var status = view.FindControl<TextBlock>("StudioDraftState")!;
            Assert.Equal(studio.DraftStateText, status.Text);
            var savedStatus = status.Text;
            var more = view.FindControl<Button>("StudioMoreActionsButton")!;
            more.Flyout!.ShowAt(more);
            await DrainAsync(window, view);
            var menu = Assert.IsType<MenuFlyout>(more.Flyout);
            Assert.Same(studio.SaveAsCommand, Assert.IsType<MenuItem>(menu.Items[0]).Command);
            Assert.Same(studio.SaveCopyCommand, Assert.IsType<MenuItem>(menu.Items[1]).Command);
            menu.Hide();

            studio.MetadataName = "";
            Assert.True(studio.HasPendingInputs);
            Assert.NotEqual(savedStatus, status.Text);
            Assert.False(studio.TryApplyInputs());
            await DrainAsync(window, view);
            Assert.True(studio.CanLocateError);
            Assert.True(view.FindControl<Expander>("StudioTemplateDetails")!.IsExpanded);
            var name = view.FindControl<TextBox>("StudioTemplateNameInput")!;
            Assert.Same(name, window.FocusManager!.GetFocusedElement());
            Assert.Equal("", name.Text);
            Assert.Equal(0, studio.ActiveDraft!.EditRevision);
            Capture(view, "studio-interaction-name-error");

            name.SetCurrentValue(TextBox.TextProperty, "A revised design");
            Assert.True(studio.TryApplyInputs(), studio.ErrorMessage);
            Assert.False(studio.HasPendingInputs);
            Assert.True(studio.HasUnsavedChanges);
            Assert.False(studio.CanLocateError);
            Assert.NotEqual(savedStatus, status.Text);
            await studio.SaveCommand.ExecuteAsync(null);
            Assert.False(studio.HasUnsavedChanges);
            Assert.Equal(savedStatus, status.Text);
            Capture(view, "studio-interaction-saved");
        } finally {
            window.Close();
        }
    });

    [Fact]
    public Task Invalid_typed_property_reveals_the_field_without_applying_or_losing_its_input() => AvaloniaTestRuntime.RunAsync(async () => {
        new LocalizationService("en-US", preferencePath: null).Initialize();
        using var studio = StudioMinimumLoopTests.CreateWorkspace();
        await studio.InitializeAsync(TestContext.Current.CancellationToken);
        studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        var view = new StudioView { DataContext = studio };
        var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
        try {
            window.Show();
            Arrange(window, view);
            var inspector = studio.DesignInspector!;
            var radius = inspector.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!;
            radius.TextValue = "unfinished";
            inspector.SearchText = "no matching field";
            view.FindControl<Expander>("StudioFullInspector")!.IsExpanded = false;
            var definition = studio.ActiveDraft!.WorkingDefinition;

            Assert.False(studio.TryApplyInputs());
            await DrainAsync(window, view);

            Assert.True(studio.HasPendingInputs);
            Assert.Same(definition, studio.ActiveDraft.WorkingDefinition);
            Assert.Equal(0, studio.ActiveDraft.EditRevision);
            Assert.Same(radius, inspector.FocusedEditor);
            Assert.True(radius.HasError);
            Assert.Equal("", inspector.SearchText);
            Assert.True(view.FindControl<Expander>("StudioFullInspector")!.IsExpanded);
            var input = Assert.Single(view.GetVisualDescendants().OfType<TextBox>(),
                control => ReferenceEquals(control.DataContext, radius));
            Assert.Equal("unfinished", input.Text);
            Assert.Same(input, window.FocusManager!.GetFocusedElement());
            Capture(view, "studio-interaction-property-error");

            input.SetCurrentValue(TextBox.TextProperty, "8");
            Assert.False(studio.CanLocateError);
            Assert.False(radius.HasError);
            Assert.True(studio.TryApplyInputs(), studio.ErrorMessage);
            Assert.Equal(8, studio.ActiveDraft.WorkingDefinition.Canvas.PhotoCornerRadius);
            Assert.False(studio.HasPendingInputs);
        } finally {
            window.Close();
        }
    });

    [Fact]
    public Task Delayed_error_navigation_cannot_focus_a_replacement_drafts_field() => AvaloniaTestRuntime.RunAsync(async () => {
        new LocalizationService("en-US", preferencePath: null).Initialize();
        using var studio = StudioMinimumLoopTests.CreateWorkspace();
        await studio.InitializeAsync(TestContext.Current.CancellationToken);
        studio.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        var view = new StudioView { DataContext = studio };
        var window = new Window { Content = view, Width = 1280, Height = 780, ShowInTaskbar = false };
        try {
            window.Show();
            Arrange(window, view);
            var previous = studio.ActiveDraft;
            studio.MetadataName = "";
            Assert.False(studio.TryApplyInputs());
            studio.DiscardInputsCommand.Execute(null);
            studio.CloseDraftCommand.Execute(null);
            studio.NewCommand.Execute(null);
            Assert.NotSame(previous, studio.ActiveDraft);

            await DrainAsync(window, view);

            Assert.False(view.FindControl<Expander>("StudioTemplateDetails")!.IsExpanded);
            Assert.NotSame(view.FindControl<TextBox>("StudioTemplateNameInput"), window.FocusManager!.GetFocusedElement());
            Assert.False(studio.CanLocateError);
        } finally {
            window.Close();
        }
    });

    private static async Task DrainAsync(Window window, Control view) {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Arrange(window, view);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Arrange(window, view);
    }

    private static void Arrange(Window window, Control content) {
        window.Measure(new Size(1280, 780));
        window.Arrange(new Rect(0, 0, 1280, 780));
        window.UpdateLayout();
        content.Measure(new Size(1280, 780));
        content.Arrange(new Rect(0, 0, 1280, 780));
        content.UpdateLayout();
    }

    private static void Capture(Visual view, string name) {
        var directory = Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
        bitmap.Render(view);
        bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
