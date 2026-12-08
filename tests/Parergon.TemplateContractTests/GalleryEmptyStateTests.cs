using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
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
                Assert.False(session.IsImportErrorDialogOpen);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

    [Fact]
    public Task Dropping_unsupported_files_opens_modal_error_dialog_and_supports_language_switch_and_dismiss() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-err-");
            try
            {
                var webp = System.IO.Path.Combine(directory.FullName, "photo.webp");
                var heic = System.IO.Path.Combine(directory.FullName, "shot.heic");
                File.WriteAllText(webp, "not-supported");
                File.WriteAllText(heic, "not-supported");

                using var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 1280, 800);
                var       session = fixture.Workspace.Gallery.Session;
                await session.ImportDroppedPathsAsync([webp, heic]);
                Dispatcher.UIThread.RunJobs();
                fixture.Arrange();

                Assert.Empty(session.Images);
                Assert.True(session.IsImportErrorDialogOpen);
                Assert.True(session.IsImportErrorSevere);
                Assert.True(fixture.Workspace.Gallery.IsImportErrorDialogOpen);
                Assert.True(fixture.Workspace.IsModalOverlayOpen);
                Assert.False(fixture.Workspace.CanSwitchWorkspace);

                var overlay = fixture.Window.FindControl<Border>("GalleryImportErrorDialogOverlay")!;
                var title   = fixture.Window.FindControl<TextBlock>("GalleryImportErrorDialogTitle")!;
                var message = fixture.Window.FindControl<TextBlock>("GalleryImportErrorDialogMessage")!;
                var dismiss = fixture.Window.FindControl<Button>("GalleryImportErrorDismissButton")!;
                Assert.True(overlay.IsVisible);
                Assert.Equal("Unsupported image format", title.Text);
                Assert.Contains("JPEG and PNG", message.Text);
                Assert.Equal(["photo.webp", "shot.heic"], session.ImportErrorDialogItems);

                session.ChangeLanguageCommand.Execute("zh-CN");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("无法导入不支持的文件", title.Text);
                Assert.Contains("JPEG 和 PNG", message.Text);

                fixture.Window.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key         = Key.Escape,
                });
                Dispatcher.UIThread.RunJobs();
                Assert.False(session.IsImportErrorDialogOpen);
                Assert.False(fixture.Workspace.IsModalOverlayOpen);
                Assert.False(overlay.IsVisible);

                await session.ImportDroppedPathsAsync([webp]);
                Dispatcher.UIThread.RunJobs();
                Assert.True(session.IsImportErrorDialogOpen);
                dismiss.Command!.Execute(dismiss.CommandParameter);
                Dispatcher.UIThread.RunJobs();
                Assert.False(session.IsImportErrorDialogOpen);
                Assert.False(overlay.IsVisible);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

    [Fact]
    public Task Dropping_mixed_supported_and_unsupported_files_imports_valid_photos_and_opens_warning_dialog() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-mixed-");
            try
            {
                var webp = System.IO.Path.Combine(directory.FullName, "ignored.webp");
                File.WriteAllText(webp, "not-supported");

                using (var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800))
                {
                    var session = fixture.Workspace.Gallery.Session;
                    await session.ImportDroppedPathsAsync([fixture.Sample.FilePath, webp]);

                    Assert.Single(session.Images);
                    Assert.True(session.IsImportErrorDialogOpen);
                    Assert.False(session.IsImportErrorSevere);
                    Assert.Equal("部分文件无法导入", session.ImportErrorDialogTitle);
                    Assert.Contains("已导入 1 张照片", session.ImportErrorDialogMessage);
                    Assert.Equal(["ignored.webp"], session.ImportErrorDialogItems);
                    Assert.Contains("已跳过 1 个不支持的文件", session.StatusMessage);

                    Dispatcher.UIThread.RunJobs();
                    Assert.True(session.IsImportErrorDialogOpen);
                }
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

    [Fact]
    public Task Dropping_fake_jpeg_extension_with_invalid_content_opens_error_dialog() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-fake-");
            try
            {
                var fakeJpg = System.IO.Path.Combine(directory.FullName, "disguised.jpg");
                File.WriteAllText(fakeJpg, "RIFFxxxxWEBPVP8 ");

                using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
                var       session = fixture.Workspace.Gallery.Session;
                await session.ImportDroppedPathsAsync([fakeJpg]);
                Dispatcher.UIThread.RunJobs();

                Assert.Empty(session.Images);
                Assert.True(session.IsImportErrorDialogOpen);
                Assert.True(session.IsImportErrorSevere);
                Assert.Equal("无法导入不支持的文件", session.ImportErrorDialogTitle);
                var item = Assert.Single(session.ImportErrorDialogItems);
                Assert.Contains("disguised.jpg", item);
                Assert.Contains("文件内容不是有效的 JPEG 或 PNG", item);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        });

    [Fact]
    public Task Dropping_folders_handles_empty_unsupported_and_mixed_folders_properly() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-folder-");
            try
            {
                var emptyFolder       = Directory.CreateDirectory(System.IO.Path.Combine(directory.FullName, "empty"));
                var unsupportedFolder = Directory.CreateDirectory(System.IO.Path.Combine(directory.FullName, "raws"));
                File.WriteAllText(System.IO.Path.Combine(unsupportedFolder.FullName, "a.dng"), "");
                File.WriteAllText(System.IO.Path.Combine(unsupportedFolder.FullName, "b.webp"), "");

                using (var fixture = new GalleryWorkspaceLayoutTests.Fixture("en-US", 1280, 800))
                {
                    var session = fixture.Workspace.Gallery.Session;

                    var mixedFolder = Directory.CreateDirectory(System.IO.Path.Combine(directory.FullName, "mixed"));
                    File.Copy(
                        fixture.Sample.FilePath,
                        System.IO.Path.Combine(mixedFolder.FullName,
                            System.IO.Path.GetFileName(fixture.Sample.FilePath)));
                    File.WriteAllText(System.IO.Path.Combine(mixedFolder.FullName, "notes.txt"), "ignore me");

                    await session.ImportDroppedPathsAsync([emptyFolder.FullName]);
                    Assert.True(session.IsImportErrorDialogOpen);
                    Assert.False(session.HasImportErrorDialogItems);
                    Assert.Contains("dropped folder", session.ImportErrorDialogMessage);

                    await session.ImportDroppedPathsAsync([unsupportedFolder.FullName]);
                    Assert.True(session.IsImportErrorDialogOpen);
                    Assert.True(session.HasImportErrorDialogItems);
                    Assert.Equal(["a.dng", "b.webp"], session.ImportErrorDialogItems);

                    await session.ImportDroppedPathsAsync([mixedFolder.FullName]);
                    Assert.Single(session.Images);
                    Assert.False(session.IsImportErrorDialogOpen);

                    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                    while (!session.HasSourceImage && DateTime.UtcNow < deadline)
                    {
                        await Task.Delay(20, TestContext.Current.CancellationToken);
                    }
                }
            }
            finally
            {
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        directory.Delete(recursive: true);
                        break;
                    }
                    catch (IOException) when (attempt < 9)
                    {
                        await Task.Delay(50, TestContext.Current.CancellationToken);
                    }
                }
            }
        });

    [Fact]
    public Task Dropping_more_than_eight_unsupported_files_truncates_dialog_list_with_summary() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var directory = Directory.CreateTempSubdirectory("parergon-drop-many-");
            try
            {
                var files = Enumerable.Range(1, 10)
                    .Select(index =>
                    {
                        var file = System.IO.Path.Combine(directory.FullName, $"file-{index:D2}.webp");
                        File.WriteAllText(file, "");
                        return file;
                    })
                    .ToArray();

                using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
                var       session = fixture.Workspace.Gallery.Session;
                await session.ImportDroppedPathsAsync(files);

                Assert.True(session.IsImportErrorDialogOpen);
                Assert.Equal(9, session.ImportErrorDialogItems.Count);
                Assert.Equal("file-01.webp", session.ImportErrorDialogItems[0]);
                Assert.Equal("file-08.webp", session.ImportErrorDialogItems[7]);
                Assert.Equal("……以及另外 2 个文件", session.ImportErrorDialogItems[8]);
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
