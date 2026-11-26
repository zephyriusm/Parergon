using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>Studio 预览自绘辅助层渲染快照。</summary>
internal sealed record StudioPreviewOverlaySnapshot(
    Rect ImageRect,
    DuRect ViewportDu,
    bool ShowGuides,
    bool IsInfoBarView,
    bool IsCanvasSelected,
    IReadOnlyList<DuRect> SelectedRegions,
    string SelectedName,
    DuSize? SelectedSizeDu,
    (double PrevEdge, double NextEdge)? SelectedNeighborSpan,
    IReadOnlyList<DuRect> HoveredRegions,
    string HoveredName,
    DuSize? HoveredSizeDu,
    (double PrevEdge, double NextEdge)? HoveredNeighborSpan,
    bool IsHoveringSelectedNode,
    StudioPreviewHandle? HoveredHandle,
    string HoveredHandleText,
    StudioInfoBarRuler? InfoBarRuler,
    IReadOnlyList<StudioLayoutGuide> LayoutGuides,
    DuRect? CanvasBounds,
    FrameSide? HighlightSide);

/// <summary>
/// Studio 预览自绘辅助层（现代暗房香槟金视觉体系）：
/// - 选中与悬停采用「淡蓝圆角底座 + 同心四角圆角弧包围」，完全消除生硬矩形框与吃字现象；
/// - 信息栏穿透对齐线使用加长虚线 [6,4]，精确锚定容器真实像素边界至外部标尺；
/// - 测距线与文字采用配色 1（暗房香槟金 / 焦糖琥珀）适配深浅双主题；
/// - 所有外部浮标统一使用圆角矩形（CornerRadius = 6），与界面按钮风格一致。
/// </summary>
public sealed class StudioPreviewOverlayControl : Control
{
    private const double FocusOutset      = 5d;
    private const double CornerRadiusMax  = 7d;
    private const double ExtensionGap     = 4d;
    private const double RulerTrackOffset = 26d;
    private const double BadgeTrackOffset = 60d;
    private const double BadgeCorner      = 6d;

    private static readonly DashStyle LongDash       = new([6, 4], 0);
    private static readonly DashStyle HoverArcDash   = new([5, 3], 0);

    private StudioPreviewOverlaySnapshot? _snapshot;

    internal void UpdateSnapshot(StudioPreviewOverlaySnapshot? snapshot)
    {
        _snapshot = snapshot;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_snapshot is not { } snap || snap.ViewportDu.Width <= 0 || snap.ViewportDu.Height <= 0
            || snap.ImageRect.Width <= 0 || snap.ImageRect.Height <= 0)
        {
            return;
        }

        var scaleX = snap.ImageRect.Width / snap.ViewportDu.Width;
        var scaleY = snap.ImageRect.Height / snap.ViewportDu.Height;

        Rect ToView(DuRect rect) => new(
            snap.ImageRect.X + (rect.X - snap.ViewportDu.X) * scaleX,
            snap.ImageRect.Y + (rect.Y - snap.ViewportDu.Y) * scaleY,
            Math.Max(0, rect.Width * scaleX),
            Math.Max(0, rect.Height * scaleY));

        var isDark = ResolveIsDarkTheme();
        var palette = CreateThemePalette(isDark);

        // 1. 先绘制「淡蓝圆角矩形底座 + 同心四角圆角弧」聚焦包围（当开启辅助层或鼠标悬停时）
        if (snap.ShowGuides)
        {
            foreach (var region in snap.SelectedRegions)
            {
                DrawRoundedCornerFocus(context, Inflate(ToView(region), FocusOutset), isHover: false, palette);
            }

            if (!snap.IsHoveringSelectedNode)
            {
                foreach (var region in snap.HoveredRegions)
                {
                    DrawRoundedCornerFocus(context, Inflate(ToView(region), FocusOutset), isHover: true, palette);
                }
            }
        }
        else if (snap.HoveredRegions.Count > 0)
        {
            foreach (var region in snap.HoveredRegions)
            {
                DrawRoundedCornerFocus(context, Inflate(ToView(region), FocusOutset), isHover: true, palette);
            }
        }

        if (!snap.ShowGuides)
        {
            return;
        }

        // 2. 信息栏视图：外置静态总尺寸 + 悬停/选中实时穿透精确测距 + 外部圆角矩形标签
        if (snap.IsInfoBarView && snap.InfoBarRuler is { } infoRuler)
        {
            DrawInfoBarStaticDims(context, infoRuler, ToView, palette);
            DrawInfoBarRealtimeMeasurements(context, snap, infoRuler, ToView, palette);
        }
        // 3. 整体布局视图：画布外侧微短杠厚度标尺 + 当前选中边高亮圆角矩形标签 + 外缘对齐圆点
        else if (snap.IsCanvasSelected && snap.CanvasBounds is { } canvasDu)
        {
            DrawCanvasExternalGuides(context, snap, canvasDu, ToView, palette);
        }
    }

    private void DrawInfoBarStaticDims(
        DrawingContext context,
        StudioInfoBarRuler ruler,
        Func<DuRect, Rect> toView,
        OverlayPalette palette)
    {
        var barView    = toView(ruler.BarBounds);
        var neutralPen = new Pen(palette.NeutralLine, 1);
        var extPen     = new Pen(palette.NeutralExt, 1);

        if (ruler.IsHorizontal)
        {
            var placeTop = barView.Top >= 36 || Bounds.Height - barView.Bottom < 72;
            var dir      = placeTop ? -1d : 1d;
            var edgeY    = placeTop ? barView.Top : barView.Bottom;
            var trackY   = Snap(edgeY + dir * 16d);
            DrawLine(context, extPen, new Point(Snap(barView.Left), edgeY + dir * ExtensionGap), new Point(Snap(barView.Left), trackY + dir * 3));
            DrawLine(context, extPen, new Point(Snap(barView.Right), edgeY + dir * ExtensionGap), new Point(Snap(barView.Right), trackY + dir * 3));
            DrawLine(context, neutralPen, new Point(Snap(barView.Left), trackY), new Point(Snap(barView.Right), trackY));
            var wLabel = CreateLabel(FormatDu(ruler.BarBounds.Width), palette.NeutralText, 9.5);
            context.DrawText(wLabel, new Point(barView.Center.X - wLabel.Width / 2,
                placeTop ? trackY - wLabel.Height - 3 : trackY + 3));

            var placeRight = Bounds.Width - barView.Right >= 64 || barView.Left < 64;
            var hDir       = placeRight ? 1d : -1d;
            var hEdgeX     = placeRight ? barView.Right : barView.Left;
            var hTrackX    = Snap(hEdgeX + hDir * 18d);
            DrawTickSegmentVertical(context, neutralPen, Snap(barView.Top), Snap(barView.Bottom), hTrackX, tickSize: 3);
            var hLabel = CreateLabel(FormatDu(ruler.BarBounds.Height), palette.NeutralText, 9.5);
            context.DrawText(hLabel, new Point(placeRight ? hTrackX + 7 : hTrackX - hLabel.Width - 7,
                barView.Center.Y - hLabel.Height / 2));
        }
        else
        {
            var placeLeft = barView.Left >= 64 || Bounds.Width - barView.Right < 64;
            var hDir      = placeLeft ? -1d : 1d;
            var hEdgeX    = placeLeft ? barView.Left : barView.Right;
            var hTrackX   = Snap(hEdgeX + hDir * 18d);
            DrawTickSegmentVertical(context, neutralPen, Snap(barView.Top), Snap(barView.Bottom), hTrackX, tickSize: 3);
            var hLabel = CreateLabel(FormatDu(ruler.BarBounds.Height), palette.NeutralText, 9.5);
            context.DrawText(hLabel, new Point(placeLeft ? hTrackX - hLabel.Width - 7 : hTrackX + 7,
                barView.Center.Y - hLabel.Height / 2));

            var placeTop = barView.Top >= 36 || Bounds.Height - barView.Bottom < 36;
            var vDir     = placeTop ? -1d : 1d;
            var vEdgeY   = placeTop ? barView.Top : barView.Bottom;
            var vTrackY  = Snap(vEdgeY + vDir * 16d);
            DrawTickSegmentHorizontal(context, neutralPen, Snap(barView.Left), Snap(barView.Right), vTrackY, tickSize: 3);
            var wLabel = CreateLabel(FormatDu(ruler.BarBounds.Width), palette.NeutralText, 9.5);
            context.DrawText(wLabel, new Point(barView.Center.X - wLabel.Width / 2,
                placeTop ? vTrackY - wLabel.Height - 3 : vTrackY + 3));
        }
    }

    private void DrawInfoBarRealtimeMeasurements(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        StudioInfoBarRuler ruler,
        Func<DuRect, Rect> toView,
        OverlayPalette palette)
    {
        var barView    = toView(ruler.BarBounds);
        var inBarPen   = new Pen(palette.MeasureExtInside, 1, LongDash, PenLineCap.Round);
        var outExtPen  = new Pen(palette.MeasureExtOutside, 1);
        var mainPen    = new Pen(palette.MeasureLine, 1.35);
        var subInPen   = new Pen(palette.SubGuideInBar, 1, LongDash, PenLineCap.Round);
        var subOutPen  = new Pen(palette.SubGuideOut, 1);
        var subSegPen  = new Pen(palette.SubSeg, 1, LongDash, PenLineCap.Round);

        // 1. 悬停间距热区优先级最高
        if (snap.HoveredHandle is { } handle && snap.HoveredHandleText.Length > 0)
        {
            var hView = toView(handle.Rect);
            if (ruler.IsHorizontal && handle.Kind is StudioHandleKind.PaddingLeft or StudioHandleKind.PaddingRight or StudioHandleKind.Gap)
            {
                var placeBelow = Bounds.Height - barView.Bottom >= 96 || barView.Top < 96;
                var dir        = placeBelow ? 1d : -1d;
                var edgeY      = placeBelow ? barView.Bottom : barView.Top;
                var trackY     = Snap(edgeY + dir * RulerTrackOffset);

                DrawPenetratingLineVertical(context, inBarPen, outExtPen, hView.Left, hView.Top, edgeY, trackY + dir * 4);
                DrawPenetratingLineVertical(context, inBarPen, outExtPen, hView.Right, hView.Top, edgeY, trackY + dir * 4);
                DrawDotSegmentHorizontal(context, mainPen, palette.MeasureLine, hView.Left, hView.Right, trackY);

                var badgeY = placeBelow ? barView.Bottom + BadgeTrackOffset : barView.Top - BadgeTrackOffset - 25;
                DrawRoundedBadge(context, hView.Center.X, badgeY, placeBelow, palette,
                    [(snap.HoveredHandleText, palette.MeasureText, true)]);
            }
            else
            {
                var placeRight = Bounds.Width - barView.Right >= 120 || barView.Left < 120;
                var dir        = placeRight ? 1d : -1d;
                var edgeX      = placeRight ? barView.Right : barView.Left;
                var trackX     = Snap(edgeX + dir * 42d);

                DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, hView.Top, hView.Left, edgeX, trackX + dir * 4);
                DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, hView.Bottom, hView.Left, edgeX, trackX + dir * 4);
                DrawDotSegmentVertical(context, mainPen, palette.MeasureLine, hView.Top, hView.Bottom, trackX);
                var label = CreateLabel(snap.HoveredHandleText, palette.MeasureText, 10.5, FontWeight.SemiBold);
                context.DrawText(label, new Point(placeRight ? trackX + 8 : trackX - label.Width - 8,
                    hView.Center.Y - label.Height / 2));
            }

            return;
        }

        // 2. 确定当前实时测距对象：优先悬停容器，否则使用选中容器
        var isHovering = snap.HoveredRegions.Count > 0 && snap.HoveredSizeDu is not null;
        var regions    = isHovering ? snap.HoveredRegions : snap.SelectedRegions;
        var sizeDu     = isHovering ? snap.HoveredSizeDu : snap.SelectedSizeDu;
        var name       = isHovering ? snap.HoveredName : snap.SelectedName;
        var neighbor   = isHovering ? snap.HoveredNeighborSpan : snap.SelectedNeighborSpan;

        if (regions.Count == 0 || sizeDu is not { } size)
        {
            return;
        }

        var targetDu   = regions[0];
        var targetView = toView(targetDu);
        var scaleX     = snap.ImageRect.Width / snap.ViewportDu.Width;
        var scaleY     = snap.ImageRect.Height / snap.ViewportDu.Height;

        if (ruler.IsHorizontal)
        {
            var placeBelow = Bounds.Height - barView.Bottom >= 96 || barView.Top < 96;
            var dir        = placeBelow ? 1d : -1d;
            var edgeY      = placeBelow ? barView.Bottom : barView.Top;
            var trackY     = Snap(edgeY + dir * RulerTrackOffset);

            // 从容器真实边界直接穿透至信息栏外部轨道
            DrawPenetratingLineVertical(context, inBarPen, outExtPen, targetView.Left,
                placeBelow ? targetView.Top : targetView.Bottom, edgeY, trackY + dir * 4);
            DrawPenetratingLineVertical(context, inBarPen, outExtPen, targetView.Right,
                placeBelow ? targetView.Top : targetView.Bottom, edgeY, trackY + dir * 4);

            DrawDotSegmentHorizontal(context, mainPen, palette.MeasureLine, targetView.Left, targetView.Right, trackY);
            var wText = CreateLabel(FormatDu(size.Width), palette.MeasureText, 10, FontWeight.SemiBold);
            context.DrawText(wText, new Point(targetView.Center.X - wText.Width / 2,
                placeBelow ? trackY + 5 : trackY - wText.Height - 5));

            // 相邻间距标注（如果有）
            if (neighbor is { } span)
            {
                var prevViewX = snap.ImageRect.X + (span.PrevEdge - snap.ViewportDu.X) * scaleX;
                var nextViewX = snap.ImageRect.X + (span.NextEdge - snap.ViewportDu.X) * scaleX;
                if (targetView.Left - prevViewX >= 4)
                {
                    DrawPenetratingLineVertical(context, subInPen, subOutPen, prevViewX,
                        placeBelow ? barView.Top + 10 : barView.Bottom - 10, edgeY, trackY + dir * 3);
                    DrawLine(context, subSegPen, new Point(prevViewX + 2, trackY), new Point(targetView.Left - 3, trackY));
                    var gapDu = (targetView.Left - prevViewX) / scaleX;
                    var gTxt  = CreateLabel(FormatDuNumberOnly(gapDu), palette.SubText, 9.5);
                    if (targetView.Left - prevViewX >= gTxt.Width + 10)
                    {
                        context.DrawText(gTxt, new Point((prevViewX + targetView.Left) / 2 - gTxt.Width / 2,
                            placeBelow ? trackY + 5 : trackY - gTxt.Height - 5));
                    }
                }

                if (nextViewX - targetView.Right >= 4)
                {
                    DrawPenetratingLineVertical(context, subInPen, subOutPen, nextViewX,
                        placeBelow ? barView.Top + 10 : barView.Bottom - 10, edgeY, trackY + dir * 3);
                    DrawLine(context, subSegPen, new Point(targetView.Right + 3, trackY), new Point(nextViewX - 2, trackY));
                    var gapDu = (nextViewX - targetView.Right) / scaleX;
                    var gTxt  = CreateLabel(FormatDuNumberOnly(gapDu), palette.SubText, 9.5);
                    if (nextViewX - targetView.Right >= gTxt.Width + 10)
                    {
                        context.DrawText(gTxt, new Point((targetView.Right + nextViewX) / 2 - gTxt.Width / 2,
                            placeBelow ? trackY + 5 : trackY - gTxt.Height - 5));
                    }
                }
            }

            // 右侧（或左侧）容器真实高度穿透标尺
            var placeRight = Bounds.Width - barView.Right >= 98 || barView.Left < 98;
            var hDir       = placeRight ? 1d : -1d;
            var hEdgeX     = placeRight ? barView.Right : barView.Left;
            var hTrackX    = Snap(hEdgeX + hDir * 66d);
            DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, targetView.Top,
                placeRight ? targetView.Right : targetView.Left, hEdgeX, hTrackX + hDir * 4);
            DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, targetView.Bottom,
                placeRight ? targetView.Right : targetView.Left, hEdgeX, hTrackX + hDir * 4);
            DrawDotSegmentVertical(context, mainPen, palette.MeasureLine, targetView.Top, targetView.Bottom, hTrackX);
            var hText = CreateLabel(FormatDu(size.Height), palette.MeasureText, 10, FontWeight.SemiBold);
            context.DrawText(hText, new Point(placeRight ? hTrackX + 8 : hTrackX - hText.Width - 8,
                targetView.Center.Y - hText.Height / 2));

            // 外部圆角矩形标签（CornerRadius = 6）
            var badgeY = placeBelow
                ? Math.Min(barView.Bottom + BadgeTrackOffset, Bounds.Height - 32)
                : Math.Max(6, barView.Top - BadgeTrackOffset - 25);
            DrawNodeDimensionBadge(context, targetView.Center.X, badgeY, placeBelow, isHovering, name, size, palette);
        }
        else
        {
            var placeRight = Bounds.Width - barView.Right >= 120 || barView.Left < 120;
            var dir        = placeRight ? 1d : -1d;
            var edgeX      = placeRight ? barView.Right : barView.Left;
            var trackX     = Snap(edgeX + dir * 48d);

            DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, targetView.Top,
                placeRight ? targetView.Left : targetView.Right, edgeX, trackX + dir * 4);
            DrawPenetratingLineHorizontal(context, inBarPen, outExtPen, targetView.Bottom,
                placeRight ? targetView.Left : targetView.Right, edgeX, trackX + dir * 4);
            DrawDotSegmentVertical(context, mainPen, palette.MeasureLine, targetView.Top, targetView.Bottom, trackX);
            var hText = CreateLabel(FormatDu(size.Height), palette.MeasureText, 10, FontWeight.SemiBold);
            context.DrawText(hText, new Point(placeRight ? trackX + 8 : trackX - hText.Width - 8,
                targetView.Center.Y - hText.Height / 2));

            if (neighbor is { } span)
            {
                var prevViewY = snap.ImageRect.Y + (span.PrevEdge - snap.ViewportDu.Y) * scaleY;
                var nextViewY = snap.ImageRect.Y + (span.NextEdge - snap.ViewportDu.Y) * scaleY;
                if (targetView.Top - prevViewY >= 4)
                {
                    DrawPenetratingLineHorizontal(context, subInPen, subOutPen, prevViewY,
                        placeRight ? barView.Left + 8 : barView.Right - 8, edgeX, trackX + dir * 3);
                    DrawLine(context, subSegPen, new Point(trackX, prevViewY + 2), new Point(trackX, targetView.Top - 3));
                }

                if (nextViewY - targetView.Bottom >= 4)
                {
                    DrawPenetratingLineHorizontal(context, subInPen, subOutPen, nextViewY,
                        placeRight ? barView.Left + 8 : barView.Right - 8, edgeX, trackX + dir * 3);
                    DrawLine(context, subSegPen, new Point(trackX, targetView.Bottom + 3), new Point(trackX, nextViewY - 2));
                }
            }

            var placeBelow = Bounds.Height - barView.Bottom >= 44 || barView.Top < 44;
            var badgeY     = placeBelow
                ? Math.Min(barView.Bottom + 16, Bounds.Height - 32)
                : Math.Max(6, barView.Top - 42);
            DrawNodeDimensionBadge(context, targetView.Center.X, badgeY, placeBelow, isHovering, name, size, palette);
        }
    }

    private void DrawCanvasExternalGuides(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        DuRect canvasDu,
        Func<DuRect, Rect> toView,
        OverlayPalette palette)
    {
        var canvasView = toView(canvasDu);
        var extPen     = new Pen(palette.NeutralExt, 1);
        var dimPen     = new Pen(palette.NeutralLine, 1);
        var hotExtPen  = new Pen(palette.MeasureExtOutside, 1);
        var hotPen     = new Pen(palette.MeasureLine, 1.35);

        var placeVerticalOnRight = Bounds.Width - canvasView.Right >= 68 || canvasView.Left < 68;
        var placeHorizOnTop      = canvasView.Top >= 36 || Bounds.Height - canvasView.Bottom < 36;

        foreach (var guide in snap.LayoutGuides)
        {
            if (guide.Kind == StudioLayoutGuideKind.Band && guide.Side is { } side && guide.Label.Length > 0)
            {
                var bandView = toView(guide.Rect);
                var isHot    = snap.HighlightSide == side;
                var pen      = isHot ? hotPen : dimPen;
                var ePen     = isHot ? hotExtPen : extPen;

                if (side is FrameSide.Top or FrameSide.Bottom)
                {
                    var dir    = placeVerticalOnRight ? 1d : -1d;
                    var edgeX  = placeVerticalOnRight ? canvasView.Right : canvasView.Left;
                    var trackX = Snap(edgeX + dir * 20d);
                    var ext1   = edgeX + dir * ExtensionGap;
                    var ext2   = trackX + dir * 4;
                    DrawLine(context, ePen, new Point(ext1, Snap(bandView.Top)), new Point(ext2, Snap(bandView.Top)));
                    DrawLine(context, ePen, new Point(ext1, Snap(bandView.Bottom)), new Point(ext2, Snap(bandView.Bottom)));
                    DrawTickSegmentVertical(context, pen, Snap(bandView.Top), Snap(bandView.Bottom), trackX, tickSize: 3);

                    if (isHot)
                    {
                        DrawRoundedTagAt(context, placeVerticalOnRight ? trackX + 8 : trackX - 8,
                            bandView.Center.Y, alignRight: !placeVerticalOnRight, palette,
                            [(guide.Label + " du", palette.MeasureText, true)]);
                    }
                    else
                    {
                        var text = CreateLabel(guide.Label, palette.NeutralText, 9.5);
                        var tx   = placeVerticalOnRight ? trackX + 8 : trackX - text.Width - 8;
                        context.DrawText(text, new Point(tx, bandView.Center.Y - text.Height / 2));
                    }
                }
                else
                {
                    var dir    = placeHorizOnTop ? -1d : 1d;
                    var edgeY  = placeHorizOnTop ? canvasView.Top : canvasView.Bottom;
                    var trackY = Snap(edgeY + dir * 18d);
                    var ext1   = edgeY + dir * ExtensionGap;
                    var ext2   = trackY + dir * 4;
                    DrawLine(context, ePen, new Point(Snap(bandView.Left), ext1), new Point(Snap(bandView.Left), ext2));
                    DrawLine(context, ePen, new Point(Snap(bandView.Right), ext1), new Point(Snap(bandView.Right), ext2));
                    DrawTickSegmentHorizontal(context, pen, Snap(bandView.Left), Snap(bandView.Right), trackY, tickSize: 3);

                    if (isHot)
                    {
                        var badgeY = placeHorizOnTop ? trackY - 26 : trackY + 6;
                        DrawRoundedBadge(context, bandView.Center.X, badgeY, !placeHorizOnTop, palette,
                            [(guide.Label + " du", palette.MeasureText, true)], drawDot: false);
                    }
                    else
                    {
                        var text = CreateLabel(guide.Label, palette.NeutralText, 9.5);
                        var ty   = placeHorizOnTop ? trackY - text.Height - 4 : trackY + 4;
                        context.DrawText(text, new Point(bandView.Center.X - text.Width / 2, ty));
                    }
                }
            }
            else if (guide.Kind is StudioLayoutGuideKind.Guide or StudioLayoutGuideKind.AlignedGuide)
            {
                var rect  = toView(guide.Rect);
                var brush = guide.Kind == StudioLayoutGuideKind.AlignedGuide ? palette.AlignedDot : palette.NeutralExt;
                var r     = guide.Kind == StudioLayoutGuideKind.AlignedGuide ? 2.2 : 1.5;
                if (rect.Width < 1)
                {
                    var x = Snap(rect.X);
                    context.DrawEllipse(brush, null, new Point(x, canvasView.Bottom + 9), r, r);
                }
                else
                {
                    var y = Snap(rect.Y);
                    context.DrawEllipse(brush, null, new Point(canvasView.Left - 9, y), r, r);
                }
            }
        }
    }

    private static void DrawRoundedCornerFocus(DrawingContext context, Rect rect, bool isHover, OverlayPalette palette)
    {
        var r = Math.Min(CornerRadiusMax, Math.Min(rect.Width, rect.Height) / 3.2);
        var arm = Math.Min(6d, Math.Max(3d, Math.Min(rect.Width, rect.Height) / 4d));
        if (r <= 0.5)
        {
            return;
        }

        // 1. 淡蓝色圆角矩形柔雾底座
        var washBrush = isHover ? palette.HoverWash : palette.BaseWash;
        context.DrawRectangle(washBrush, null, rect, r, r);

        // 2. 四角同心圆角弧包围（四边中段完全敞开呼应底座圆角）
        var arcPen = new Pen(
            isHover ? palette.HoverArc : palette.BaseArc,
            isHover ? 1.35 : 1.6,
            isHover ? HoverArcDash : null,
            PenLineCap.Round);

        var x = rect.X;
        var y = rect.Y;
        var w = rect.Width;
        var h = rect.Height;
        var arcSize = new Size(r, r);

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            // 左上圆角弧
            ctx.BeginFigure(new Point(x, y + r + arm), isFilled: false);
            ctx.LineTo(new Point(x, y + r));
            ctx.ArcTo(new Point(x + r, y), arcSize, 0, isLargeArc: false, SweepDirection.Clockwise);
            ctx.LineTo(new Point(x + r + arm, y));
            ctx.EndFigure(isClosed: false);

            // 右上圆角弧
            ctx.BeginFigure(new Point(x + w - r - arm, y), isFilled: false);
            ctx.LineTo(new Point(x + w - r, y));
            ctx.ArcTo(new Point(x + w, y + r), arcSize, 0, isLargeArc: false, SweepDirection.Clockwise);
            ctx.LineTo(new Point(x + w, y + r + arm));
            ctx.EndFigure(isClosed: false);

            // 右下圆角弧
            ctx.BeginFigure(new Point(x + w, y + h - r - arm), isFilled: false);
            ctx.LineTo(new Point(x + w, y + h - r));
            ctx.ArcTo(new Point(x + w - r, y + h), arcSize, 0, isLargeArc: false, SweepDirection.Clockwise);
            ctx.LineTo(new Point(x + w - r - arm, y + h));
            ctx.EndFigure(isClosed: false);

            // 左下圆角弧
            ctx.BeginFigure(new Point(x + r + arm, y + h), isFilled: false);
            ctx.LineTo(new Point(x + r, y + h));
            ctx.ArcTo(new Point(x, y + h - r), arcSize, 0, isLargeArc: false, SweepDirection.Clockwise);
            ctx.LineTo(new Point(x, y + h - r - arm));
            ctx.EndFigure(isClosed: false);
        }

        context.DrawGeometry(null, arcPen, geometry);
    }

    private void DrawNodeDimensionBadge(
        DrawingContext context,
        double anchorCenterX,
        double badgeY,
        bool placeBelow,
        bool isHovering,
        string name,
        DuSize size,
        OverlayPalette palette)
    {
        var wText = FormatDuNumberOnly(size.Width);
        var hText = FormatDuNumberOnly(size.Height);
        var segments = new List<(string Text, IBrush Brush, bool Bold)>();
        if (isHovering)
        {
            segments.Add(("悬停 · ", palette.MeasureText, false));
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            segments.Add((name + "  ", palette.BadgeMainText, true));
        }

        segments.Add(("W ", palette.BadgeMutedText, false));
        segments.Add((wText, palette.MeasureText, true));
        segments.Add(("  H ", palette.BadgeMutedText, false));
        segments.Add((hText, palette.MeasureText, true));
        segments.Add((" du", palette.BadgeMutedText, false));

        DrawRoundedBadge(context, anchorCenterX, badgeY, placeBelow, palette, segments);
    }

    private void DrawRoundedBadge(
        DrawingContext context,
        double anchorCenterX,
        double badgeY,
        bool placeBelow,
        OverlayPalette palette,
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        bool drawDot = true)
    {
        var runs = segments.Select(s => CreateLabel(s.Text, s.Brush, 10.5,
            s.Bold ? FontWeight.SemiBold : FontWeight.Normal)).ToArray();
        const double padX = 11;
        const double padY = 5;
        var contentW      = runs.Sum(r => r.Width);
        var contentH      = runs.Max(r => r.Height);
        var boxW          = contentW + padX * 2;
        var boxH          = contentH + padY * 2;
        var boxX          = Math.Clamp(anchorCenterX - boxW / 2, 10, Math.Max(10, Bounds.Width - boxW - 10));
        var boxRect       = new Rect(boxX, badgeY, boxW, boxH);

        if (drawDot)
        {
            var dotY = placeBelow ? boxRect.Top - 6 : boxRect.Bottom + 6;
            context.DrawEllipse(palette.MeasureLine, null, new Point(Snap(anchorCenterX), dotY), 2.1, 2.1);
        }

        context.DrawRectangle(palette.BadgeBg, new Pen(palette.BadgeBorder, 1), boxRect, BadgeCorner, BadgeCorner);
        var x = boxRect.X + padX;
        var y = boxRect.Y + (boxRect.Height - contentH) / 2;
        foreach (var run in runs)
        {
            context.DrawText(run, new Point(x, y));
            x += run.Width;
        }
    }

    private static void DrawRoundedTagAt(
        DrawingContext context,
        double anchorX,
        double centerY,
        bool alignRight,
        OverlayPalette palette,
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments)
    {
        var runs = segments.Select(s => CreateLabel(s.Text, s.Brush, 10,
            s.Bold ? FontWeight.SemiBold : FontWeight.Normal)).ToArray();
        const double padX = 9;
        const double padY = 4;
        var contentW      = runs.Sum(r => r.Width);
        var contentH      = runs.Max(r => r.Height);
        var boxW          = contentW + padX * 2;
        var boxH          = contentH + padY * 2;
        var boxX          = alignRight ? anchorX - boxW : anchorX;
        var boxRect       = new Rect(boxX, centerY - boxH / 2, boxW, boxH);
        context.DrawRectangle(palette.BadgeBg, new Pen(palette.BadgeBorder, 1), boxRect, BadgeCorner, BadgeCorner);
        var x = boxRect.X + padX;
        var y = boxRect.Y + (boxRect.Height - contentH) / 2;
        foreach (var run in runs)
        {
            context.DrawText(run, new Point(x, y));
            x += run.Width;
        }
    }

    private static void DrawPenetratingLineVertical(DrawingContext context, Pen inPen, Pen outPen,
        double x, double insideStartY, double barEdgeY, double outsideEndY)
    {
        var sx = Snap(x);
        DrawLine(context, inPen, new Point(sx, insideStartY), new Point(sx, barEdgeY));
        DrawLine(context, outPen, new Point(sx, barEdgeY), new Point(sx, outsideEndY));
    }

    private static void DrawPenetratingLineHorizontal(DrawingContext context, Pen inPen, Pen outPen,
        double y, double insideStartX, double barEdgeX, double outsideEndX)
    {
        var sy = Snap(y);
        DrawLine(context, inPen, new Point(insideStartX, sy), new Point(barEdgeX, sy));
        DrawLine(context, outPen, new Point(barEdgeX, sy), new Point(outsideEndX, sy));
    }

    private static void DrawDotSegmentHorizontal(DrawingContext context, Pen pen, IBrush dotBrush,
        double x1, double x2, double y)
    {
        var sy = Snap(y);
        DrawLine(context, pen, new Point(x1, sy), new Point(x2, sy));
        context.DrawEllipse(dotBrush, null, new Point(x1, sy), 2.1, 2.1);
        context.DrawEllipse(dotBrush, null, new Point(x2, sy), 2.1, 2.1);
    }

    private static void DrawDotSegmentVertical(DrawingContext context, Pen pen, IBrush dotBrush,
        double y1, double y2, double x)
    {
        var sx = Snap(x);
        DrawLine(context, pen, new Point(sx, y1), new Point(sx, y2));
        context.DrawEllipse(dotBrush, null, new Point(sx, y1), 2.1, 2.1);
        context.DrawEllipse(dotBrush, null, new Point(sx, y2), 2.1, 2.1);
    }

    private static void DrawTickSegmentHorizontal(DrawingContext context, Pen pen, double x1, double x2, double y, double tickSize)
    {
        DrawLine(context, pen, new Point(x1, y), new Point(x2, y));
        DrawLine(context, pen, new Point(x1, y - tickSize), new Point(x1, y + tickSize));
        DrawLine(context, pen, new Point(x2, y - tickSize), new Point(x2, y + tickSize));
    }

    private static void DrawTickSegmentVertical(DrawingContext context, Pen pen, double y1, double y2, double x, double tickSize)
    {
        DrawLine(context, pen, new Point(x, y1), new Point(x, y2));
        DrawLine(context, pen, new Point(x - tickSize, y1), new Point(x + tickSize, y1));
        DrawLine(context, pen, new Point(x - tickSize, y2), new Point(x + tickSize, y2));
    }

    private static void DrawLine(DrawingContext context, Pen pen, Point p1, Point p2) =>
        context.DrawLine(pen, p1, p2);

    private static Rect Inflate(Rect rect, double outset) => new(
        rect.X - outset,
        rect.Y - outset,
        rect.Width + outset * 2,
        rect.Height + outset * 2);

    private static double Snap(double value) => Math.Floor(value) + 0.5;

    private static string FormatDuNumberOnly(double du) =>
        Math.Round(du, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private static string FormatDu(double du) => FormatDuNumberOnly(du) + " du";

    private static FormattedText CreateLabel(string text, IBrush brush, double fontSize,
        FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, weight), fontSize, brush);

    private bool ResolveIsDarkTheme()
    {
        var variant = ActualThemeVariant;
        if (variant == ThemeVariant.Light)
        {
            return false;
        }

        if (variant == ThemeVariant.Dark)
        {
            return true;
        }

        return Application.Current?.ActualThemeVariant != ThemeVariant.Light;
    }

    private static OverlayPalette CreateThemePalette(bool isDark) => isDark
        ? new OverlayPalette(
            BaseWash: new SolidColorBrush(Color.Parse("#FF60A5FA"), 0.14),
            BaseArc: new SolidColorBrush(Color.Parse("#FF60A5FA"), 0.95),
            HoverWash: new SolidColorBrush(Color.Parse("#FF60A5FA"), 0.08),
            HoverArc: new SolidColorBrush(Color.Parse("#FF60A5FA"), 0.72),
            MeasureLine: new SolidColorBrush(Color.Parse("#FFE8B168")),
            MeasureText: new SolidColorBrush(Color.Parse("#FFF2C98A")),
            MeasureExtOutside: new SolidColorBrush(Color.Parse("#FFE8B168"), 0.50),
            MeasureExtInside: new SolidColorBrush(Color.Parse("#FFB4691E"), 0.44),
            SubGuideInBar: new SolidColorBrush(Color.Parse("#FF71717A"), 0.30),
            SubGuideOut: new SolidColorBrush(Colors.White, 0.22),
            SubSeg: new SolidColorBrush(Colors.White, 0.26),
            SubText: new SolidColorBrush(Colors.White, 0.54),
            NeutralLine: new SolidColorBrush(Colors.White, 0.20),
            NeutralExt: new SolidColorBrush(Colors.White, 0.12),
            NeutralText: new SolidColorBrush(Colors.White, 0.48),
            BadgeBg: new SolidColorBrush(Color.Parse("#F01A1C22")),
            BadgeBorder: new SolidColorBrush(Color.Parse("#FFE8B168"), 0.42),
            BadgeMainText: new SolidColorBrush(Color.Parse("#FFF4F4F5")),
            BadgeMutedText: new SolidColorBrush(Colors.White, 0.48),
            AlignedDot: new SolidColorBrush(Color.Parse("#FFF43F5E")))
        : new OverlayPalette(
            BaseWash: new SolidColorBrush(Color.Parse("#FF2563EB"), 0.10),
            BaseArc: new SolidColorBrush(Color.Parse("#FF2563EB"), 0.92),
            HoverWash: new SolidColorBrush(Color.Parse("#FF2563EB"), 0.06),
            HoverArc: new SolidColorBrush(Color.Parse("#FF2563EB"), 0.68),
            MeasureLine: new SolidColorBrush(Color.Parse("#FFB4691E")),
            MeasureText: new SolidColorBrush(Color.Parse("#FF9A5514")),
            MeasureExtOutside: new SolidColorBrush(Color.Parse("#FFB4691E"), 0.50),
            MeasureExtInside: new SolidColorBrush(Color.Parse("#FFB4691E"), 0.38),
            SubGuideInBar: new SolidColorBrush(Color.Parse("#FF71717A"), 0.32),
            SubGuideOut: new SolidColorBrush(Color.Parse("#FF18181B"), 0.20),
            SubSeg: new SolidColorBrush(Color.Parse("#FF18181B"), 0.24),
            SubText: new SolidColorBrush(Color.Parse("#FF18181B"), 0.56),
            NeutralLine: new SolidColorBrush(Color.Parse("#FF18181B"), 0.20),
            NeutralExt: new SolidColorBrush(Color.Parse("#FF18181B"), 0.12),
            NeutralText: new SolidColorBrush(Color.Parse("#FF18181B"), 0.52),
            BadgeBg: new SolidColorBrush(Color.Parse("#F2FFFFFF")),
            BadgeBorder: new SolidColorBrush(Color.Parse("#FFB4691E"), 0.36),
            BadgeMainText: new SolidColorBrush(Color.Parse("#FF18181B")),
            BadgeMutedText: new SolidColorBrush(Color.Parse("#FF18181B"), 0.52),
            AlignedDot: new SolidColorBrush(Color.Parse("#FFF43F5E")));

    private sealed record OverlayPalette(
        IBrush BaseWash,
        IBrush BaseArc,
        IBrush HoverWash,
        IBrush HoverArc,
        IBrush MeasureLine,
        IBrush MeasureText,
        IBrush MeasureExtOutside,
        IBrush MeasureExtInside,
        IBrush SubGuideInBar,
        IBrush SubGuideOut,
        IBrush SubSeg,
        IBrush SubText,
        IBrush NeutralLine,
        IBrush NeutralExt,
        IBrush NeutralText,
        IBrush BadgeBg,
        IBrush BadgeBorder,
        IBrush BadgeMainText,
        IBrush BadgeMutedText,
        IBrush AlignedDot);
}
