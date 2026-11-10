using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioCompleteEditorViewTests {
    [Fact]
    public Task Complete_editor_keeps_composition_and_typed_properties_scrollable_and_bound() => AvaloniaTestRuntime.RunAsync(async () => {
        new LocalizationService("en-US", preferencePath: null).Initialize();
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        await workspace.InitializeAsync(TestContext.Current.CancellationToken);
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.TargetFrameSide = FrameSide.Right;
        workspace.AddFramePlacementCommand.Execute(null);
        var view = new StudioView { DataContext = workspace };
        var window = new Window { Content = view, Width = 1360, Height = 900, ShowInTaskbar = false };
        try {
            window.Show();
            Arrange(window, view);
            var composition = Assert.Single(view.GetVisualDescendants().OfType<StudioCompositionView>());
            var compositionExpanders = composition.GetVisualDescendants().OfType<Expander>().ToArray();
            Assert.Equal(2, compositionExpanders.Length);
            foreach (var expander in compositionExpanders) expander.IsExpanded = true;
            var inspector = Assert.Single(view.GetLogicalDescendants().OfType<StudioDesignInspectorView>().Distinct());
            var fullInspector = inspector.GetLogicalAncestors().OfType<Expander>().First();
            fullInspector.IsExpanded = true;
            workspace.DesignInspector!.ShowGroupCommand.Execute("all");
            var template = workspace.DesignInspector!.FindSection("template")!;
            template.IsExpanded = true;
            template.Find(nameof(TemplateDefinition.Canvas))!.IsExpanded = true;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Arrange(window, view);

            Assert.Same(workspace, composition.DataContext);
            Assert.Same(workspace.DesignInspector, inspector.DataContext);
            var selector = composition.FindControl<ComboBox>("StudioPlacementSelector")!;
            Assert.Equal(workspace.SelectedPlacement, selector.SelectedItem);
            var sections = inspector.FindControl<ItemsControl>("StudioDesignPropertySections")!;
            Assert.Same(workspace.DesignInspector.VisibleSections, sections.ItemsSource);
            Assert.True(view.FindControl<TreeView>("StudioStructureTree")!.Bounds.Height > 0);
            var leftScroll = composition.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.True(leftScroll.Extent.Height > leftScroll.Viewport.Height);
            var rightScroll = inspector.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.True(rightScroll.Viewport.Height > 0);

            var directory = Environment.GetEnvironmentVariable("PARERGON_STUDIO_REVIEW_DIRECTORY");
            if (!string.IsNullOrWhiteSpace(directory)) {
                Directory.CreateDirectory(directory);
                using var bitmap = new RenderTargetBitmap(new PixelSize(1360, 900));
                bitmap.Render(view);
                bitmap.Save(Path.Combine(directory, "studio-complete-editor.png"), PngBitmapEncoderOptions.Default);
            }
        } finally {
            window.Close();
        }
    });

    private static void Arrange(Window window, Control content) {
        window.Measure(new Size(1360, 900));
        window.Arrange(new Rect(0, 0, 1360, 900));
        window.UpdateLayout();
        content.InvalidateMeasure();
        content.InvalidateArrange();
        content.Measure(new Size(1360, 900));
        content.Arrange(new Rect(0, 0, 1360, 900));
        content.UpdateLayout();
    }
}
