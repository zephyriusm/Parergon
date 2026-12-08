using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioViewFlowTests
{
    [Fact]
    public Task New_structure_and_text_bindings_round_trip_through_the_disk_library() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            // New opens the starting layouts; the default one is a bar under the photo.
            fixture.Studio.NewCommand.Execute(null);
            fixture.Arrange();
            var draft = fixture.Studio.ActiveDraft!;
            var root  = Assert.Single(fixture.Studio.RootNodes);
            fixture.SelectNode(root);
            fixture.Studio.AddTextCommand.Execute(null);
            var textId = fixture.Studio.SelectedNode!.NodeId;
            Assert.IsType<TextNode>(fixture.Studio.SelectedNode.Node);
            fixture.Capture("studio-new");

            fixture.Input("StudioTemplateNameInput", "Studio round trip");
            fixture.Studio.ContentEditor!.LiteralText = "Saved from the actual Studio controls";
            Assert.Equal("Studio round trip", fixture.Studio.MetadataName);
            Assert.True(fixture.Studio.HasPendingInputs);
            await fixture.Studio.LiveApplyWork;
            Assert.False(fixture.Studio.HasPendingInputs);
            Assert.Equal(textId, fixture.Studio.SelectedNode!.NodeId);

            fixture.SelectNode(Assert.Single(fixture.Studio.RootNodes));
            fixture.Studio.AddContainerCommand.Execute(null);
            var containerId = fixture.Studio.SelectedNode!.NodeId;
            Assert.IsType<ContainerNode>(fixture.Studio.SelectedNode.Node);
            fixture.Studio.AddTextCommand.Execute(null);
            var nestedTextId = fixture.Studio.SelectedNode!.NodeId;
            fixture.Capture("studio-edit");

            await fixture.SaveAsync();
            Assert.False(fixture.Studio.HasError, fixture.Studio.ErrorMessage);
            Assert.False(draft.HasUnsavedChanges);
            Assert.NotNull(draft.Baseline);
            var templateId = draft.SaveTarget!.TemplateId;
            // Saving renders the library thumbnail on the built-in sample photo.
            await fixture.Studio.ThumbnailWork;
            Assert.True(File.Exists(fixture.ThumbnailPath(templateId)), fixture.ThumbnailPath(templateId));
            Assert.NotNull(fixture.Studio.LibraryEntries.Single(entry => entry.TemplateId == templateId).Thumbnail);
            var saved = await fixture.Repository.LoadAsync(templateId, TestContext.Current.CancellationToken);
            Assert.Equal("Studio round trip", saved.Name);
            Assert.Equal("Saved from the actual Studio controls",
                Literal(Find(saved.CurrentRevision.Snapshot.Definition, textId)));
            var savedContainer =
                Assert.IsType<ContainerNode>(Find(saved.CurrentRevision.Snapshot.Definition, containerId));
            Assert.Contains(savedContainer.Children, child => child.Node.NodeId == nestedTextId);
            fixture.Capture("studio-saved");

            fixture.Studio.CloseDraftCommand.Execute(null);
            Assert.False(fixture.Studio.HasDraft);
            Assert.True(draft.IsClosed);
            // With no draft open, the start page lists the saved template under “My templates”.
            await fixture.OpenTemplateAsync(templateId);

            fixture.Studio.IsLibraryExpanded = true;
            fixture.Capture("studio-template-drawer");
            Assert.True(fixture.View.FindStudioControl<Border>("StudioTemplateDrawer")!.IsVisible);
            fixture.Studio.IsLibraryExpanded = false;
            var reopened = fixture.Studio.ActiveDraft!;
            Assert.NotSame(draft, reopened);
            Assert.Equal(saved.CurrentRevision.Snapshot.ContentHash, reopened.Baseline!.Snapshot.ContentHash);
            Assert.Equal("Studio round trip", fixture.InputControl("StudioTemplateNameInput").Text);
            Assert.Equal(textId, Find(reopened.WorkingDefinition, textId).NodeId);
            Assert.Equal(nestedTextId, Find(reopened.WorkingDefinition, nestedTextId).NodeId);
            Assert.False(fixture.Studio.HasUnsavedChanges);
            Assert.False(fixture.Studio.HasPendingInputs);
            Assert.Equal(0, reopened.EditRevision);
        });

    [Fact]
    public Task Invalid_spacing_input_keeps_the_buffer_old_file_and_save_baseline_until_repaired() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            // New opens the starting layouts; the default one is a bar under the photo.
            fixture.Studio.NewCommand.Execute(null);
            fixture.Arrange();
            fixture.Input("StudioTemplateNameInput", "Protected save");
            await fixture.Studio.LiveApplyWork;
            await fixture.SaveAsync();
            var draft              = fixture.Studio.ActiveDraft!;
            var target             = draft.SaveTarget!;
            var baseline           = draft.Baseline;
            var file               = fixture.DocumentPath(target.TemplateId);
            var originalBytes      = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
            var originalDefinition = draft.WorkingDefinition;
            fixture.SelectNode(Assert.Single(fixture.Studio.RootNodes));

            fixture.Input("StudioStackGapInput", "not-a-number");
            Assert.Equal("not-a-number", fixture.Studio.NodeEditor!.StackGap);
            Assert.True(fixture.Studio.HasPendingInputs);
            await fixture.ClickAsync("StudioSaveButton");

            Assert.True(fixture.Studio.HasError);
            Assert.Same(baseline, draft.Baseline);
            Assert.Same(originalDefinition, draft.WorkingDefinition);
            Assert.Equal(target, draft.SaveTarget);
            Assert.Contains(draft.InputBuffers, input => input.Key.EndsWith(".gap", StringComparison.Ordinal)
                                                         && input.Value == "not-a-number");
            Assert.Equal(originalBytes, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
            fixture.Capture("studio-invalid-input");

            fixture.Input("StudioStackGapInput", "28.5");
            await fixture.Studio.LiveApplyWork;
            Assert.False(fixture.Studio.HasPendingInputs);
            Assert.True(fixture.Studio.HasUnsavedChanges);
            await fixture.SaveAsync();

            var written = await fixture.Repository.LoadAsync(target.TemplateId, TestContext.Current.CancellationToken);
            var root = Assert.IsType<ContainerNode>(Assert.Single(written.CurrentRevision.Snapshot.Definition.InfoBars)
                .Root);
            Assert.Equal(29, Assert.IsType<StackLayout>(root.Layout).Gap);
            Assert.Equal(target.ExpectedEntryVersion + 1, written.EntryVersion);
            Assert.False(fixture.Studio.HasError, fixture.Studio.ErrorMessage);
            Assert.False(fixture.Studio.HasUnsavedChanges);
            Assert.NotSame(baseline, draft.Baseline);
        });

    [Fact]
    public Task Naming_dialog_copy_preserves_the_source_session_and_save_as_rebinds_only_after_commit() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();
            // New opens the starting layouts; the default one is a bar under the photo.
            fixture.Studio.NewCommand.Execute(null);
            fixture.Arrange();
            fixture.Input("StudioTemplateNameInput", "Original entry");
            await fixture.Studio.LiveApplyWork;
            await fixture.SaveAsync();
            var draft        = fixture.Studio.ActiveDraft!;
            var sourceTarget = draft.SaveTarget!;
            var baseline     = draft.Baseline;
            var originalBytes = await File.ReadAllBytesAsync(fixture.DocumentPath(sourceTarget.TemplateId),
                TestContext.Current.CancellationToken);
            // The starting layout has its own texts; this one adds a plain text to change.
            fixture.SelectNode(Assert.Single(fixture.Studio.RootNodes));
            fixture.Studio.AddTextCommand.Execute(null);
            fixture.Studio.ContentEditor!.LiteralText = "A newer working design";
            await fixture.Studio.LiveApplyWork;

            fixture.Studio.SaveCopyCommand.Execute(null);
            Assert.True(fixture.Studio.IsNamingDialogOpen);
            fixture.Input("StudioSaveNameInput", "Independent copy");
            fixture.Capture("studio-save-copy");
            await fixture.ClickAsync("StudioConfirmNameButton");

            Assert.False(fixture.Studio.IsNamingDialogOpen);
            Assert.False(fixture.Studio.HasError, fixture.Studio.ErrorMessage);
            Assert.Equal(sourceTarget, draft.SaveTarget);
            Assert.Same(baseline, draft.Baseline);
            Assert.Equal("Original entry", draft.Metadata.Name);
            Assert.True(draft.HasUnsavedChanges);
            var copied = Assert.Single(fixture.Studio.LibraryEntries, entry => entry.Name == "Independent copy")
                .Document;
            Assert.NotEqual(sourceTarget.TemplateId, copied.TemplateId);
            Assert.Equal(1, copied.EntryVersion);
            Assert.Equal(1, copied.CurrentRevision.ContentRevision);

            fixture.Studio.SaveAsCommand.Execute(null);
            fixture.Input("StudioSaveNameInput", "Rebound entry");
            await fixture.ClickAsync("StudioConfirmNameButton");

            Assert.False(fixture.Studio.HasError, fixture.Studio.ErrorMessage);
            Assert.NotEqual(sourceTarget.TemplateId, draft.SaveTarget!.TemplateId);
            Assert.Equal("Rebound entry", draft.Metadata.Name);
            Assert.Equal("Rebound entry", fixture.InputControl("StudioTemplateNameInput").Text);
            Assert.False(draft.HasUnsavedChanges);
            Assert.Equal(originalBytes,
                await File.ReadAllBytesAsync(fixture.DocumentPath(sourceTarget.TemplateId),
                    TestContext.Current.CancellationToken));
            Assert.Equal(3,
                fixture.Studio.LibraryEntries.Count(entry => entry.Document.Source == TemplateSourceKind.User));
        });

    private static string Literal(DesignNode node) =>
        Assert.IsType<LiteralSegment>(Assert.Single(Assert.IsType<TextNode>(node).Content.Segments)).Value;

    private static DesignNode Find(TemplateDefinition definition, string nodeId) =>
        definition.InfoBars.SelectMany(bar => Flatten(bar.Root)).Single(node => node.NodeId == nodeId);

    private static IEnumerable<DesignNode> Flatten(DesignNode node)
    {
        yield return node;
        if (node is not ContainerNode container)
        {
            yield break;
        }

        foreach (var child in container.Children)
        {
            foreach (var descendant in Flatten(child.Node))
            {
                yield return descendant;
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string          _root;
        private readonly string          _temporaryParent;
        private readonly ServiceProvider _services;
        private readonly string          _store;

        public Fixture()
        {
            _temporaryParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.StudioViewFlowTests"));
            _root            = Path.Combine(_temporaryParent, Guid.NewGuid().ToString("N"));
            _store           = Path.Combine(_root, "library");
            var localization = new LocalizationService("en-US", preferencePath: null);
            localization.Initialize();
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = _store })
                .BuildServiceProvider();
            Workspace = _services.GetRequiredService<WorkspaceViewModel>();
            Window    = new MainWindow(localization) { DataContext = Workspace };
            View      = Window.FindControl<StudioView>("StudioWorkspaceView")!;
            Workspace.ShowStudioCommand.Execute(null);
            Arrange();
        }

        public WorkspaceViewModel Workspace
        {
            get;
        }

        public StudioWorkspaceViewModel Studio => Workspace.Studio;

        public MainWindow Window
        {
            get;
        }

        public StudioView View
        {
            get;
        }

        public ITemplateLibraryRepository Repository => _services.GetRequiredService<ITemplateLibraryRepository>();

        public async Task InitializeAsync()
        {
            await Studio.InitializeAsync(TestContext.Current.CancellationToken);
            Arrange();
        }

        public string DocumentPath(string templateId) => Path.Combine(_store, templateId + ".json");
        public string ThumbnailPath(string templateId) => Path.Combine(_store, "thumbnails", templateId + ".png");

        public TextBox InputControl(string name) => View.FindStudioControl<Control>(name) switch
        {
            TextBox input => input,
            UnitNumberField field => field.ValueInput,
            var other => throw new InvalidOperationException(
                $"Control '{name}' is {other?.GetType().Name ?? "null"}, expected TextBox or UnitNumberField.")
        };

        public void Input(string name, string value)
        {
            Arrange();
            InputControl(name).SetCurrentValue(TextBox.TextProperty, value);
        }

        public void SelectNode(StudioNodeViewModel node)
        {
            View.FindStudioControl<TreeView>("StudioStructureTree")!.SelectedItem = node;
            Assert.Same(node, Studio.SelectedNode);
            Arrange();
        }

        public async Task OpenTemplateAsync(string templateId)
        {
            Arrange();
            var page = View.FindStudioControl<Border>("StudioStartPage")!;
            Assert.True(page.IsVisible);
            Capture("studio-start-page");
            var card = page.GetVisualDescendants().OfType<Button>()
                .Single(button =>
                    button.DataContext is StudioTemplateCardViewModel item && item.Entry.TemplateId == templateId);
            card.Command!.Execute(card.CommandParameter);
            await Studio.OpenTemplateCommand.ExecutionTask!;
            Arrange();
        }

        public void Click(string name)
        {
            var button = View.FindStudioControl<Button>(name)!;
            Assert.NotNull(button.Command);
            Assert.True(button.Command.CanExecute(button.CommandParameter));
            button.Command.Execute(button.CommandParameter);
            Arrange();
        }

        public async Task ClickAsync(string name)
        {
            var button  = View.FindStudioControl<Button>(name)!;
            var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(button.Command);
            Assert.True(command.CanExecute(button.CommandParameter));
            await command.ExecuteAsync(button.CommandParameter);
            Arrange();
        }

        public async Task SaveAsync()
        {
            await ClickAsync("StudioSaveButton");
            if (Studio.IsNamingDialogOpen)
            {
                await ClickAsync("StudioConfirmNameButton");
            }
        }

        public void Capture(string name)
        {
            var directory = Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY");
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            Arrange();
            Directory.CreateDirectory(directory);
            using var bitmap = new RenderTargetBitmap(new PixelSize(1280, 780));
            bitmap.Render((Visual)Window.Content!);
            bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
        }

        internal void Arrange()
        {
            Window.Measure(new Size(1280, 780));
            Window.Arrange(new Rect(0, 0, 1280, 780));
            Window.UpdateLayout();
            var content = (Control)Window.Content!;
            foreach (var child in content.GetVisualDescendants().OfType<Layoutable>())
            {
                child.InvalidateMeasure();
                child.InvalidateArrange();
            }

            content.InvalidateMeasure();
            content.InvalidateArrange();
            content.Measure(new Size(1280, 780));
            content.Arrange(new Rect(0, 0, 1280, 780));
            content.UpdateLayout();
        }

        public void Dispose()
        {
            Window.DataContext = null;
            Window.Close();
            Studio.ActiveDraft?.Close();
            _services.Dispose();
            var target   = Path.GetFullPath(_root);
            var boundary = _temporaryParent + Path.DirectorySeparatorChar;
            if (!target.StartsWith(boundary,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The Studio UI test directory escaped its temporary boundary.");
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }
        }
    }
}
