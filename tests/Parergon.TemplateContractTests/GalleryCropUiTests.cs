using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;
using Parergon.App.Views.Gallery;
using Xunit;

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
            var inspectorTabs = view.FindControl<TabControl>("GalleryInspectorTabs")!;
            var inspector     = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
            var cropPanel     = view.FindControl<GalleryCropPanelView>("GalleryCropPanel")!;
            var overlay       = view.FindControl<GalleryCropOverlayControl>("GalleryCropOverlay")!;
            var summaryCard   = inspector.FindControl<Border>("GalleryCropSummaryCard")!;
            var summaryExp    = inspector.FindControl<Expander>("GalleryCropSummaryExpander")!;

            Assert.True(subBar.IsVisible);
            Assert.Equal(42d, subBar.Bounds.Height, 1d);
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
            Assert.False(inspectorTabs.IsVisible);
            Assert.True(cropPanel.IsVisible);
            Assert.True(overlay.IsVisible);

            gallery.SetCropMode(false);
            fixture.Arrange();

            Assert.False(gallery.IsCropMode);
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
}
