using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Appearance;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>Studio 预览自绘辅助层渲染快照。</summary>
internal sealed record StudioPreviewOverlaySnapshot(
    Rect ImageRect,
    DuRect ViewportDu,
    AnnotationDensityLevel Density,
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
/// Studio 预览屏幕空间自绘尺寸标注层（1:1 逻辑像素 + DPR 物理像素对齐）：
/// - 选中框：外描边 2.0px 闭合实线矩形（含 1px 呼吸留白）+ 四角 5×5px 白底控制点（极小元素 &lt;16px 自动隐去控制点），无内部半透明遮罩；
/// - 悬停框：外描边 1.5px 闭合细框（含 1px 呼吸留白，无控制点），开启标注时实时联动外部单层圆角矩形尺寸标签（CornerRadius=6）；
/// - 颜色完全由 ThemeService 基于当前主题三色种子（Accent / Background / Foreground）派生，无硬编码；
/// - 完整支持顶部/底部横向栏、左/右竖向栏及叠加信息栏，按 Off / Minimal / Standard / Detailed 四档渐进展示。
/// </summary>
public sealed class StudioPreviewOverlayControl : Control
{
    private const double PrimaryStroke     = 2.0d;
    private const double SecondaryStroke   = 1.5d;
    private const double ExtensionStroke   = 1.0d;
    private const double BadgeBorderStroke = 1.0d;
    private const double SelectionPadding  = 1.0d;
    private const double TCapHalfSpan      = 4.0d; // 总跨度 8px（单侧 4px）
    private const double HandleSize        = 5.0d;
    private const double HandleStroke      = 1.0d;
    private const double HandleRadius      = 1.0d;
    private const double BadgeCorner             = 6.0d;
    private const double BadgeFontSize           = 12.0d;
    private const double InlineTagFontSize       = 11.0d;
    private const double BadgeSeparatorGap       = 6.0d;
    private const double BadgeSeparatorDotRadius = 1.25d;
    private const double InnerTrackGap           = 26.0d;
    private const double OuterTrackGap           = 48.0d;
    private const double ChainTrackGap           = 70.0d;
    private const double BadgeGapFromBar         = 10.0d;

    private static readonly DashStyle LongDash = new([6, 4], 0);

    private readonly Dictionary<(double FontSize, bool IsCjk, FontWeight Weight), OpticalTextMetrics> _opticalMetricsCache = new();
    private          StudioPreviewOverlaySnapshot?                                                     _snapshot;
    private          FontFamily?                                                                       _cachedUiFontFamily;
    private          bool                                                                              _themeHooked;

    internal void UpdateSnapshot(StudioPreviewOverlaySnapshot? snapshot)
    {
        _snapshot = snapshot;
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_themeHooked)
        {
            ActualThemeVariantChanged += OnThemeResourcesChanged;
            if (Application.Current is { } app)
            {
                app.ResourcesChanged += OnApplicationResourcesChanged;
            }

            _themeHooked = true;
        }

        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_themeHooked)
        {
            ActualThemeVariantChanged -= OnThemeResourcesChanged;
            if (Application.Current is { } app)
            {
                app.ResourcesChanged -= OnApplicationResourcesChanged;
            }

            _themeHooked = false;
        }

        _cachedUiFontFamily = null;
        _opticalMetricsCache.Clear();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeResourcesChanged(object? sender, EventArgs e)
    {
        _cachedUiFontFamily = null;
        _opticalMetricsCache.Clear();
        InvalidateVisual();
    }

    private void OnApplicationResourcesChanged(object? sender, ResourcesChangedEventArgs e)
    {
        _cachedUiFontFamily = null;
        _opticalMetricsCache.Clear();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_snapshot is not { } snap || snap.ViewportDu.Width <= 0 || snap.ViewportDu.Height <= 0
            || snap.ImageRect.Width <= 0 || snap.ImageRect.Height <= 0)
        {
            return;
        }

        var dpr    = TopLevel.GetTopLevel(this)?.RenderScaling is > 0d and var scaling ? scaling : 1d;
        var scaleX = snap.ImageRect.Width / snap.ViewportDu.Width;
        var scaleY = snap.ImageRect.Height / snap.ViewportDu.Height;

        Rect ToView(DuRect rect) => new(
            snap.ImageRect.X + (rect.X - snap.ViewportDu.X) * scaleX,
            snap.ImageRect.Y + (rect.Y - snap.ViewportDu.Y) * scaleY,
            Math.Max(0, rect.Width * scaleX),
            Math.Max(0, rect.Height * scaleY));

        var palette = ResolvePalette();

        // 1. 基础交互选框与悬停轮廓（所有繁杂度档位含 Off 均保留，白边与容器内部零填充遮挡）
        foreach (var region in snap.SelectedRegions)
        {
            DrawSelectionBox(context, ToView(region), palette, dpr);
        }

        if (!snap.IsHoveringSelectedNode)
        {
            foreach (var region in snap.HoveredRegions)
            {
                DrawHoverBox(context, ToView(region), palette, dpr);
            }
        }

        if (snap.Density == AnnotationDensityLevel.Off)
        {
            return;
        }

        // 2. 信息栏视图（兼容横向、竖向及叠加信息栏）
        if (snap.IsInfoBarView && snap.InfoBarRuler is { } infoRuler)
        {
            DrawInfoBarAnnotations(context, snap, infoRuler, ToView, palette, dpr);
        }
        // 3. 整体布局视图（外侧四边厚度标尺）
        else if (snap.IsCanvasSelected && snap.CanvasBounds is { } canvasDu)
        {
            DrawCanvasExternalGuides(context, snap, canvasDu, ToView, palette, dpr);
        }
    }

    private static void DrawSelectionBox(DrawingContext context, Rect rawRect, ResolvedPalette palette, double dpr)
    {
        if (rawRect.Width <= 0d || rawRect.Height <= 0d)
        {
            return;
        }

        var snapped = StudioAnnotationGeometry.SnapOuterStrokeRect(rawRect, PrimaryStroke, dpr, SelectionPadding);
        var boxPen  = new Pen(palette.SelectionLine, PrimaryStroke);
        context.DrawRectangle(null, boxPen, snapped);

        if (!StudioAnnotationGeometry.ShouldDrawCornerHandles(rawRect))
        {
            return;
        }

        var half      = HandleSize * 0.5d;
        var handlePen = new Pen(palette.SelectionLine, HandleStroke);
        var corners = new[]
        {
            new Point(snapped.Left, snapped.Top),
            new Point(snapped.Right, snapped.Top),
            new Point(snapped.Right, snapped.Bottom),
            new Point(snapped.Left, snapped.Bottom),
        };
        foreach (var corner in corners)
        {
            var handleRect = new Rect(corner.X - half, corner.Y - half, HandleSize, HandleSize);
            context.DrawRectangle(palette.HandleFill, handlePen, handleRect, HandleRadius, HandleRadius);
        }
    }

    private static void DrawHoverBox(DrawingContext context, Rect rawRect, ResolvedPalette palette, double dpr)
    {
        if (rawRect.Width <= 0d || rawRect.Height <= 0d)
        {
            return;
        }

        var snapped = StudioAnnotationGeometry.SnapOuterStrokeRect(rawRect, SecondaryStroke, dpr, SelectionPadding);
        var pen     = new Pen(palette.HoverLine, SecondaryStroke);
        context.DrawRectangle(null, pen, snapped);
    }

    private void DrawInfoBarAnnotations(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        StudioInfoBarRuler ruler,
        Func<DuRect, Rect> toView,
        ResolvedPalette palette,
        double dpr)
    {
        var barView       = toView(ruler.BarBounds);
        var exclusionRect = StudioAnnotationGeometry.ComputeExclusionRect(barView, snap.ImageRect);

        // 优先测量间距热区或悬停元素，否则测量当前选中元素
        if (snap.HoveredHandle is { } handle && snap.HoveredHandleText.Length > 0)
        {
            var hView = toView(handle.Rect);
            DrawHandleMeasurement(context, ruler, handle, hView, exclusionRect, barView, snap.HoveredHandleText, palette, dpr);
            return;
        }

        var isHovering = snap.HoveredRegions.Count > 0 && snap.HoveredSizeDu is not null;
        var regions    = isHovering ? snap.HoveredRegions : snap.SelectedRegions;
        var sizeDu     = isHovering ? snap.HoveredSizeDu : snap.SelectedSizeDu;
        var name       = isHovering ? snap.HoveredName : snap.SelectedName;
        var neighbor   = isHovering ? snap.HoveredNeighborSpan : snap.SelectedNeighborSpan;

        var hasTarget  = regions.Count > 0 && sizeDu is not null;
        var targetView = hasTarget ? toView(regions[0]) : toView(ruler.ContentBounds);
        var targetSize = sizeDu ?? new DuSize(ruler.ContentBounds.Width, ruler.ContentBounds.Height);

        // 判断主轴及交叉轴放置方向（当右侧/底部视口空间不足时自动翻转）
        var placeMainHigh = ruler.IsHorizontal
            ? StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom, 96d, preferHigh: true)
            : StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, 118d, preferHigh: true);

        var placeCrossHigh = ruler.IsHorizontal
            ? StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, 108d, preferHigh: true)
            : StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom, 64d, preferHigh: true);

        if (snap.Density >= AnnotationDensityLevel.Standard)
        {
            if (ruler.IsHorizontal)
            {
                DrawHorizontalDualRulers(context, snap, ruler, barView, exclusionRect,
                    hasTarget ? targetView : null, hasTarget ? targetSize : null,
                    neighbor, placeMainHigh, placeCrossHigh, palette, dpr);
            }
            else
            {
                DrawVerticalDualRulers(context, snap, ruler, barView, exclusionRect,
                    hasTarget ? targetView : null, hasTarget ? targetSize : null,
                    neighbor, placeMainHigh, placeCrossHigh, palette, dpr);
            }
        }

        if (snap.Density >= AnnotationDensityLevel.Detailed)
        {
            DrawDetailedChainRuler(context, ruler, barView, exclusionRect, placeMainHigh, palette, dpr);
        }

        if (hasTarget)
        {
            // 根据当前档位占用的外置轨道深度，把外部圆角标签基准排斥区再外推以避免压到标尺文字。
            var badgeAnchorRect = ExpandForRulerTracks(exclusionRect, snap.Density, ruler.IsHorizontal, placeMainHigh);
            var placement       = ComputeBadgeLayout(targetView, badgeAnchorRect, isHovering, name, targetSize, ruler.IsHorizontal, palette);
            DrawExternalBadge(context, placement, dpr, palette);
        }
    }

    private Rect ExpandForRulerTracks(Rect exclusionRect, AnnotationDensityLevel density, bool isHorizontal, bool placeMainHigh)
    {
        var extra = density switch
        {
            AnnotationDensityLevel.Standard => OuterTrackGap + 12d,
            AnnotationDensityLevel.Detailed => ChainTrackGap + 24d,
            _ => 0d,
        };
        if (extra <= 0d)
        {
            return exclusionRect;
        }

        return isHorizontal
            ? new Rect(
                exclusionRect.X,
                placeMainHigh ? exclusionRect.Y : Math.Max(0d, exclusionRect.Y - extra),
                exclusionRect.Width,
                exclusionRect.Height + extra)
            : new Rect(
                placeMainHigh ? exclusionRect.X : Math.Max(0d, exclusionRect.X - extra),
                exclusionRect.Y,
                exclusionRect.Width + extra,
                exclusionRect.Height);
    }

    private void DrawHandleMeasurement(
        DrawingContext context,
        StudioInfoBarRuler ruler,
        StudioPreviewHandle handle,
        Rect hView,
        Rect exclusionRect,
        Rect barView,
        string handleText,
        ResolvedPalette palette,
        double dpr)
    {
        var inPen      = new Pen(palette.PenetratingLine, ExtensionStroke, LongDash, PenLineCap.Round);
        var extPen     = new Pen(palette.ExtensionLine, ExtensionStroke);
        var primaryPen = new Pen(palette.PrimaryLine, PrimaryStroke);
        var capPen     = new Pen(palette.PrimaryCap, PrimaryStroke);

        var isMainAxisHandle = ruler.IsHorizontal
            ? handle.Kind is StudioHandleKind.PaddingLeft or StudioHandleKind.PaddingRight or StudioHandleKind.Gap
            : handle.Kind is StudioHandleKind.PaddingTop or StudioHandleKind.PaddingBottom or StudioHandleKind.Gap;

        if (ruler.IsHorizontal && isMainAxisHandle)
        {
            var placeBelow = StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom, 80d, preferHigh: true);
            var dir    = placeBelow ? 1d : -1d;
            var trackY = Snap(
                (placeBelow ? exclusionRect.Bottom : exclusionRect.Top) + dir * InnerTrackGap,
                PrimaryStroke, dpr);

            DrawPenetratingVertical(context, inPen, extPen, hView.Left,
                placeBelow ? hView.Top : hView.Bottom,
                placeBelow ? barView.Bottom : barView.Top,
                placeBelow ? exclusionRect.Bottom : exclusionRect.Top,
                trackY + dir * 4d, dpr);
            DrawPenetratingVertical(context, inPen, extPen, hView.Right,
                placeBelow ? hView.Top : hView.Bottom,
                placeBelow ? barView.Bottom : barView.Top,
                placeBelow ? exclusionRect.Bottom : exclusionRect.Top,
                trackY + dir * 4d, dpr);
            DrawTCapHorizontal(context, primaryPen, capPen, hView.Left, hView.Right, trackY, dpr);

            var expanded  = new Rect(exclusionRect.X, placeBelow ? exclusionRect.Y : exclusionRect.Y - InnerTrackGap - 14d,
                exclusionRect.Width, exclusionRect.Height + InnerTrackGap + 14d);
            var segments  = new[] { (handleText, palette.BadgeValueText, true) };
            var placement = ComputeSegmentBadgeLayout(hView, expanded, isHorizontalBar: true, segments, palette);
            DrawExternalBadge(context, placement, dpr, palette);
        }
        else
        {
            var placeRight = StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, 110d, preferHigh: true);
            var dir    = placeRight ? 1d : -1d;
            var trackX = Snap(
                (placeRight ? exclusionRect.Right : exclusionRect.Left) + dir * InnerTrackGap,
                PrimaryStroke, dpr);

            DrawPenetratingHorizontal(context, inPen, extPen, hView.Top,
                placeRight ? hView.Left : hView.Right,
                placeRight ? barView.Right : barView.Left,
                placeRight ? exclusionRect.Right : exclusionRect.Left,
                trackX + dir * 4d, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, hView.Bottom,
                placeRight ? hView.Left : hView.Right,
                placeRight ? barView.Right : barView.Left,
                placeRight ? exclusionRect.Right : exclusionRect.Left,
                trackX + dir * 4d, dpr);
            DrawTCapVertical(context, primaryPen, capPen, hView.Top, hView.Bottom, trackX, dpr);

            var expanded  = new Rect(placeRight ? exclusionRect.X : exclusionRect.X - InnerTrackGap - 14d, exclusionRect.Y,
                exclusionRect.Width + InnerTrackGap + 14d, exclusionRect.Height);
            var segments  = new[] { (handleText, palette.BadgeValueText, true) };
            var placement = ComputeSegmentBadgeLayout(hView, expanded, isHorizontalBar: false, segments, palette);
            DrawExternalBadge(context, placement, dpr, palette);
        }
    }

    private void DrawHorizontalDualRulers(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        StudioInfoBarRuler ruler,
        Rect barView,
        Rect exclusionRect,
        Rect? targetView,
        DuSize? targetSize,
        (double PrevEdge, double NextEdge)? neighbor,
        bool placeBelow,
        bool placeRight,
        ResolvedPalette palette,
        double dpr)
    {
        var inPen        = new Pen(palette.PenetratingLine, ExtensionStroke, LongDash, PenLineCap.Round);
        var extPen       = new Pen(palette.ExtensionLine, ExtensionStroke);
        var primaryPen   = new Pen(palette.PrimaryLine, PrimaryStroke);
        var capPen       = new Pen(palette.PrimaryCap, PrimaryStroke);
        var secondaryPen = new Pen(palette.SecondaryLine, SecondaryStroke);

        var mainDir  = placeBelow ? 1d : -1d;
        var mainEdge = placeBelow ? exclusionRect.Bottom : exclusionRect.Top;
        var barEdge  = placeBelow ? barView.Bottom : barView.Top;

        // 外层：整条信息栏总宽对照标尺（1.5px SecondaryLine）
        var outerY = Snap(mainEdge + mainDir * OuterTrackGap, SecondaryStroke, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Left, mainEdge, outerY + mainDir * 3d, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Right, mainEdge, outerY + mainDir * 3d, dpr);
        DrawSecondaryTickHorizontal(context, secondaryPen, barView.Left, barView.Right, outerY, dpr);
        var barWLabel = CreateDualUnitLabel(ruler.BarBounds.Width, palette, 10d, FontWeight.Medium);
        DrawTextRunsCenteredX(context, barWLabel, barView.Center.X,
            placeBelow ? outerY + 4d : outerY - barWLabel.Height - 4d, dpr);

        // 内层：目标元素宽度主标尺（2.0px PrimaryLine + 8px T 形微帽）
        if (targetView is { } tv && targetSize is { } ts)
        {
            var innerY = Snap(mainEdge + mainDir * InnerTrackGap, PrimaryStroke, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv.Left,
                placeBelow ? tv.Bottom : tv.Top, barEdge, mainEdge, innerY + mainDir * 4d, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv.Right,
                placeBelow ? tv.Bottom : tv.Top, barEdge, mainEdge, innerY + mainDir * 4d, dpr);
            DrawTCapHorizontal(context, primaryPen, capPen, tv.Left, tv.Right, innerY, dpr);

            var wLabel = CreateDualUnitLabel(ts.Width, palette, 10d, FontWeight.SemiBold);
            DrawTextRunsCenteredX(context, wLabel, tv.Center.X,
                placeBelow ? innerY + 4d : innerY - wLabel.Height - 4d, dpr);

            // 相邻间距辅助标尺（若启用）
            if (neighbor is { } span)
            {
                var scaleX    = snap.ImageRect.Width / snap.ViewportDu.Width;
                var prevViewX = snap.ImageRect.X + (span.PrevEdge - snap.ViewportDu.X) * scaleX;
                var nextViewX = snap.ImageRect.X + (span.NextEdge - snap.ViewportDu.X) * scaleX;
                DrawHorizontalNeighborGap(context, tv.Left, prevViewX, innerY, mainDir, placeBelow, barEdge, mainEdge, inPen, extPen, secondaryPen, scaleX, palette, dpr);
                DrawHorizontalNeighborGap(context, nextViewX, tv.Right, innerY, mainDir, placeBelow, barEdge, mainEdge, inPen, extPen, secondaryPen, scaleX, palette, dpr);
            }
        }

        // 右侧（或左翻）双轨：外层为信息栏总高，内层为选中容器高
        var crossDir  = placeRight ? 1d : -1d;
        var crossEdge = placeRight ? exclusionRect.Right : exclusionRect.Left;
        var hBarEdge  = placeRight ? barView.Right : barView.Left;

        var barHTrackX = Snap(crossEdge + crossDir * 22d, SecondaryStroke, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Top, crossEdge, barHTrackX + crossDir * 3d, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Bottom, crossEdge, barHTrackX + crossDir * 3d, dpr);
        DrawSecondaryTickVertical(context, secondaryPen, barView.Top, barView.Bottom, barHTrackX, dpr);
        var barHLabel = CreateDualUnitLabel(ruler.BarBounds.Height, palette, 10d, FontWeight.Medium);
        DrawTextRunsSide(context, barHLabel,
            placeRight ? barHTrackX + 6d : barHTrackX - 6d,
            barView.Center.Y, alignRight: !placeRight, dpr);

        if (targetView is { } tv2 && targetSize is { } ts2)
        {
            var innerHTrackX = Snap(crossEdge + crossDir * (22d + Math.Max(barHLabel.WidthIncludingTrailingWhitespace + 14d, 44d)), PrimaryStroke, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv2.Top,
                placeRight ? tv2.Right : tv2.Left, hBarEdge, crossEdge, innerHTrackX + crossDir * 4d, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv2.Bottom,
                placeRight ? tv2.Right : tv2.Left, hBarEdge, crossEdge, innerHTrackX + crossDir * 4d, dpr);
            DrawTCapVertical(context, primaryPen, capPen, tv2.Top, tv2.Bottom, innerHTrackX, dpr);
            var hLabel = CreateDualUnitLabel(ts2.Height, palette, 10d, FontWeight.SemiBold);
            DrawTextRunsSide(context, hLabel,
                placeRight ? innerHTrackX + 6d : innerHTrackX - 6d,
                tv2.Center.Y, alignRight: !placeRight, dpr);
        }
    }

    private void DrawVerticalDualRulers(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        StudioInfoBarRuler ruler,
        Rect barView,
        Rect exclusionRect,
        Rect? targetView,
        DuSize? targetSize,
        (double PrevEdge, double NextEdge)? neighbor,
        bool placeRight,
        bool placeBelow,
        ResolvedPalette palette,
        double dpr)
    {
        var inPen        = new Pen(palette.PenetratingLine, ExtensionStroke, LongDash, PenLineCap.Round);
        var extPen       = new Pen(palette.ExtensionLine, ExtensionStroke);
        var primaryPen   = new Pen(palette.PrimaryLine, PrimaryStroke);
        var capPen       = new Pen(palette.PrimaryCap, PrimaryStroke);
        var secondaryPen = new Pen(palette.SecondaryLine, SecondaryStroke);

        var mainDir  = placeRight ? 1d : -1d;
        var mainEdge = placeRight ? exclusionRect.Right : exclusionRect.Left;
        var barEdge  = placeRight ? barView.Right : barView.Left;

        // 外层：竖向信息栏总高度标尺
        var outerX = Snap(mainEdge + mainDir * OuterTrackGap, SecondaryStroke, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Top, mainEdge, outerX + mainDir * 3d, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Bottom, mainEdge, outerX + mainDir * 3d, dpr);
        DrawSecondaryTickVertical(context, secondaryPen, barView.Top, barView.Bottom, outerX, dpr);
        var barHLabel = CreateDualUnitLabel(ruler.BarBounds.Height, palette, 10d, FontWeight.Medium);
        DrawTextRunsSide(context, barHLabel,
            placeRight ? outerX + 6d : outerX - 6d,
            barView.Center.Y, alignRight: !placeRight, dpr);

        // 内层：竖向容器高度主标尺
        if (targetView is { } tv && targetSize is { } ts)
        {
            var innerX = Snap(mainEdge + mainDir * InnerTrackGap, PrimaryStroke, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv.Top,
                placeRight ? tv.Right : tv.Left, barEdge, mainEdge, innerX + mainDir * 4d, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv.Bottom,
                placeRight ? tv.Right : tv.Left, barEdge, mainEdge, innerX + mainDir * 4d, dpr);
            DrawTCapVertical(context, primaryPen, capPen, tv.Top, tv.Bottom, innerX, dpr);
            var hLabel = CreateDualUnitLabel(ts.Height, palette, 10d, FontWeight.SemiBold);
            DrawTextRunsSide(context, hLabel,
                placeRight ? innerX + 6d : innerX - 6d,
                tv.Center.Y, alignRight: !placeRight, dpr);

            if (neighbor is { } span)
            {
                var scaleY    = snap.ImageRect.Height / snap.ViewportDu.Height;
                var prevViewY = snap.ImageRect.Y + (span.PrevEdge - snap.ViewportDu.Y) * scaleY;
                var nextViewY = snap.ImageRect.Y + (span.NextEdge - snap.ViewportDu.Y) * scaleY;
                if (tv.Top - prevViewY >= 6d)
                {
                    DrawPenetratingHorizontal(context, inPen, extPen, prevViewY,
                        placeRight ? barView.Left + 8d : barView.Right - 8d, barEdge, mainEdge, innerX + mainDir * 3d, dpr);
                    DrawLine(context, secondaryPen, new Point(innerX, Snap(prevViewY, SecondaryStroke, dpr)),
                        new Point(innerX, Snap(tv.Top - 2d, SecondaryStroke, dpr)));
                }

                if (nextViewY - tv.Bottom >= 6d)
                {
                    DrawPenetratingHorizontal(context, inPen, extPen, nextViewY,
                        placeRight ? barView.Left + 8d : barView.Right - 8d, barEdge, mainEdge, innerX + mainDir * 3d, dpr);
                    DrawLine(context, secondaryPen, new Point(innerX, Snap(tv.Bottom + 2d, SecondaryStroke, dpr)),
                        new Point(innerX, Snap(nextViewY, SecondaryStroke, dpr)));
                }
            }
        }

        // 交叉轴（底或顶）双轨：外层栏宽 + 内层容器宽
        var crossDir  = placeBelow ? 1d : -1d;
        var crossEdge = placeBelow ? exclusionRect.Bottom : exclusionRect.Top;
        var vBarEdge  = placeBelow ? barView.Bottom : barView.Top;

        var barWTrackY = Snap(crossEdge + crossDir * 20d, SecondaryStroke, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Left, crossEdge, barWTrackY + crossDir * 3d, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Right, crossEdge, barWTrackY + crossDir * 3d, dpr);
        DrawSecondaryTickHorizontal(context, secondaryPen, barView.Left, barView.Right, barWTrackY, dpr);
        var barWLabel = CreateDualUnitLabel(ruler.BarBounds.Width, palette, 10d, FontWeight.Medium);
        DrawTextRunsCenteredX(context, barWLabel, barView.Center.X,
            placeBelow ? barWTrackY + 4d : barWTrackY - barWLabel.Height - 4d, dpr);

        if (targetView is { } tv2 && targetSize is { } ts2)
        {
            var innerWTrackY = Snap(crossEdge + crossDir * 44d, PrimaryStroke, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv2.Left,
                placeBelow ? tv2.Bottom : tv2.Top, vBarEdge, crossEdge, innerWTrackY + crossDir * 4d, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv2.Right,
                placeBelow ? tv2.Bottom : tv2.Top, vBarEdge, crossEdge, innerWTrackY + crossDir * 4d, dpr);
            DrawTCapHorizontal(context, primaryPen, capPen, tv2.Left, tv2.Right, innerWTrackY, dpr);
            var wLabel = CreateDualUnitLabel(ts2.Width, palette, 10d, FontWeight.SemiBold);
            DrawTextRunsCenteredX(context, wLabel, tv2.Center.X,
                placeBelow ? innerWTrackY + 4d : innerWTrackY - wLabel.Height - 4d, dpr);
        }
    }

    private void DrawHorizontalNeighborGap(
        DrawingContext context,
        double rightEdge,
        double leftEdge,
        double trackY,
        double mainDir,
        bool placeBelow,
        double barEdge,
        double mainEdge,
        Pen inPen,
        Pen extPen,
        Pen secondaryPen,
        double scaleX,
        ResolvedPalette palette,
        double dpr)
    {
        if (rightEdge - leftEdge < 6d)
        {
            return;
        }

        var boundaryX = placeBelow ? leftEdge : rightEdge;
        DrawPenetratingVertical(context, inPen, extPen, boundaryX,
            barEdge - mainDir * 8d, barEdge, mainEdge, trackY + mainDir * 3d, dpr);
        DrawLine(context, secondaryPen,
            new Point(Snap(leftEdge + 2d, SecondaryStroke, dpr), trackY),
            new Point(Snap(rightEdge - 2d, SecondaryStroke, dpr), trackY));

        var gapDu = (rightEdge - leftEdge) / scaleX;
        var gTxt  = CreateText(FormatDuNumberOnly(gapDu), palette.BadgeUnitText, 9d, FontWeight.Normal);
        if (rightEdge - leftEdge >= gTxt.Width + 8d)
        {
            DrawSnappedText(context, gTxt, (leftEdge + rightEdge) * 0.5d - gTxt.Width * 0.5d,
                placeBelow ? trackY + 4d : trackY - gTxt.Height - 4d, dpr);
        }
    }

    private void DrawDetailedChainRuler(
        DrawingContext context,
        StudioInfoBarRuler ruler,
        Rect barView,
        Rect exclusionRect,
        bool placeMainHigh,
        ResolvedPalette palette,
        double dpr)
    {
        if (ruler.DirectChildren.Count == 0)
        {
            return;
        }

        var scaleX    = _snapshot!.ImageRect.Width / _snapshot.ViewportDu.Width;
        var scaleY    = _snapshot.ImageRect.Height / _snapshot.ViewportDu.Height;
        var rawSegs   = new List<ChainSegmentInput>();

        if (ruler.IsHorizontal)
        {
            var cursorDu = ruler.BarBounds.X;
            double ToViewX(double duX) => _snapshot.ImageRect.X + (duX - _snapshot.ViewportDu.X) * scaleX;
            foreach (var child in ruler.DirectChildren)
            {
                if (child.X - cursorDu >= 0.5d)
                {
                    rawSegs.Add(new ChainSegmentInput(ToViewX(cursorDu), ToViewX(child.X),
                        FormatDuNumberOnly(child.X - cursorDu)));
                }

                if (child.Width >= 0.5d)
                {
                    rawSegs.Add(new ChainSegmentInput(ToViewX(child.X), ToViewX(child.Right),
                        FormatDuNumberOnly(child.Width)));
                }

                cursorDu = Math.Max(cursorDu, child.Right);
            }

            if (ruler.BarBounds.Right - cursorDu >= 0.5d)
            {
                rawSegs.Add(new ChainSegmentInput(ToViewX(cursorDu), ToViewX(ruler.BarBounds.Right),
                    FormatDuNumberOnly(ruler.BarBounds.Right - cursorDu)));
            }

            var mainDir  = placeMainHigh ? 1d : -1d;
            var mainEdge = placeMainHigh ? exclusionRect.Bottom : exclusionRect.Top;
            var trackY   = Snap(mainEdge + mainDir * ChainTrackGap, SecondaryStroke, dpr);

            var secondaryPen = new Pen(palette.SecondaryLine, SecondaryStroke);
            var extPen       = new Pen(palette.ExtensionLine, ExtensionStroke);
            DrawLine(context, secondaryPen,
                new Point(Snap(barView.Left, SecondaryStroke, dpr), trackY),
                new Point(Snap(barView.Right, SecondaryStroke, dpr), trackY));

            var layouts = StudioAnnotationGeometry.LayoutChainSegments(
                rawSegs, placeMainHigh ? trackY + 4d : trackY - 14d, mainDir, labelExtent: 26d, staggerStep: 15d);
            foreach (var seg in layouts)
            {
                var sx = Snap(seg.Start, ExtensionStroke, dpr);
                DrawLine(context, extPen, new Point(sx, trackY - 3d), new Point(sx, trackY + 3d));
                var text = CreateText(seg.Label, palette.BadgeValueText, 9d, FontWeight.Medium);
                if (seg.IsStaggered)
                {
                    var midY = trackY + mainDir * 7d;
                    DrawLine(context, extPen, new Point(seg.AnchorCenter, trackY), new Point(seg.LabelCenter, midY));
                    DrawSnappedText(context, text, seg.LabelCenter - text.Width * 0.5d,
                        placeMainHigh ? midY + 2d : midY - text.Height - 2d, dpr);
                }
                else
                {
                    DrawSnappedText(context, text, seg.LabelCenter - text.Width * 0.5d, seg.LabelTrackCoord, dpr);
                }
            }

            var lastX = Snap(barView.Right, ExtensionStroke, dpr);
            DrawLine(context, extPen, new Point(lastX, trackY - 3d), new Point(lastX, trackY + 3d));
        }
        else
        {
            var cursorDu = ruler.BarBounds.Y;
            double ToViewY(double duY) => _snapshot.ImageRect.Y + (duY - _snapshot.ViewportDu.Y) * scaleY;
            foreach (var child in ruler.DirectChildren)
            {
                if (child.Y - cursorDu >= 0.5d)
                {
                    rawSegs.Add(new ChainSegmentInput(ToViewY(cursorDu), ToViewY(child.Y),
                        FormatDuNumberOnly(child.Y - cursorDu)));
                }

                if (child.Height >= 0.5d)
                {
                    rawSegs.Add(new ChainSegmentInput(ToViewY(child.Y), ToViewY(child.Bottom),
                        FormatDuNumberOnly(child.Height)));
                }

                cursorDu = Math.Max(cursorDu, child.Bottom);
            }

            if (ruler.BarBounds.Bottom - cursorDu >= 0.5d)
            {
                rawSegs.Add(new ChainSegmentInput(ToViewY(cursorDu), ToViewY(ruler.BarBounds.Bottom),
                    FormatDuNumberOnly(ruler.BarBounds.Bottom - cursorDu)));
            }

            var mainDir  = placeMainHigh ? 1d : -1d;
            var mainEdge = placeMainHigh ? exclusionRect.Right : exclusionRect.Left;
            var trackX   = Snap(mainEdge + mainDir * ChainTrackGap, SecondaryStroke, dpr);

            var secondaryPen = new Pen(palette.SecondaryLine, SecondaryStroke);
            var extPen       = new Pen(palette.ExtensionLine, ExtensionStroke);
            DrawLine(context, secondaryPen,
                new Point(trackX, Snap(barView.Top, SecondaryStroke, dpr)),
                new Point(trackX, Snap(barView.Bottom, SecondaryStroke, dpr)));

            var layouts = StudioAnnotationGeometry.LayoutChainSegments(
                rawSegs, placeMainHigh ? trackX + 6d : trackX - 6d, mainDir, labelExtent: 14d, staggerStep: 22d);
            foreach (var seg in layouts)
            {
                var sy = Snap(seg.Start, ExtensionStroke, dpr);
                DrawLine(context, extPen, new Point(trackX - 3d, sy), new Point(trackX + 3d, sy));
                var text = CreateText(seg.Label, palette.BadgeValueText, 9d, FontWeight.Medium);
                if (seg.IsStaggered)
                {
                    var midX = trackX + mainDir * 10d;
                    DrawLine(context, extPen, new Point(trackX, seg.AnchorCenter), new Point(midX, seg.LabelCenter));
                    DrawSnappedText(context, text, placeMainHigh ? midX + 3d : midX - text.Width - 3d,
                        seg.LabelCenter - text.Height * 0.5d, dpr);
                }
                else
                {
                    DrawSnappedText(context, text, placeMainHigh ? trackX + 6d : trackX - text.Width - 6d,
                        seg.LabelCenter - text.Height * 0.5d, dpr);
                }
            }

            var lastY = Snap(barView.Bottom, ExtensionStroke, dpr);
            DrawLine(context, extPen, new Point(trackX - 3d, lastY), new Point(trackX + 3d, lastY));
        }
    }

    private void DrawCanvasExternalGuides(
        DrawingContext context,
        StudioPreviewOverlaySnapshot snap,
        DuRect canvasDu,
        Func<DuRect, Rect> toView,
        ResolvedPalette palette,
        double dpr)
    {
        var canvasView = StudioAnnotationGeometry.ComputeExclusionRect(toView(canvasDu), snap.ImageRect);
        var extPen     = new Pen(palette.ExtensionLine, ExtensionStroke);
        var secPen     = new Pen(palette.SecondaryLine, SecondaryStroke);
        var priPen     = new Pen(palette.PrimaryLine, PrimaryStroke);
        var capPen     = new Pen(palette.PrimaryCap, PrimaryStroke);

        var placeVerticalOnRight = StudioAnnotationGeometry.ChooseOuterSide(
            canvasView.Left, Bounds.Width - canvasView.Right, 68d, preferHigh: true);
        var placeHorizOnTop = !StudioAnnotationGeometry.ChooseOuterSide(
            canvasView.Top, Bounds.Height - canvasView.Bottom, 44d, preferHigh: false);

        foreach (var guide in snap.LayoutGuides)
        {
            if (guide.Kind == StudioLayoutGuideKind.Band && guide.Side is { } side && guide.Label.Length > 0)
            {
                var bandView = toView(guide.Rect);
                var isHot    = snap.HighlightSide == side;
                if (snap.Density == AnnotationDensityLevel.Minimal && !isHot)
                {
                    continue;
                }

                var pen = isHot ? priPen : secPen;
                if (side is FrameSide.Top or FrameSide.Bottom)
                {
                    var dir    = placeVerticalOnRight ? 1d : -1d;
                    var edgeX  = placeVerticalOnRight ? canvasView.Right : canvasView.Left;
                    var trackX = Snap(edgeX + dir * 20d, isHot ? PrimaryStroke : SecondaryStroke, dpr);
                    var ext1   = edgeX + dir * StudioAnnotationGeometry.ExtensionGap;
                    var ext2   = trackX + dir * 4d;
                    DrawLine(context, extPen, new Point(ext1, Snap(bandView.Top, ExtensionStroke, dpr)), new Point(ext2, Snap(bandView.Top, ExtensionStroke, dpr)));
                    DrawLine(context, extPen, new Point(ext1, Snap(bandView.Bottom, ExtensionStroke, dpr)), new Point(ext2, Snap(bandView.Bottom, ExtensionStroke, dpr)));
                    if (isHot)
                    {
                        DrawTCapVertical(context, priPen, capPen, bandView.Top, bandView.Bottom, trackX, dpr);
                        var segs = new[] { (guide.Label, palette.BadgeValueText, true), (" du", palette.BadgeUnitText, false) };
                        DrawInlineRoundedTag(context, placeVerticalOnRight ? trackX + 8d : trackX - 8d,
                            bandView.Center.Y, alignRight: !placeVerticalOnRight, segs, palette, dpr);
                    }
                    else
                    {
                        DrawSecondaryTickVertical(context, pen, bandView.Top, bandView.Bottom, trackX, dpr);
                        var text = CreateText(guide.Label, palette.SecondaryLine, 10d, FontWeight.Normal);
                        DrawSnappedText(context, text, placeVerticalOnRight ? trackX + 8d : trackX - text.Width - 8d,
                            bandView.Center.Y - text.Height * 0.5d, dpr);
                    }
                }
                else
                {
                    var dir    = placeHorizOnTop ? -1d : 1d;
                    var edgeY  = placeHorizOnTop ? canvasView.Top : canvasView.Bottom;
                    var trackY = Snap(edgeY + dir * 18d, isHot ? PrimaryStroke : SecondaryStroke, dpr);
                    var ext1   = edgeY + dir * StudioAnnotationGeometry.ExtensionGap;
                    var ext2   = trackY + dir * 4d;
                    DrawLine(context, extPen, new Point(Snap(bandView.Left, ExtensionStroke, dpr), ext1), new Point(Snap(bandView.Left, ExtensionStroke, dpr), ext2));
                    DrawLine(context, extPen, new Point(Snap(bandView.Right, ExtensionStroke, dpr), ext1), new Point(Snap(bandView.Right, ExtensionStroke, dpr), ext2));
                    if (isHot)
                    {
                        DrawTCapHorizontal(context, priPen, capPen, bandView.Left, bandView.Right, trackY, dpr);
                        var segs      = new[] { (guide.Label, palette.BadgeValueText, true), (" du", palette.BadgeUnitText, false) };
                        var expanded  = new Rect(canvasView.X, placeHorizOnTop ? trackY - 2d : canvasView.Y,
                            canvasView.Width, placeHorizOnTop ? canvasView.Bottom - trackY + 2d : trackY - canvasView.Top + 2d);
                        var placement = ComputeSegmentBadgeLayout(bandView, expanded, isHorizontalBar: true, segs, palette);
                        DrawExternalBadge(context, placement, dpr, palette);
                    }
                    else
                    {
                        DrawSecondaryTickHorizontal(context, pen, bandView.Left, bandView.Right, trackY, dpr);
                        var text = CreateText(guide.Label, palette.SecondaryLine, 10d, FontWeight.Normal);
                        DrawSnappedText(context, text, bandView.Center.X - text.Width * 0.5d,
                            placeHorizOnTop ? trackY - text.Height - 4d : trackY + 4d, dpr);
                    }
                }
            }
            else if (snap.Density >= AnnotationDensityLevel.Standard
                     && guide.Kind is StudioLayoutGuideKind.Guide or StudioLayoutGuideKind.AlignedGuide)
            {
                var rect  = toView(guide.Rect);
                var brush = guide.Kind == StudioLayoutGuideKind.AlignedGuide ? palette.PrimaryCap : palette.ExtensionLine;
                var r     = guide.Kind == StudioLayoutGuideKind.AlignedGuide ? 2.4d : 1.5d;
                if (rect.Width < 1d)
                {
                    context.DrawEllipse(brush, null, new Point(Snap(rect.X, 1d, dpr), canvasView.Bottom + 9d), r, r);
                }
                else
                {
                    context.DrawEllipse(brush, null, new Point(canvasView.Left - 9d, Snap(rect.Y, 1d, dpr)), r, r);
                }
            }
        }
    }

    private readonly record struct OpticalTextMetrics(double InkBottomY, double InkHeight);

    private sealed record BadgePart(FormattedText Text, OpticalTextMetrics Metrics);

    private sealed record BadgeBuildResult(
        ExternalBadgePlacement Placement,
        IReadOnlyList<BadgePart> Parts);

    private BadgeBuildResult ComputeBadgeLayout(
        Rect targetView,
        Rect exclusionRect,
        bool isHovering,
        string name,
        DuSize size,
        bool isHorizontalBar,
        ResolvedPalette palette)
    {
        var partGroups = new List<IReadOnlyList<(string Text, IBrush Brush, bool Bold)>>(3);
        if (isHovering)
        {
            partGroups.Add([("悬停", palette.BadgeUnitText, false)]);
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            partGroups.Add([(name, palette.BadgeValueText, true)]);
        }

        partGroups.Add(
        [
            (FormatDuNumberOnly(size.Width), palette.BadgeValueText, true),
            (" × ", palette.BadgeUnitText, false),
            (FormatDuNumberOnly(size.Height), palette.BadgeValueText, true),
            (" du", palette.BadgeUnitText, false),
        ]);
        return ComputeMultiPartBadgeLayout(targetView, exclusionRect, isHorizontalBar, partGroups, palette);
    }

    private BadgeBuildResult ComputeSegmentBadgeLayout(
        Rect targetView,
        Rect exclusionRect,
        bool isHorizontalBar,
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        ResolvedPalette palette) =>
        ComputeMultiPartBadgeLayout(targetView, exclusionRect, isHorizontalBar, [segments], palette);

    private BadgeBuildResult ComputeMultiPartBadgeLayout(
        Rect targetView,
        Rect exclusionRect,
        bool isHorizontalBar,
        IReadOnlyList<IReadOnlyList<(string Text, IBrush Brush, bool Bold)>> partSegmentGroups,
        ResolvedPalette palette)
    {
        const double padX = 10d;
        const double padY = 7d;

        var parts        = new List<BadgePart>(partSegmentGroups.Count);
        var contentW     = 0d;
        var maxInkHeight = 0d;
        foreach (var group in partSegmentGroups)
        {
            var text           = CreateRichText(group, BadgeFontSize, palette.BadgeValueText);
            var fullText       = string.Concat(group.Select(static s => s.Text));
            var dominantWeight = group.Any(static s => s.Bold) ? FontWeight.SemiBold : FontWeight.Normal;
            var metrics        = ResolveOpticalMetrics(BadgeFontSize, StudioAnnotationGeometry.ContainsCjk(fullText), dominantWeight);
            parts.Add(new BadgePart(text, metrics));
            contentW     += text.WidthIncludingTrailingWhitespace;
            maxInkHeight =  Math.Max(maxInkHeight, metrics.InkHeight);
        }

        if (parts.Count > 1)
        {
            contentW += (parts.Count - 1) * (BadgeSeparatorGap * 2d + BadgeSeparatorDotRadius * 2d);
        }

        var visualH   = Math.Ceiling(Math.Max(maxInkHeight, BadgeFontSize));
        var badgeSize = new Size(Math.Ceiling(contentW) + padX * 2d, visualH + padY * 2d);
        var placement = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            targetView, exclusionRect, badgeSize, Bounds.Size, isHorizontalBar,
            BadgeGapFromBar, StudioAnnotationGeometry.DefaultViewportSafeMargin);
        return new BadgeBuildResult(placement, parts);
    }

    private static void DrawExternalBadge(
        DrawingContext context,
        BadgeBuildResult build,
        double dpr,
        ResolvedPalette palette)
    {
        var p         = build.Placement;
        var leaderPen = new Pen(palette.PrimaryLine, BadgeBorderStroke);
        DrawLine(context, leaderPen,
            new Point(Snap(p.LeaderStart.X, BadgeBorderStroke, dpr), Snap(p.LeaderStart.Y, BadgeBorderStroke, dpr)),
            new Point(Snap(p.LeaderEnd.X, BadgeBorderStroke, dpr), Snap(p.LeaderEnd.Y, BadgeBorderStroke, dpr)));

        var snappedRect = StudioAnnotationGeometry.SnapStrokeRect(p.BadgeRect, BadgeBorderStroke, dpr);
        var borderPen   = new Pen(palette.BadgeBorder, BadgeBorderStroke);
        context.DrawRectangle(palette.BadgeFill, borderPen, snappedRect, BadgeCorner, BadgeCorner);

        var totalW = build.Parts.Sum(static part => part.Text.WidthIncludingTrailingWhitespace)
                     + Math.Max(0, build.Parts.Count - 1) * (BadgeSeparatorGap * 2d + BadgeSeparatorDotRadius * 2d);
        var x             = snappedRect.X + (snappedRect.Width - totalW) * 0.5d;
        var centerY       = snappedRect.Y + snappedRect.Height * 0.5d;
        var lineInkHeight = build.Parts.Count > 0 ? build.Parts.Max(static part => part.Metrics.InkHeight) : BadgeFontSize;
        var sharedBottomY = StudioAnnotationGeometry.SnapToPhysicalPixel(centerY + lineInkHeight * 0.5d, dpr);
        var dotY          = StudioAnnotationGeometry.SnapToPhysicalPixel(centerY, dpr);

        for (var i = 0; i < build.Parts.Count; i++)
        {
            var part = build.Parts[i];
            DrawSnappedText(context, part.Text, x, sharedBottomY - part.Metrics.InkBottomY, dpr);
            x += part.Text.WidthIncludingTrailingWhitespace;

            if (i < build.Parts.Count - 1)
            {
                var dotX = StudioAnnotationGeometry.SnapToPhysicalPixel(x + BadgeSeparatorGap + BadgeSeparatorDotRadius, dpr);
                context.DrawEllipse(palette.BadgeUnitText, null, new Point(dotX, dotY), BadgeSeparatorDotRadius, BadgeSeparatorDotRadius);
                x += BadgeSeparatorGap * 2d + BadgeSeparatorDotRadius * 2d;
            }
        }
    }

    private void DrawInlineRoundedTag(
        DrawingContext context,
        double anchorX,
        double centerY,
        bool alignRight,
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        ResolvedPalette palette,
        double dpr)
    {
        const double padX = 9d;
        const double padY = 5d;
        var text           = CreateRichText(segments, InlineTagFontSize, palette.BadgeValueText);
        var fullText       = string.Concat(segments.Select(static s => s.Text));
        var dominantWeight = segments.Any(static s => s.Bold) ? FontWeight.SemiBold : FontWeight.Normal;
        var metrics        = ResolveOpticalMetrics(InlineTagFontSize, StudioAnnotationGeometry.ContainsCjk(fullText), dominantWeight);
        var contentW       = Math.Ceiling(text.WidthIncludingTrailingWhitespace);
        var visualH        = Math.Ceiling(Math.Max(metrics.InkHeight, InlineTagFontSize));
        var boxW           = contentW + padX * 2d;
        var boxH           = visualH + padY * 2d;
        var boxX           = alignRight ? anchorX - boxW : anchorX;
        var boxRect        = StudioAnnotationGeometry.SnapStrokeRect(new Rect(boxX, centerY - boxH * 0.5d, boxW, boxH), BadgeBorderStroke, dpr);
        context.DrawRectangle(palette.BadgeFill, new Pen(palette.BadgeBorder, BadgeBorderStroke), boxRect, BadgeCorner, BadgeCorner);
        var sharedBottomY = StudioAnnotationGeometry.SnapToPhysicalPixel(boxRect.Y + boxRect.Height * 0.5d + metrics.InkHeight * 0.5d, dpr);
        DrawSnappedText(context, text,
            boxRect.X + (boxRect.Width - text.WidthIncludingTrailingWhitespace) * 0.5d,
            sharedBottomY - metrics.InkBottomY,
            dpr);
    }

    private static void DrawPenetratingVertical(
        DrawingContext context,
        Pen inPen,
        Pen outPen,
        double x,
        double insideStartY,
        double barEdgeY,
        double exclusionEdgeY,
        double outsideEndY,
        double dpr)
    {
        var sx  = Snap(x, ExtensionStroke, dpr);
        var dir = outsideEndY >= exclusionEdgeY ? 1d : -1d;
        DrawLine(context, inPen, new Point(sx, insideStartY), new Point(sx, barEdgeY));
        var extStartY = exclusionEdgeY + dir * StudioAnnotationGeometry.ExtensionGap;
        if ((outsideEndY - extStartY) * dir > 1d)
        {
            DrawLine(context, outPen, new Point(sx, extStartY), new Point(sx, outsideEndY));
        }
    }

    private static void DrawPenetratingHorizontal(
        DrawingContext context,
        Pen inPen,
        Pen outPen,
        double y,
        double insideStartX,
        double barEdgeX,
        double exclusionEdgeX,
        double outsideEndX,
        double dpr)
    {
        var sy  = Snap(y, ExtensionStroke, dpr);
        var dir = outsideEndX >= exclusionEdgeX ? 1d : -1d;
        DrawLine(context, inPen, new Point(insideStartX, sy), new Point(barEdgeX, sy));
        var extStartX = exclusionEdgeX + dir * StudioAnnotationGeometry.ExtensionGap;
        if ((outsideEndX - extStartX) * dir > 1d)
        {
            DrawLine(context, outPen, new Point(extStartX, sy), new Point(outsideEndX, sy));
        }
    }

    private static void DrawExternalExtensionVertical(DrawingContext context, Pen extPen, double x, double exclusionEdgeY, double endY, double dpr)
    {
        var sx     = Snap(x, ExtensionStroke, dpr);
        var dir    = endY >= exclusionEdgeY ? 1d : -1d;
        var startY = exclusionEdgeY + dir * StudioAnnotationGeometry.ExtensionGap;
        if ((endY - startY) * dir > 1d)
        {
            DrawLine(context, extPen, new Point(sx, startY), new Point(sx, endY));
        }
    }

    private static void DrawExternalExtensionHorizontal(DrawingContext context, Pen extPen, double y, double exclusionEdgeX, double endX, double dpr)
    {
        var sy     = Snap(y, ExtensionStroke, dpr);
        var dir    = endX >= exclusionEdgeX ? 1d : -1d;
        var startX = exclusionEdgeX + dir * StudioAnnotationGeometry.ExtensionGap;
        if ((endX - startX) * dir > 1d)
        {
            DrawLine(context, extPen, new Point(startX, sy), new Point(endX, sy));
        }
    }

    private static void DrawTCapHorizontal(DrawingContext context, Pen linePen, Pen capPen, double x1, double x2, double y, double dpr)
    {
        var sy  = Snap(y, PrimaryStroke, dpr);
        var sx1 = Snap(x1, PrimaryStroke, dpr);
        var sx2 = Snap(x2, PrimaryStroke, dpr);
        DrawLine(context, linePen, new Point(sx1, sy), new Point(sx2, sy));
        DrawLine(context, capPen, new Point(sx1, sy - TCapHalfSpan), new Point(sx1, sy + TCapHalfSpan));
        DrawLine(context, capPen, new Point(sx2, sy - TCapHalfSpan), new Point(sx2, sy + TCapHalfSpan));
    }

    private static void DrawTCapVertical(DrawingContext context, Pen linePen, Pen capPen, double y1, double y2, double x, double dpr)
    {
        var sx  = Snap(x, PrimaryStroke, dpr);
        var sy1 = Snap(y1, PrimaryStroke, dpr);
        var sy2 = Snap(y2, PrimaryStroke, dpr);
        DrawLine(context, linePen, new Point(sx, sy1), new Point(sx, sy2));
        DrawLine(context, capPen, new Point(sx - TCapHalfSpan, sy1), new Point(sx + TCapHalfSpan, sy1));
        DrawLine(context, capPen, new Point(sx - TCapHalfSpan, sy2), new Point(sx + TCapHalfSpan, sy2));
    }

    private static void DrawSecondaryTickHorizontal(DrawingContext context, Pen pen, double x1, double x2, double y, double dpr)
    {
        var sy  = Snap(y, SecondaryStroke, dpr);
        var sx1 = Snap(x1, SecondaryStroke, dpr);
        var sx2 = Snap(x2, SecondaryStroke, dpr);
        DrawLine(context, pen, new Point(sx1, sy), new Point(sx2, sy));
        DrawLine(context, pen, new Point(sx1, sy - 3d), new Point(sx1, sy + 3d));
        DrawLine(context, pen, new Point(sx2, sy - 3d), new Point(sx2, sy + 3d));
    }

    private static void DrawSecondaryTickVertical(DrawingContext context, Pen pen, double y1, double y2, double x, double dpr)
    {
        var sx  = Snap(x, SecondaryStroke, dpr);
        var sy1 = Snap(y1, SecondaryStroke, dpr);
        var sy2 = Snap(y2, SecondaryStroke, dpr);
        DrawLine(context, pen, new Point(sx, sy1), new Point(sx, sy2));
        DrawLine(context, pen, new Point(sx - 3d, sy1), new Point(sx + 3d, sy1));
        DrawLine(context, pen, new Point(sx - 3d, sy2), new Point(sx + 3d, sy2));
    }

    private static void DrawLine(DrawingContext context, Pen pen, Point p1, Point p2) =>
        context.DrawLine(pen, p1, p2);

    private static double Snap(double value, double strokeWidth, double dpr) =>
        StudioAnnotationGeometry.SnapStrokeCoordinate(value, strokeWidth, dpr);

    private static string FormatDuNumberOnly(double du) =>
        Math.Round(du, 1).ToString("0.#", CultureInfo.InvariantCulture);

    private FontFamily ResolveUiFontFamily()
    {
        if (_cachedUiFontFamily is not null)
        {
            return _cachedUiFontFamily;
        }

        _cachedUiFontFamily = this.TryFindResource("Font.UI", ActualThemeVariant, out var value)
                              && value is FontFamily fontFamily
            ? fontFamily
            : FontFamily.Default;
        return _cachedUiFontFamily;
    }

    /// <summary>
    /// 测量当前 Font.UI 字体栈下代表性字形的真实墨迹底边与高度（中文取“国”，西文/数字取“0H”），
    /// 让中西文与数字分段对齐到同一条视觉水平底线并整体居中，自动适应任意字体更换，无需硬编码像素偏移。
    /// </summary>
    private OpticalTextMetrics ResolveOpticalMetrics(double fontSize, bool isCjk, FontWeight weight)
    {
        var key = (fontSize, isCjk, weight);
        if (_opticalMetricsCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var sampleText = isCjk ? "国" : "0H";
        var sample     = CreateText(sampleText, Brushes.Black, fontSize, weight);
        OpticalTextMetrics metrics;
        var bounds = sample.BuildGeometry(default)?.Bounds ?? default;
        if (bounds.Height > 0d && double.IsFinite(bounds.Top) && double.IsFinite(bounds.Bottom))
        {
            metrics = new OpticalTextMetrics(bounds.Bottom, bounds.Height);
        }
        else
        {
            var bottomY = StudioAnnotationGeometry.ComputeOpticalInkBottomY(
                sample.Height, sample.Extent, sample.OverhangAfter);
            var inkH = sample.Extent > 0d && double.IsFinite(sample.Extent) ? sample.Extent : sample.Height;
            metrics = new OpticalTextMetrics(bottomY, inkH);
        }

        _opticalMetricsCache[key] = metrics;
        return metrics;
    }

    private FormattedText CreateText(string text, IBrush brush, double fontSize, FontWeight weight) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(ResolveUiFontFamily(), FontStyle.Normal, weight), fontSize, brush);

    /// <summary>
    /// 在单个 FormattedText 中按区间设置前景色与字重，保证中英文及数字混排共享同一排版基线，
    /// 并保留完整的词间空格不被段尾截断。
    /// </summary>
    private FormattedText CreateRichText(
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        double fontSize,
        IBrush defaultBrush)
    {
        var fullText  = string.Concat(segments.Select(static s => s.Text));
        var formatted = new FormattedText(
            fullText,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(ResolveUiFontFamily(), FontStyle.Normal, FontWeight.Normal),
            fontSize,
            defaultBrush);
        var offset = 0;
        foreach (var (text, brush, bold) in segments)
        {
            if (text.Length == 0)
            {
                continue;
            }

            formatted.SetForegroundBrush(brush, offset, text.Length);
            if (bold)
            {
                formatted.SetFontWeight(FontWeight.SemiBold, offset, text.Length);
            }

            offset += text.Length;
        }

        return formatted;
    }

    private FormattedText CreateDualUnitLabel(double du, ResolvedPalette palette, double fontSize, FontWeight valueWeight)
    {
        var fullText = FormatDuNumberOnly(du) + " du";
        var numLen   = fullText.Length - 3;
        var formatted = new FormattedText(
            fullText,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(ResolveUiFontFamily(), FontStyle.Normal, FontWeight.Normal),
            fontSize,
            palette.BadgeUnitText);
        if (numLen > 0)
        {
            formatted.SetForegroundBrush(palette.BadgeValueText, 0, numLen);
            formatted.SetFontWeight(valueWeight, 0, numLen);
        }

        return formatted;
    }

    private static void DrawSnappedText(DrawingContext context, FormattedText text, double x, double y, double dpr) =>
        context.DrawText(text, new Point(
            StudioAnnotationGeometry.SnapToPhysicalPixel(x, dpr),
            StudioAnnotationGeometry.SnapToPhysicalPixel(y, dpr)));

    private static void DrawTextRunsCenteredX(DrawingContext context, FormattedText label, double centerX, double y, double dpr) =>
        DrawSnappedText(context, label, centerX - label.WidthIncludingTrailingWhitespace * 0.5d, y, dpr);

    private static void DrawTextRunsSide(DrawingContext context, FormattedText label, double anchorX, double centerY, bool alignRight, double dpr)
    {
        var x = alignRight ? anchorX - label.WidthIncludingTrailingWhitespace : anchorX;
        var y = centerY - label.Height * 0.5d;
        DrawSnappedText(context, label, x, y, dpr);
    }

    private ResolvedPalette ResolvePalette()
    {
        var isDark   = ResolveIsDarkTheme();
        var fallbackTheme = BuiltInThemes.All[0];
        var fallback = ThemeService.DeriveAnnotationPalette(
            isDark ? fallbackTheme.Dark : fallbackTheme.Light, isDark);

        IBrush ResolveBrush(string key, Models.Templates.ArgbColor fallbackColor, double opacityScale = 1d)
        {
            if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is ISolidColorBrush found)
            {
                return opacityScale < 0.999d
                    ? new ImmutableSolidColorBrush(found.Color, opacityScale)
                    : found;
            }

            return new ImmutableSolidColorBrush(
                Color.FromArgb(fallbackColor.Alpha, fallbackColor.Red, fallbackColor.Green, fallbackColor.Blue),
                opacityScale);
        }

        return new ResolvedPalette(
            SelectionLine: ResolveBrush("Brush.Annotation.SelectionLine", fallback.SelectionLine),
            HoverLine: ResolveBrush("Brush.Annotation.SelectionLine", fallback.SelectionLine, 0.70d),
            PenetratingLine: ResolveBrush("Brush.Annotation.PenetratingLine", fallback.PenetratingLine),
            PrimaryLine: ResolveBrush("Brush.Annotation.PrimaryLine", fallback.PrimaryLine),
            PrimaryCap: ResolveBrush("Brush.Annotation.PrimaryCap", fallback.PrimaryCap),
            SecondaryLine: ResolveBrush("Brush.Annotation.SecondaryLine", fallback.SecondaryLine),
            ExtensionLine: ResolveBrush("Brush.Annotation.ExtensionLine", fallback.ExtensionLine),
            BadgeFill: ResolveBrush("Brush.Annotation.BadgeFill", fallback.BadgeFill),
            BadgeBorder: ResolveBrush("Brush.Annotation.BadgeBorder", fallback.BadgeBorder),
            BadgeValueText: ResolveBrush("Brush.Annotation.BadgeValueText", fallback.BadgeValueText),
            BadgeUnitText: ResolveBrush("Brush.Annotation.BadgeUnitText", fallback.BadgeUnitText),
            HandleFill: ResolveBrush("Brush.Annotation.HandleFill", fallback.HandleFill));
    }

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

    private sealed record ResolvedPalette(
        IBrush SelectionLine,
        IBrush HoverLine,
        IBrush PenetratingLine,
        IBrush PrimaryLine,
        IBrush PrimaryCap,
        IBrush SecondaryLine,
        IBrush ExtensionLine,
        IBrush BadgeFill,
        IBrush BadgeBorder,
        IBrush BadgeValueText,
        IBrush BadgeUnitText,
        IBrush HandleFill);
}
