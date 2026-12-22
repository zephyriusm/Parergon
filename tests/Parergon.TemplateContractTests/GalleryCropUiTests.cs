using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Rendering;
using Parergon.App.Views.Gallery;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryCropUiTests
{
    [Fact]
    public Task Dual_mode_subbar_and_right_inspector_switch_cleanly_while_preserving_tab_index() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 980, 620,
                Path.Combine("build", "gallery-crop-ui-tests"));
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var gallery = fixture.Workspace.Gallery;

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            fixture.Arrange();

            var subBar        = view.FindControl<Border>("GalleryPreviewSubBar")!;
            var previewStage  = view.FindControl<Border>("GalleryPreviewWorkspace")!;
            var inspectorTabs = view.FindControl<TabControl>("GalleryInspectorTabs")!;
            var inspector     = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
            var cropPanel     = view.FindControl<GalleryCropPanelView>("GalleryCropPanel")!;
            var overlay       = view.FindControl<GalleryCropOverlayControl>("GalleryCropOverlay")!;
            var summaryCard   = inspector.FindControl<Border>("GalleryCropSummaryCard")!;
            var summaryExp    = inspector.FindControl<Expander>("GalleryCropSummaryExpander")!;

            Assert.True(subBar.IsVisible);
            Assert.Equal(42d, subBar.Bounds.Height, 1d);
            Assert.DoesNotContain("crop-mode", previewStage.Classes);
            Assert.True(inspectorTabs.IsVisible);
            Assert.False(cropPanel.IsVisible);
            Assert.False(overlay.IsVisible);
            Assert.True(summaryCard.IsVisible);
            Assert.False(summaryExp.IsExpanded);

            // 切到照片信息 Tab (index 1) 后进入裁剪态，再切回成片态应保留 Tab 索引。
            gallery.SelectedInspectorTabIndex = 1;
            gallery.SetCropMode(true);
            fixture.Arrange();

            Assert.True(gallery.IsCropMode);
            Assert.Contains("crop-mode", previewStage.Classes);
            Assert.False(inspectorTabs.IsVisible);
            Assert.True(cropPanel.IsVisible);
            Assert.True(overlay.IsVisible);

            gallery.SetCropMode(false);
            fixture.Arrange();

            Assert.False(gallery.IsCropMode);
            Assert.DoesNotContain("crop-mode", previewStage.Classes);
            Assert.True(inspectorTabs.IsVisible);
            Assert.False(cropPanel.IsVisible);
            Assert.False(overlay.IsVisible);
            Assert.Equal(1, gallery.SelectedInspectorTabIndex);
        });

    [Fact]
    public Task Crop_overlay_renders_with_guides_and_handles_pointer_press_outside_crop_rect() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var overlay = new GalleryCropOverlayControl
            {
                Width = 400,
                Height = 300,
                ImageBounds = new Rect(40, 40, 320, 220),
                OrientedPixelSize = new RasterImageSize(6000, 4000),
                CropSpec = new PhotoCropSpec(
                    CropAspectPreset.Ratio16x9,
                    CropOrientationMode.Auto,
                    PhotoCropGeometry.ComputeCenteredCrop(new RasterImageSize(6000, 4000),
                        CropAspectPreset.Ratio16x9, CropOrientationMode.Auto),
                    CropReviewState.Manual,
                    CanvasAspectPadMode.None),
                ShowSafeAreaGuides = true,
                IsInteractive = true,
            };

            overlay.Measure(new Size(400, 300));
            overlay.Arrange(new Rect(0, 0, 400, 300));

            using var target = new RenderTargetBitmap(new PixelSize(400, 300), new Vector(96, 96));
            target.Render(overlay);

            // 点击框外暗角遮罩空白区也必须标记 Handled，防止冒泡拖走主窗口。
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            var props   = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var args    = new PointerPressedEventArgs(overlay, pointer, overlay, new Point(5, 5), 0, props, KeyModifiers.None, 1);
            overlay.RaiseEvent(args);
            Assert.True(args.Handled);
        });

    [Fact]
    public Task Crop_overlay_restricts_scrim_to_image_bounds_renders_boundary_and_reloads_theme() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var themeService = ThemeService.CreateInMemory();
            themeService.Initialize();
            themeService.SetTheme(ApplicationTheme.Dark);

            var overlay = new GalleryCropOverlayControl
            {
                Width             = 400,
                Height            = 300,
                ImageBounds       = new Rect(40, 40, 320, 220),
                OrientedPixelSize = new RasterImageSize(6000, 4000),
                CropSpec = new PhotoCropSpec(
                    CropAspectPreset.Ratio16x9,
                    CropOrientationMode.Auto,
                    PhotoCropGeometry.ComputeCenteredCrop(
                        new RasterImageSize(6000, 4000),
                        CropAspectPreset.Ratio16x9,
                        CropOrientationMode.Auto),
                    CropReviewState.Manual,
                    CanvasAspectPadMode.None),
                ShowSafeAreaGuides = false,
                IsInteractive      = true,
            };

            var window = new Window
            {
                Width         = 400,
                Height        = 300,
                ShowInTaskbar = false,
                Background    = Brushes.Transparent,
                Content       = overlay,
            };

            window.Show();
            try
            {
                window.UpdateLayout();

                // 1. 深色主题渲染校验：
                // - 图片外舞台点 (10, 10) 必须保持完全透明（暗罩不溢出到图外）；
                // - 原图外侧 1px 边界点 (39, 46)（紧邻顶部裁切区，无裁剪框压边）必须绘制深色 Brush.Crop.ImageBoundary；
                // - 原图内被裁掉区 (100, 46) 必须绘制 52% 黑暗罩；
                // - 裁剪保留区内部 (100, 150) 必须保持透明。
                var darkPixels = RenderControlPixels(overlay, 400, 300);
                var darkStage  = ReadBgraPixel(darkPixels, 400, 10, 10);
                Assert.Equal((byte)0, darkStage.A);

                var darkPalette  = ThemeService.BuildPalette(themeService.ActiveTheme, ApplicationTheme.Dark);
                var darkBoundary = ReadBgraPixel(darkPixels, 400, 39, 46);
                Assert.Equal((byte)255, darkBoundary.A);
                Assert.InRange(Math.Abs(darkBoundary.R - darkPalette.CropImageBoundary.Red), 0, 2);
                Assert.InRange(Math.Abs(darkBoundary.G - darkPalette.CropImageBoundary.Green), 0, 2);
                Assert.InRange(Math.Abs(darkBoundary.B - darkPalette.CropImageBoundary.Blue), 0, 2);

                // 裁剪框紧贴原图左缘无手柄段 (39, 105) 由外侧 1px 暗衬覆盖原图边界线（亮度低于纯边界线）。
                var darkFrameEdgeShadow = ReadBgraPixel(darkPixels, 400, 39, 105);
                Assert.Equal((byte)255, darkFrameEdgeShadow.A);
                Assert.True(darkFrameEdgeShadow.R < darkBoundary.R);

                var darkScrim = ReadBgraPixel(darkPixels, 400, 100, 46);
                Assert.InRange(Math.Abs(darkScrim.A - 133), 0, 2);
                Assert.Equal((byte)0, darkScrim.R);
                Assert.Equal((byte)0, darkScrim.G);
                Assert.Equal((byte)0, darkScrim.B);

                var keptInterior = ReadBgraPixel(darkPixels, 400, 100, 150);
                Assert.Equal((byte)0, keptInterior.A);

                // 2. 运行期热切换到浅色主题：覆盖层边界线必须即时更新为浅色 Brush.Crop.ImageBoundary。
                themeService.SetTheme(ApplicationTheme.Light);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var lightPixels   = RenderControlPixels(overlay, 400, 300);
                var lightPalette  = ThemeService.BuildPalette(themeService.ActiveTheme, ApplicationTheme.Light);
                var lightBoundary = ReadBgraPixel(lightPixels, 400, 39, 46);
                Assert.Equal((byte)255, lightBoundary.A);
                Assert.InRange(Math.Abs(lightBoundary.R - lightPalette.CropImageBoundary.Red), 0, 2);
                Assert.InRange(Math.Abs(lightBoundary.G - lightPalette.CropImageBoundary.Green), 0, 2);
                Assert.InRange(Math.Abs(lightBoundary.B - lightPalette.CropImageBoundary.Blue), 0, 2);

                var lightStage = ReadBgraPixel(lightPixels, 400, 10, 10);
                Assert.Equal((byte)0, lightStage.A);
            }
            finally
            {
                window.Close();
                themeService.ResetToDefault();
            }
        });

    [Fact]
    public Task Crop_overlay_hit_tests_interior_and_handle_margins_and_supports_drag_move_and_resize() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 780,
                Path.Combine("build", "gallery-crop-ui-tests"));
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var gallery = fixture.Workspace.Gallery;

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            fixture.Arrange();

            gallery.ApplyCropPresetToSelectionCommand.Execute(CropAspectPreset.Ratio4x3);
            gallery.SetCropMode(true);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            fixture.Arrange();
            Dispatcher.UIThread.RunJobs();

            var overlay = view.FindControl<GalleryCropOverlayControl>("GalleryCropOverlay")!;
            Assert.True(overlay.IsVisible);
            Assert.True(overlay.ImageBounds.Width > 1d && overlay.ImageBounds.Height > 1d);
            // 裁剪态照片边界必须对齐到设备物理像素，避免 1px 外边界线产生亚像素缝隙。
            var scaling = Math.Max(1d, TopLevel.GetTopLevel(overlay)?.RenderScaling ?? 1d);
            Assert.Equal(Math.Round(overlay.ImageBounds.X * scaling), overlay.ImageBounds.X * scaling, 6);
            Assert.Equal(Math.Round(overlay.ImageBounds.Y * scaling), overlay.ImageBounds.Y * scaling, 6);
            Assert.Equal(Math.Round(overlay.ImageBounds.Width * scaling), overlay.ImageBounds.Width * scaling, 6);
            Assert.Equal(Math.Round(overlay.ImageBounds.Height * scaling), overlay.ImageBounds.Height * scaling, 6);

            Point ToWindowPoint(Point localPoint) =>
                overlay.TranslatePoint(localPoint, fixture.Window)
                ?? throw new InvalidOperationException("Failed to translate overlay point to window coordinates.");

            Rect CurrentCropRect()
            {
                var region = gallery.CurrentCropSpec.Region;
                var img    = overlay.ImageBounds;
                return new Rect(
                    img.X + region.X * img.Width,
                    img.Y + region.Y * img.Height,
                    region.Width * img.Width,
                    region.Height * img.Height);
            }

            // 1. 真实命中测试：透明裁剪框内部、角/边手柄内侧热区及框外暗罩都必须命中 GalleryCropOverlay。
            var initialCropRect = CurrentCropRect();
            var interior        = new Point(initialCropRect.X + initialCropRect.Width * 0.2d, initialCropRect.Y + initialCropRect.Height * 0.2d);
            var innerCorner     = new Point(initialCropRect.Left + 5d, initialCropRect.Top + 5d);
            var innerEdge       = new Point(initialCropRect.Left + 5d, initialCropRect.Y + initialCropRect.Height * 0.5d);
            var outerScrim      = new Point(Math.Max(2d, initialCropRect.Left - 8d), initialCropRect.Y + initialCropRect.Height * 0.5d);

            Assert.Same(overlay, fixture.Window.InputHitTest(ToWindowPoint(interior)));
            Assert.Same(overlay, fixture.Window.InputHitTest(ToWindowPoint(innerCorner)));
            Assert.Same(overlay, fixture.Window.InputHitTest(ToWindowPoint(innerEdge)));
            Assert.Same(overlay, fixture.Window.InputHitTest(ToWindowPoint(outerScrim)));

            // 2. 框内悬停应切换为移动光标并复用缓存实例，避免每次移动重复分配原生光标。
            var hoverPointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            overlay.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent,
                overlay,
                hoverPointer,
                fixture.Window,
                ToWindowPoint(interior),
                0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                KeyModifiers.None));
            var firstMoveCursor = overlay.Cursor;
            Assert.NotNull(firstMoveCursor);
            Assert.NotSame(Cursor.Default, firstMoveCursor);

            overlay.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent,
                overlay,
                hoverPointer,
                fixture.Window,
                ToWindowPoint(new Point(interior.X + 4d, interior.Y + 4d)),
                1,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                KeyModifiers.None));
            Assert.Same(firstMoveCursor, overlay.Cursor);

            // 3. 框内拖拽平移：按真实命中目标派发 Press -> Move -> Release。
            var beforeMove  = gallery.CurrentCropSpec.Region;
            var moveTarget  = Assert.IsType<GalleryCropOverlayControl>(fixture.Window.InputHitTest(ToWindowPoint(interior)));
            var movePointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
            var moveEnd     = new Point(interior.X + 24d, interior.Y);

            moveTarget.RaiseEvent(new PointerPressedEventArgs(
                moveTarget,
                movePointer,
                fixture.Window,
                ToWindowPoint(interior),
                2,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None,
                1));
            Assert.Same(overlay, movePointer.Captured);

            moveTarget.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent,
                moveTarget,
                movePointer,
                fixture.Window,
                ToWindowPoint(moveEnd),
                3,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
                KeyModifiers.None));
            Assert.True(gallery.CurrentCropSpec.Region.X > beforeMove.X);

            moveTarget.RaiseEvent(new PointerReleasedEventArgs(
                moveTarget,
                movePointer,
                fixture.Window,
                ToWindowPoint(moveEnd),
                4,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None,
                MouseButton.Left));
            Assert.Null(movePointer.Captured);
            Assert.True(gallery.CurrentCropSpec.Region.X > beforeMove.X);
            Assert.Equal(beforeMove.Width, gallery.CurrentCropSpec.Region.Width, 6);

            // 4. 角手柄内侧热区拖拽等比缩放：从左上角内偏 (+5, +5) 拖入框内。
            var movedCropRect = CurrentCropRect();
            var beforeResize  = gallery.CurrentCropSpec.Region;
            var resizeStart   = new Point(movedCropRect.Left + 5d, movedCropRect.Top + 5d);
            var resizeEnd     = new Point(resizeStart.X + 48d, resizeStart.Y + 36d);
            var resizeTarget  = Assert.IsType<GalleryCropOverlayControl>(fixture.Window.InputHitTest(ToWindowPoint(resizeStart)));
            var resizePointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);

            resizeTarget.RaiseEvent(new PointerPressedEventArgs(
                resizeTarget,
                resizePointer,
                fixture.Window,
                ToWindowPoint(resizeStart),
                5,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None,
                1));
            Assert.Same(overlay, resizePointer.Captured);

            resizeTarget.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent,
                resizeTarget,
                resizePointer,
                fixture.Window,
                ToWindowPoint(resizeEnd),
                6,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
                KeyModifiers.None));

            resizeTarget.RaiseEvent(new PointerReleasedEventArgs(
                resizeTarget,
                resizePointer,
                fixture.Window,
                ToWindowPoint(resizeEnd),
                7,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None,
                MouseButton.Left));
            Assert.Null(resizePointer.Captured);
            Assert.True(gallery.CurrentCropSpec.Region.Width < beforeResize.Width);
            Assert.True(gallery.CurrentCropSpec.Region.Height < beforeResize.Height);

            // 5. 退出裁剪态后，覆盖层隐藏且不再截获预览视口命中测试。
            gallery.SetCropMode(false);
            fixture.Arrange();
            Dispatcher.UIThread.RunJobs();
            Assert.NotSame(overlay, fixture.Window.InputHitTest(ToWindowPoint(interior)));
        });

    [Fact]
    public Task Keyboard_focus_arbitration_routes_crop_shortcuts_and_yields_to_text_inputs() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 780,
                Path.Combine("build", "gallery-crop-ui-tests"));
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var gallery = fixture.Workspace.Gallery;

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            fixture.Arrange();

            // 焦点在视觉树内的 TextBox 时按 C 不应切换裁剪态。
            var viewport = view.FindControl<Grid>("PreviewViewport")!;
            var textBox  = new TextBox();
            viewport.Children.Add(textBox);
            fixture.Arrange();
            var blockedKey = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.C,
                KeyModifiers = KeyModifiers.None,
            };
            textBox.RaiseEvent(blockedKey);
            Assert.False(gallery.IsCropMode);
            Assert.False(blockedKey.Handled);
            viewport.Children.Remove(textBox);

            // 焦点不在文本输入控件时按 C 应进入裁剪态。
            var toggleKey = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.C,
                KeyModifiers = KeyModifiers.None,
                Source = view,
            };
            view.RaiseEvent(toggleKey);
            Assert.True(toggleKey.Handled);
            Assert.True(gallery.IsCropMode);

            // 裁剪态按 Escape 应退出裁剪态。
            var escapeKey = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                KeyModifiers = KeyModifiers.None,
                Source = view,
            };
            view.RaiseEvent(escapeKey);
            Assert.True(escapeKey.Handled);
            Assert.False(gallery.IsCropMode);
        });

    [Fact]
    public Task Budget_exceeded_exception_is_translated_to_friendly_localized_guidance() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 780,
                Path.Combine("build", "gallery-crop-ui-tests"));
            await fixture.PreparePhotoAsync();

            var translated = fixture.Workspace.Gallery.FormatWorkspaceErrorMessage(
                new InvalidOperationException("outputContext.canvas.budget exceeded 128000000 pixels."));
            Assert.Contains("128MP", translated);
            Assert.Contains("32,768", translated);
        });

    private static byte[] RenderControlPixels(Control control, int width, int height)
    {
        using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        target.Render(control);
        var stride = width * 4;
        var buffer = new byte[stride * height];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            target.CopyPixels(new Avalonia.PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        return buffer;
    }

    private static Color ReadBgraPixel(byte[] buffer, int width, int x, int y)
    {
        var offset = (y * width + x) * 4;
        return Color.FromArgb(buffer[offset + 3], buffer[offset + 2], buffer[offset + 1], buffer[offset]);
    }
}
