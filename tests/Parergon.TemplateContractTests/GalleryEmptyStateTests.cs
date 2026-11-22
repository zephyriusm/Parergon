using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryEmptyStateTests
{
    [Theory]
    [InlineData("zh-CN", 1280, 800)]
    [InlineData("en-US", 980, 620)]
    public Task Empty_gallery_offers_import_and_drop_targets(string culture, int width, int height) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, width, height);
            await fixture.Workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            fixture.Arrange();
            var view     = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var import   = Find<Button>(view, "GalleryEmptyImportButton");
            var dropZone = Find<Button>(view, "GalleryPhotoDropZone");
            Assert.True(import.IsVisible);
            Assert.True(dropZone.IsVisible);
            Assert.False(Find<TextBlock>(view, "GalleryPreviewStatus").IsVisible);
            Assert.False(Find<Border>(view, "GalleryDropOverlay").IsVisible);
            Assert.True(DragDrop.GetAllowDrop(Find<Grid>(view, "GalleryDropTarget")));
            Assert.All(new Control[] { import, dropZone }, control =>
                Assert.Contains(control.GetVisualDescendants().OfType<Rectangle>(),
                    shape => shape.Classes.Contains("drop-zone-outline")));
            fixture.Capture("gallery-empty");

            // The overlay is what a drag over the window shows.
            Find<Border>(view, "GalleryDropOverlay").IsVisible = true;
            fixture.Capture("gallery-drop");
            Find<Border>(view, "GalleryDropOverlay").IsVisible = false;
        });

    [Fact]
    public Task Dropped_paths_import_supported_photos_and_folders_only() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-");
            try
            {
                var folder = Directory.CreateDirectory(System.IO.Path.Combine(directory.FullName, "trip"));
                var nested = Directory.CreateDirectory(System.IO.Path.Combine(folder.FullName, "nested"));
                foreach (var name in new[] { "b.JPG", "a.png", "notes.txt" })
                {
                    File.WriteAllText(System.IO.Path.Combine(folder.FullName, name), "");
                }

                File.WriteAllText(System.IO.Path.Combine(nested.FullName, "deep.png"), "");
                var loose = System.IO.Path.Combine(directory.FullName, "loose.jpeg");
                var text  = System.IO.Path.Combine(directory.FullName, "readme.md");
                File.WriteAllText(loose, "");
                File.WriteAllText(text, "");

                var paths = GalleryPhotoSessionViewModel.ExpandImportablePaths([folder.FullName, loose, text, ""]);
                Assert.Equal(["a.png", "b.JPG", "loose.jpeg"], paths.Select(System.IO.Path.GetFileName));

                using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 980, 620);
                var       session = fixture.Workspace.Gallery.Session;
                await session.ImportDroppedPathsAsync([text]);
                Assert.Empty(session.Images);
                Assert.Equal("Only JPEG and PNG photos can be imported.", session.StatusMessage);

                await session.ImportDroppedPathsAsync([fixture.Sample.FilePath]);
                Assert.Single(session.Images);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

    [Fact]
    public Task Keyboard_focus_uses_one_accent_ring() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 980, 620);
            var       view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var controls = new Control[]
            {
                Find<Button>(view, "GalleryExportButton"), Find<Button>(view, "GalleryEmptyImportButton"),
                Find<TabControl>(view, "GalleryInspectorTabs").GetVisualDescendants().OfType<TabItem>().First(),
            };
            Assert.All(controls, control => Assert.NotNull(control.FocusAdorner));
            return Task.CompletedTask;
        });

    [Fact]
    public Task Wheel_over_the_style_strip_scrolls_it_sideways_and_thumbnails_leave_room_for_the_scrollbar() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 980, 620);
            await fixture.Workspace.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            fixture.Arrange();
            var view   = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var scroll = Find<ScrollViewer>(view, "GalleryStyleStripScroll");
            Assert.True(scroll.Extent.Width > scroll.Viewport.Width, "The style strip should overflow at 980px.");

            static PointerWheelEventArgs Wheel(Control source, Vector delta) => new(source,
                new Pointer(1, PointerType.Mouse, true),
                TopLevel.GetTopLevel(source)!, default, 0, new PointerPointProperties(), KeyModifiers.None, delta)
            {
                RoutedEvent = InputElement.PointerWheelChangedEvent,
            };

            var card = scroll.GetVisualDescendants().OfType<Button>().First();
            card.RaiseEvent(Wheel(card, new Vector(0, -1)));
            Assert.Equal(GalleryStyleStripView.WheelStep, scroll.Offset.X, 3);
            card.RaiseEvent(Wheel(card, new Vector(0, 5)));
            Assert.Equal(0, scroll.Offset.X, 3);
            Assert.Equal(0, scroll.Offset.Y, 3);

            Assert.True(Find<ListBox>(view, "FilmstripList").Padding.Right >= 12);
        });

    private static T Find<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
}
