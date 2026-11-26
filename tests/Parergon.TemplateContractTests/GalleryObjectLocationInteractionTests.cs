using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;
using Pointer = Avalonia.Input.Pointer;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryObjectLocationInteractionTests
{
    [Fact]
    public Task Real_object_hover_and_preview_click_share_geometry_without_turning_drags_into_selection() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            await fixture.PreparePhotoAsync();
            var workspace         = fixture.Workspace.Gallery;
            var view              = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var viewport          = view.FindControl<Grid>("PreviewViewport")!;
            var surface           = view.FindControl<Image>("PreviewSurface")!;
            var layer             = view.FindControl<Canvas>("GalleryObjectHighlightLayer")!;
            var plan              = workspace.PreviewPlan!;
            var initiallyExpanded = workspace.ObjectCards.Single(card => card.IsExpanded);
            foreach (var item in workspace.ObjectCards)
            {
                item.IsExpanded = false;
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
            fixture.Capture("gallery-object-cards-collapsed");
            initiallyExpanded.IsExpanded = true;
            fixture.Arrange();
            var card = workspace.ObjectCards.Last(card => card.Target is NodeCapabilityTarget);
            var cardView = Assert.Single(view.GetVisualDescendants().OfType<GalleryObjectCardView>(),
                item => ReferenceEquals(item.DataContext, card));
            var headerRow = cardView.FindControl<Grid>("GalleryObjectHeaderRow")!;
            var regions   = GalleryPreviewObjectLocator.GetRegions(plan, card.Target);
            Assert.NotEmpty(regions);
            var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);

            Point ToWindow(Point point) => viewport.TranslatePoint(point, fixture.Window)!.Value;
            Matrix Transform() => Assert.IsType<MatrixTransform>(surface.RenderTransform).Matrix;

            Point Center(DuRect region)
            {
                var matrix = Transform();
                var k      = plan.OutputContext.PixelsPerDu;
                return new Point((region.X + region.Width / 2) * k * matrix.M11 + matrix.M31,
                    (region.Y + region.Height / 2) * k * matrix.M22 + matrix.M32);
            }

            void AssertHighlights()
            {
                Assert.Equal(regions.Count, layer.Children.Count);
                var matrix = Transform();
                var scale  = plan.OutputContext.PixelsPerDu * matrix.M11;
                var outset = GalleryView.HighlightOutset;
                for (var index = 0; index < regions.Count; index++)
                {
                    var outline = Assert.IsType<Border>(layer.Children[index]);
                    Assert.Equal(regions[index].X * scale + matrix.M31 - outset, Canvas.GetLeft(outline), 6);
                    Assert.Equal(regions[index].Y * scale + matrix.M32 - outset, Canvas.GetTop(outline), 6);
                    Assert.Equal(regions[index].Width * scale + outset * 2, outline.Width, 6);
                    Assert.Equal(regions[index].Height * scale + outset * 2, outline.Height, 6);
                }
            }

            void Press(Point point) => viewport.RaiseEvent(new PointerPressedEventArgs(viewport, pointer,
                fixture.Window, ToWindow(point), 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None, 1));

            void Release(Point point) => viewport.RaiseEvent(new PointerReleasedEventArgs(viewport, pointer,
                fixture.Window, ToWindow(point), 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));

            try
            {
                headerRow.RaiseEvent(new PointerEventArgs(InputElement.PointerEnteredEvent, headerRow, pointer,
                    fixture.Window,
                    ToWindow(Center(regions[0])), 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None));
                AssertHighlights();
                var point = Center(regions[0]);
                viewport.RaiseEvent(new PointerWheelEventArgs(viewport, pointer, fixture.Window, ToWindow(point), 0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other), KeyModifiers.None,
                    new Vector(0, 1)));
                AssertHighlights();
                headerRow.RaiseEvent(new PointerEventArgs(InputElement.PointerExitedEvent, headerRow, pointer,
                    fixture.Window,
                    ToWindow(point), 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                    KeyModifiers.None));
                Assert.Empty(layer.Children);

                workspace.SelectedInspectorTabIndex = 2;
                fixture.Arrange();
                point = Center(regions[0]);
                Press(point);
                Release(point);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                }, DispatcherPriority.Background);
                fixture.Arrange();
                Assert.Equal(0, workspace.SelectedInspectorTabIndex);
                Assert.True(card.IsExpanded);
                Assert.Contains("located", cardView.Classes);
                var header       = cardView.FindControl<StackPanel>("GalleryObjectHeader")!;
                var scroll       = view.FindControl<ScrollViewer>("GalleryEffectsScroll")!;
                var headerOrigin = header.TranslatePoint(default, scroll)!.Value;
                fixture.Capture("gallery-object-located");
                Assert.True(headerOrigin.Y >= -1 && headerOrigin.Y + header.Bounds.Height <= scroll.Bounds.Height + 1,
                    $"Located header at {headerOrigin}, size {header.Bounds.Size}, scroll {scroll.Bounds.Size}, offset {scroll.Offset}, extent {scroll.Extent}, viewport {scroll.Viewport}.");
                // 点击定位仅在右侧定位并高亮卡片，不再在预览图上永久留框遮挡文字。
                Assert.Empty(layer.Children);

                card.IsExpanded = false;
                Press(point);
                viewport.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, viewport, pointer,
                    fixture.Window,
                    ToWindow(point + new Vector(20, 0)), 0,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other),
                    KeyModifiers.None));
                Release(point);
                Assert.False(card.IsExpanded);
                Assert.Null(pointer.Captured);

                workspace.Session.SelectedImage = null;
                Assert.Empty(layer.Children);
                Assert.DoesNotContain("located", cardView.Classes);
            }
            finally
            {
                pointer.Capture(null);
            }
        });
}
