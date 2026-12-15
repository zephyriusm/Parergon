using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Utilities;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Appearance;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Studio;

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
    FrameSide? HighlightSide,
    string? SelectedNodeId = null,
    bool SelectedHasBorder = false,
    bool HoveredHasBorder = false);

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
    private const double BadgeCorner       = 6.0d;
    private const double BadgeFontSize       = 12.0d;
    private const double InlineTagFontSize   = 12.0d;
    private const double RulerFontSize       = 11.0d; // 画布外围纯数字/单位 du 标尺刻度
    private const double CompactTickFontSize = 10.0d; // 极窄交错段/间隙纯数字刻度（显式豁免备案，仅绘制纯数字）
    private static readonly FontFeatureCollection TabularNumbersFeatures = FontFeatureCollection.Parse("tnum");
    private const double BadgeDotDiameter  = 6.0d;
    private const double BadgeDotGap       = 6.0d;
    private const double InnerTrackGap     = 26.0d;
    private const double OuterTrackGap     = 48.0d;
    private const double ChainTrackGap     = 70.0d;
    private const double BadgeGapFromBar   = 10.0d;

    private static readonly DashStyle LongDash        = new([6, 4], 0);
    private static readonly DashStyle HoverBorderDash = new([4, 3], 0);

    private StudioPreviewOverlaySnapshot? _snapshot;
    private FontFamily?                   _cachedUiFontFamily;
    private bool                          _themeHooked;
    private string?                       _lastObservedInfoBarSelectedId;
    private bool                          _hasObservedInfoBarSelection;
    private DispatcherTimer?              _flashTimer;
    private DateTime                      _flashStartUtc;
    private double                        _flashOpacity;

    internal double CurrentFlashOpacity => _flashOpacity;

    internal void UpdateSnapshot(StudioPreviewOverlaySnapshot? snapshot)
    {
        _snapshot = snapshot;
        UpdateSelectionFlashState(snapshot);
        InvalidateVisual();
    }

    private void UpdateSelectionFlashState(StudioPreviewOverlaySnapshot? snapshot)
    {
        if (snapshot is null || !snapshot.IsInfoBarView)
        {
            StopSelectionFlash();
            _hasObservedInfoBarSelection   = false;
            _lastObservedInfoBarSelectedId = null;
            return;
        }

        if (snapshot.Density != AnnotationDensityLevel.Off)
        {
            StopSelectionFlash();
            _hasObservedInfoBarSelection   = true;
            _lastObservedInfoBarSelectedId = snapshot.SelectedNodeId;
            return;
        }

        if (string.IsNullOrEmpty(snapshot.SelectedNodeId) || snapshot.SelectedRegions.Count == 0)
        {
            StopSelectionFlash();
            _hasObservedInfoBarSelection   = true;
            _lastObservedInfoBarSelectedId = null;
            return;
        }

        var selectionChanged = _hasObservedInfoBarSelection
                               && !string.Equals(_lastObservedInfoBarSelectedId, snapshot.SelectedNodeId,
                                   StringComparison.Ordinal);
        _hasObservedInfoBarSelection   = true;
        _lastObservedInfoBarSelectedId = snapshot.SelectedNodeId;
        if (selectionChanged)
        {
            StartSelectionFlash();
        }
    }

    private void StartSelectionFlash()
    {
        _flashStartUtc = DateTime.UtcNow;
        _flashOpacity  = StudioAnnotationGeometry.ComputeSelectionFlashOpacity(0d);
        if (_flashTimer is null)
        {
            _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _flashTimer.Tick += OnFlashTimerTick;
        }

        if (!_flashTimer.IsEnabled)
        {
            _flashTimer.Start();
        }
    }

    internal void AdvanceSelectionFlash(double elapsedMs)
    {
        _flashOpacity = StudioAnnotationGeometry.ComputeSelectionFlashOpacity(elapsedMs);
        if (_flashOpacity <= 0d)
        {
            StopSelectionFlash();
        }

        InvalidateVisual();
    }

    private void OnFlashTimerTick(object? sender, EventArgs e) =>
        AdvanceSelectionFlash((DateTime.UtcNow - _flashStartUtc).TotalMilliseconds);

    private void StopSelectionFlash()
    {
        if (_flashTimer is { IsEnabled: true })
        {
            _flashTimer.Stop();
        }

        _flashOpacity = 0d;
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
        StopSelectionFlash();
        if (_flashTimer is not null)
        {
            _flashTimer.Tick -= OnFlashTimerTick;
            _flashTimer       = null;
        }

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
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeResourcesChanged(object? sender, EventArgs e)
    {
        _cachedUiFontFamily = null;
        InvalidateVisual();
    }

    private void OnApplicationResourcesChanged(object? sender, ResourcesChangedEventArgs e)
    {
        _cachedUiFontFamily = null;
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

        // 成片视图（!IsInfoBarView）保持纯净观感，不绘制节点选中框与悬停框；
        // 仅当选中顶层画布布局且标注未关闭时显示外侧厚度标尺。
        if (!snap.IsInfoBarView)
        {
            if (snap.Density != AnnotationDensityLevel.Off && snap.IsCanvasSelected && snap.CanvasBounds is { } canvasDu)
            {
                DrawCanvasExternalGuides(context, snap, canvasDu, ToView, palette, dpr);
            }

            return;
        }

        // 信息栏标注关闭（Off）时隐藏常驻选框、悬停框与标尺；若切换选区触发了闪烁提醒，则柔和绘制临时选框。
        if (snap.Density == AnnotationDensityLevel.Off)
        {
            if (_flashOpacity > 0d)
            {
                using (context.PushOpacity(_flashOpacity))
                {
                    foreach (var region in snap.SelectedRegions)
                    {
                        DrawSelectionBox(context, ToView(region), palette, dpr,
                            snap.SelectedHasBorder, drawHandles: false);
                    }
                }
            }

            return;
        }

        // 1. 信息栏交互选框与悬停轮廓（带边框容器外推避让，防止双实线粘连与控制点压角）
        foreach (var region in snap.SelectedRegions)
        {
            DrawSelectionBox(context, ToView(region), palette, dpr, snap.SelectedHasBorder, drawHandles: true);
        }

        if (!snap.IsHoveringSelectedNode)
        {
            foreach (var region in snap.HoveredRegions)
            {
                DrawHoverBox(context, ToView(region), palette, dpr, snap.HoveredHasBorder);
            }
        }

        // 2. 信息栏视图（兼容横向、竖向及叠加信息栏）
        if (snap.InfoBarRuler is { } infoRuler)
        {
            DrawInfoBarAnnotations(context, snap, infoRuler, ToView, palette, dpr);
        }
    }

    private static void DrawSelectionBox(
        DrawingContext context,
        Rect rawRect,
        ResolvedPalette palette,
        double dpr,
        bool hasVisibleBorder = false,
        bool drawHandles = true)
    {
        if (rawRect.Width <= 0d || rawRect.Height <= 0d)
        {
            return;
        }

        var padding = StudioAnnotationGeometry.ResolveSelectionPadding(hasVisibleBorder);
        var snapped = StudioAnnotationGeometry.SnapOuterStrokeRect(rawRect, PrimaryStroke, dpr, padding);
        var boxPen  = new Pen(palette.SelectionLine, PrimaryStroke);
        context.DrawRectangle(null, boxPen, snapped);

        if (!drawHandles || !StudioAnnotationGeometry.ShouldDrawCornerHandles(rawRect))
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

    private static void DrawHoverBox(
        DrawingContext context,
        Rect rawRect,
        ResolvedPalette palette,
        double dpr,
        bool hasVisibleBorder = false)
    {
        if (rawRect.Width <= 0d || rawRect.Height <= 0d)
        {
            return;
        }

        var padding = StudioAnnotationGeometry.ResolveSelectionPadding(hasVisibleBorder);
        var snapped = StudioAnnotationGeometry.SnapOuterStrokeRect(rawRect, SecondaryStroke, dpr, padding);
        var pen     = hasVisibleBorder
            ? new Pen(palette.HoverLine, SecondaryStroke, HoverBorderDash, PenLineCap.Round)
            : new Pen(palette.HoverLine, SecondaryStroke);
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

        var isHovering       = snap.HoveredRegions.Count > 0 && snap.HoveredSizeDu is not null;
        var regions          = isHovering ? snap.HoveredRegions : snap.SelectedRegions;
        var sizeDu           = isHovering ? snap.HoveredSizeDu : snap.SelectedSizeDu;
        var name             = isHovering ? snap.HoveredName : snap.SelectedName;
        var neighbor         = isHovering ? snap.HoveredNeighborSpan : snap.SelectedNeighborSpan;
        var targetHasBorder  = isHovering ? snap.HoveredHasBorder : snap.SelectedHasBorder;

        var hasTarget  = regions.Count > 0 && sizeDu is not null;
        var targetView = hasTarget ? toView(regions[0]) : toView(ruler.ContentBounds);
        var targetSize = sizeDu ?? new DuSize(ruler.ContentBounds.Width, ruler.ContentBounds.Height);

        TextLayout?                verticalBarHLabel    = null;
        TextLayout?                verticalTargetHLabel = null;
        VerticalRulerTrackOffsets? verticalOffsets      = null;
        if (!ruler.IsHorizontal && snap.Density >= AnnotationDensityLevel.Standard)
        {
            verticalBarHLabel    = CreateDualUnitLabel(ruler.BarBounds.Height, palette, RulerFontSize, FontWeight.Medium);
            verticalTargetHLabel = hasTarget ? CreateDualUnitLabel(targetSize.Height, palette, RulerFontSize, FontWeight.SemiBold) : null;
            verticalOffsets = StudioAnnotationGeometry.ComputeVerticalRulerTrackOffsets(
                InnerTrackGap,
                OuterTrackGap,
                ChainTrackGap,
                verticalTargetHLabel?.WidthIncludingTrailingWhitespace ?? 0d,
                verticalBarHLabel.WidthIncludingTrailingWhitespace);
        }

        var verticalRequiredSpace = verticalOffsets is { } vo
            ? (snap.Density >= AnnotationDensityLevel.Detailed ? vo.ChainOffset + 34d : vo.TotalRequiredWidth)
            : 118d;

        // 判断主轴放置方向（当右侧/底部视口空间不足时自动翻转）
        var placeMainHigh = ruler.IsHorizontal
            ? StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom, 96d, preferHigh: true)
            : StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, verticalRequiredSpace, preferHigh: true);

        if (snap.Density >= AnnotationDensityLevel.Standard)
        {
            if (ruler.IsHorizontal)
            {
                DrawHorizontalDualRulers(context, snap, ruler, barView, exclusionRect,
                    hasTarget ? targetView : null, hasTarget ? targetSize : null,
                    targetHasBorder, neighbor, placeMainHigh, palette, dpr);
            }
            else
            {
                DrawVerticalDualRulers(context, snap, ruler, barView, exclusionRect,
                    hasTarget ? targetView : null, hasTarget ? targetSize : null,
                    targetHasBorder, neighbor, placeMainHigh, verticalOffsets!.Value,
                    verticalBarHLabel!, verticalTargetHLabel, palette, dpr);
            }
        }

        if (snap.Density >= AnnotationDensityLevel.Detailed)
        {
            DrawDetailedChainRuler(context, ruler, barView, exclusionRect, placeMainHigh,
                verticalOffsets?.ChainOffset ?? ChainTrackGap, palette, dpr);
        }

        if (hasTarget)
        {
            // 主轴标尺与外部圆角标签默认分置两侧（横版标尺在下/标签在上，竖版标尺在右/标签在左）；
            // 并按当前档位占用的外置轨道深度外推标尺侧排斥区，防止空间不足翻转回同侧时压到标尺文字。
            var badgeAnchorRect = ExpandForRulerTracks(
                exclusionRect, snap.Density, ruler.IsHorizontal, placeMainHigh, verticalOffsets);
            var preferBadgeOnLowSide = snap.Density >= AnnotationDensityLevel.Standard && placeMainHigh;
            var placement = ComputeBadgeLayout(
                targetView, badgeAnchorRect, isHovering, name, targetSize, ruler.IsHorizontal,
                palette, preferLowSide: preferBadgeOnLowSide);
            DrawExternalBadge(context, placement, dpr, palette);
        }
    }

    private static Rect ExpandForRulerTracks(
        Rect exclusionRect,
        AnnotationDensityLevel density,
        bool isHorizontal,
        bool placeMainHigh,
        VerticalRulerTrackOffsets? verticalOffsets)
    {
        var extra = isHorizontal
            ? density switch
            {
                AnnotationDensityLevel.Standard => OuterTrackGap + 12d,
                AnnotationDensityLevel.Detailed => ChainTrackGap + 24d,
                _ => 0d,
            }
            : density switch
            {
                AnnotationDensityLevel.Standard => verticalOffsets?.TotalRequiredWidth ?? (OuterTrackGap + 12d),
                AnnotationDensityLevel.Detailed => verticalOffsets is { } vo ? vo.ChainOffset + 34d : ChainTrackGap + 24d,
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
        bool targetHasBorder,
        (double PrevEdge, double NextEdge)? neighbor,
        bool placeBelow,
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
        var borderGap = targetHasBorder
            ? StudioAnnotationGeometry.BorderedSelectionPadding + PrimaryStroke
            : 0d;

        // 外层：整条信息栏总宽对照标尺（1.5px SecondaryLine）
        var outerY = Snap(mainEdge + mainDir * OuterTrackGap, SecondaryStroke, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Left, mainEdge, outerY + mainDir * 3d, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Right, mainEdge, outerY + mainDir * 3d, dpr);
        DrawSecondaryTickHorizontal(context, secondaryPen, barView.Left, barView.Right, outerY, dpr);
        var barWLabel = CreateDualUnitLabel(ruler.BarBounds.Width, palette, RulerFontSize, FontWeight.Medium);
        DrawTextRunsCenteredX(context, barWLabel, barView.Center.X,
            placeBelow ? outerY + 4d : outerY - barWLabel.Height - 4d, dpr);

        // 内层：目标元素宽度主标尺（2.0px PrimaryLine + 8px T 形微帽）
        if (targetView is { } tv && targetSize is { } ts)
        {
            var innerY = Snap(mainEdge + mainDir * InnerTrackGap, PrimaryStroke, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv.Left,
                (placeBelow ? tv.Bottom : tv.Top) + mainDir * borderGap, barEdge, mainEdge, innerY + mainDir * 4d, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv.Right,
                (placeBelow ? tv.Bottom : tv.Top) + mainDir * borderGap, barEdge, mainEdge, innerY + mainDir * 4d, dpr);
            DrawTCapHorizontal(context, primaryPen, capPen, tv.Left, tv.Right, innerY, dpr);

            var wLabel = CreateDualUnitLabel(ts.Width, palette, RulerFontSize, FontWeight.SemiBold);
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

        // 交叉轴（左右高度双轨）：单侧空间不足时自动将总高与容器高分置左右两侧
        var barHLabel         = CreateDualUnitLabel(ruler.BarBounds.Height, palette, RulerFontSize, FontWeight.Medium);
        var targetHLabel      = targetSize is { } tsH ? CreateDualUnitLabel(tsH.Height, palette, RulerFontSize, FontWeight.SemiBold) : null;
        var innerHStackedOff  = 22d + Math.Max(barHLabel.WidthIncludingTrailingWhitespace + 14d, 44d);
        CrossAxisDualSides crossSides;
        if (targetView is not null && targetHLabel is not null)
        {
            var sameSideReq = innerHStackedOff + 6d + targetHLabel.WidthIncludingTrailingWhitespace + 8d;
            var singleReq   = 22d + 6d + Math.Max(barHLabel.WidthIncludingTrailingWhitespace, targetHLabel.WidthIncludingTrailingWhitespace) + 8d;
            crossSides = StudioAnnotationGeometry.ResolveCrossAxisDualSides(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, sameSideReq, singleReq, preferHigh: true);
        }
        else
        {
            var singleReq  = 22d + 6d + barHLabel.WidthIncludingTrailingWhitespace + 8d;
            var singleHigh = StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Left, Bounds.Width - exclusionRect.Right, singleReq, preferHigh: true);
            crossSides = new CrossAxisDualSides(singleHigh, singleHigh);
        }

        var barHOnRight = crossSides.OuterOnHighSide;
        var barHDir     = barHOnRight ? 1d : -1d;
        var barHEdge    = barHOnRight ? exclusionRect.Right : exclusionRect.Left;
        var barHTrackX  = Snap(barHEdge + barHDir * 22d, SecondaryStroke, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Top, barHEdge, barHTrackX + barHDir * 3d, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Bottom, barHEdge, barHTrackX + barHDir * 3d, dpr);
        DrawSecondaryTickVertical(context, secondaryPen, barView.Top, barView.Bottom, barHTrackX, dpr);
        DrawTextRunsSide(context, barHLabel,
            barHOnRight ? barHTrackX + 6d : barHTrackX - 6d,
            barView.Center.Y, alignRight: !barHOnRight, dpr);

        if (targetView is { } tv2 && targetHLabel is not null)
        {
            var targetHOnRight = crossSides.InnerOnHighSide;
            var targetHDir     = targetHOnRight ? 1d : -1d;
            var targetHEdge    = targetHOnRight ? exclusionRect.Right : exclusionRect.Left;
            var targetBarEdge  = targetHOnRight ? barView.Right : barView.Left;
            var innerOffset    = crossSides.IsSplit ? 22d : innerHStackedOff;
            var innerHTrackX   = Snap(targetHEdge + targetHDir * innerOffset, PrimaryStroke, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv2.Top,
                (targetHOnRight ? tv2.Right : tv2.Left) + targetHDir * borderGap, targetBarEdge, targetHEdge, innerHTrackX + targetHDir * 4d, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv2.Bottom,
                (targetHOnRight ? tv2.Right : tv2.Left) + targetHDir * borderGap, targetBarEdge, targetHEdge, innerHTrackX + targetHDir * 4d, dpr);
            DrawTCapVertical(context, primaryPen, capPen, tv2.Top, tv2.Bottom, innerHTrackX, dpr);
            DrawTextRunsSide(context, targetHLabel,
                targetHOnRight ? innerHTrackX + 6d : innerHTrackX - 6d,
                tv2.Center.Y, alignRight: !targetHOnRight, dpr);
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
        bool targetHasBorder,
        (double PrevEdge, double NextEdge)? neighbor,
        bool placeRight,
        VerticalRulerTrackOffsets verticalOffsets,
        TextLayout barHLabel,
        TextLayout? targetHLabel,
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
        var borderGap = targetHasBorder
            ? StudioAnnotationGeometry.BorderedSelectionPadding + PrimaryStroke
            : 0d;

        // 外层：竖向信息栏总高度标尺（按内层标签实测宽度动态外推，避免与内层文字穿线重叠）
        var outerX = Snap(mainEdge + mainDir * verticalOffsets.OuterOffset, SecondaryStroke, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Top, mainEdge, outerX + mainDir * 3d, dpr);
        DrawExternalExtensionHorizontal(context, extPen, barView.Bottom, mainEdge, outerX + mainDir * 3d, dpr);
        DrawSecondaryTickVertical(context, secondaryPen, barView.Top, barView.Bottom, outerX, dpr);
        DrawTextRunsSide(context, barHLabel,
            placeRight ? outerX + 6d : outerX - 6d,
            barView.Center.Y, alignRight: !placeRight, dpr);

        // 内层：竖向容器高度主标尺
        if (targetView is { } tv && targetHLabel is not null)
        {
            var innerX = Snap(mainEdge + mainDir * verticalOffsets.InnerOffset, PrimaryStroke, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv.Top,
                (placeRight ? tv.Right : tv.Left) + mainDir * borderGap, barEdge, mainEdge, innerX + mainDir * 4d, dpr);
            DrawPenetratingHorizontal(context, inPen, extPen, tv.Bottom,
                (placeRight ? tv.Right : tv.Left) + mainDir * borderGap, barEdge, mainEdge, innerX + mainDir * 4d, dpr);
            DrawTCapVertical(context, primaryPen, capPen, tv.Top, tv.Bottom, innerX, dpr);
            DrawTextRunsSide(context, targetHLabel,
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

        // 交叉轴（上下宽度双轨）：窄边单侧放不下双轨时自动拆分为顶部总宽 + 底部元素宽
        CrossAxisDualSides crossSides;
        if (targetView is not null)
        {
            crossSides = StudioAnnotationGeometry.ResolveCrossAxisDualSides(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom,
                sameSideRequired: 76d, singleTrackRequired: 38d, preferHigh: true);
        }
        else
        {
            var singleHigh = StudioAnnotationGeometry.ChooseOuterSide(
                exclusionRect.Top, Bounds.Height - exclusionRect.Bottom, 38d, preferHigh: true);
            crossSides = new CrossAxisDualSides(singleHigh, singleHigh);
        }

        var barWBelow   = crossSides.OuterOnHighSide;
        var barWDir     = barWBelow ? 1d : -1d;
        var barWEdge    = barWBelow ? exclusionRect.Bottom : exclusionRect.Top;
        var barWTrackY  = Snap(barWEdge + barWDir * 20d, SecondaryStroke, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Left, barWEdge, barWTrackY + barWDir * 3d, dpr);
        DrawExternalExtensionVertical(context, extPen, barView.Right, barWEdge, barWTrackY + barWDir * 3d, dpr);
        DrawSecondaryTickHorizontal(context, secondaryPen, barView.Left, barView.Right, barWTrackY, dpr);
        var barWLabel = CreateDualUnitLabel(ruler.BarBounds.Width, palette, RulerFontSize, FontWeight.Medium);
        DrawTextRunsCenteredX(context, barWLabel, barView.Center.X,
            barWBelow ? barWTrackY + 4d : barWTrackY - barWLabel.Height - 4d, dpr);

        if (targetView is { } tv2 && targetSize is { } ts2)
        {
            var targetWBelow  = crossSides.InnerOnHighSide;
            var targetWDir    = targetWBelow ? 1d : -1d;
            var targetWEdge   = targetWBelow ? exclusionRect.Bottom : exclusionRect.Top;
            var targetBarEdge = targetWBelow ? barView.Bottom : barView.Top;
            var innerWTrackY  = Snap(targetWEdge + targetWDir * (crossSides.IsSplit ? 20d : 44d), PrimaryStroke, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv2.Left,
                (targetWBelow ? tv2.Bottom : tv2.Top) + targetWDir * borderGap, targetBarEdge, targetWEdge, innerWTrackY + targetWDir * 4d, dpr);
            DrawPenetratingVertical(context, inPen, extPen, tv2.Right,
                (targetWBelow ? tv2.Bottom : tv2.Top) + targetWDir * borderGap, targetBarEdge, targetWEdge, innerWTrackY + targetWDir * 4d, dpr);
            DrawTCapHorizontal(context, primaryPen, capPen, tv2.Left, tv2.Right, innerWTrackY, dpr);
            var wLabel = CreateDualUnitLabel(ts2.Width, palette, RulerFontSize, FontWeight.SemiBold);
            DrawTextRunsCenteredX(context, wLabel, tv2.Center.X,
                targetWBelow ? innerWTrackY + 4d : innerWTrackY - wLabel.Height - 4d, dpr);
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
        var gTxt  = CreateText(FormatDuNumberOnly(gapDu), palette.BadgeUnitText, CompactTickFontSize, FontWeight.Normal);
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
        double verticalChainOffset,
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
                var text = CreateText(seg.Label, palette.BadgeValueText, CompactTickFontSize, FontWeight.Medium);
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
            var trackX   = Snap(mainEdge + mainDir * verticalChainOffset, SecondaryStroke, dpr);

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
                var text = CreateText(seg.Label, palette.BadgeValueText, CompactTickFontSize, FontWeight.Medium);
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
                        var text = CreateText(guide.Label, palette.SecondaryLine, RulerFontSize, FontWeight.Normal);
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
                        var text = CreateText(guide.Label, palette.SecondaryLine, RulerFontSize, FontWeight.Normal);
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

    private sealed record BadgeBuildResult(
        ExternalBadgePlacement Placement,
        TextLayout Text,
        double InkTop,
        double InkHeight,
        IBrush? StatusDotBrush);

    private BadgeBuildResult ComputeBadgeLayout(
        Rect targetView,
        Rect exclusionRect,
        bool isHovering,
        string name,
        DuSize size,
        bool isHorizontalBar,
        ResolvedPalette palette,
        bool preferLowSide = false)
    {
        var segments = new List<(string Text, IBrush Brush, bool Bold)>(8);
        void AppendGroup(params (string Text, IBrush Brush, bool Bold)[] group)
        {
            if (segments.Count > 0)
            {
                segments.Add((" · ", palette.BadgeUnitText, false));
            }

            segments.AddRange(group);
        }

        if (isHovering)
        {
            AppendGroup(("悬停", palette.BadgeUnitText, false));
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            AppendGroup((name, palette.BadgeValueText, true));
        }

        AppendGroup(
            (FormatDuNumberOnly(size.Width), palette.BadgeValueText, true),
            (" × ", palette.BadgeUnitText, false),
            (FormatDuNumberOnly(size.Height), palette.BadgeValueText, true),
            (" du", palette.BadgeUnitText, false));
        var dotBrush = isHovering ? palette.HoverLine : palette.SelectionLine;
        return ComputeSegmentBadgeLayout(targetView, exclusionRect, isHorizontalBar, segments, palette, preferLowSide, dotBrush);
    }

    private BadgeBuildResult ComputeSegmentBadgeLayout(
        Rect targetView,
        Rect exclusionRect,
        bool isHorizontalBar,
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        ResolvedPalette palette,
        bool preferLowSide = false,
        IBrush? statusDotBrush = null)
    {
        const double padX = 10d;
        const double padY = 6d;

        var text                = CreateRichText(segments, BadgeFontSize, palette.BadgeValueText);
        var (inkTop, inkHeight) = MeasureSingleLineInkBounds(text);
        var dotReserve          = statusDotBrush is not null ? BadgeDotDiameter + BadgeDotGap : 0d;
        var visualH             = Math.Ceiling(Math.Max(inkHeight, BadgeFontSize));
        var badgeSize           = new Size(Math.Ceiling(dotReserve + text.WidthIncludingTrailingWhitespace) + padX * 2d, visualH + padY * 2d);
        var placement           = StudioAnnotationGeometry.ComputeExternalBadgePlacement(
            targetView, exclusionRect, badgeSize, Bounds.Size, isHorizontalBar,
            BadgeGapFromBar, StudioAnnotationGeometry.DefaultViewportSafeMargin, preferLowSide);
        return new BadgeBuildResult(placement, text, inkTop, inkHeight, statusDotBrush);
    }

    private static BoxShadows CreateBadgeShadow(bool isDark) => new(new BoxShadow
    {
        OffsetY = isDark ? 3d : 2d,
        Blur    = isDark ? 10d : 8d,
        Color   = isDark ? Color.FromArgb(107, 0, 0, 0) : Color.FromArgb(24, 0, 0, 0),
    });

    private static void DrawExternalBadge(
        DrawingContext context,
        BadgeBuildResult build,
        double dpr,
        ResolvedPalette palette)
    {
        var p         = build.Placement;
        var leaderPen = new Pen(palette.SecondaryLine, BadgeBorderStroke);
        DrawLine(context, leaderPen,
            new Point(Snap(p.LeaderStart.X, BadgeBorderStroke, dpr), Snap(p.LeaderStart.Y, BadgeBorderStroke, dpr)),
            new Point(Snap(p.LeaderEnd.X, BadgeBorderStroke, dpr), Snap(p.LeaderEnd.Y, BadgeBorderStroke, dpr)));

        var snappedRect = StudioAnnotationGeometry.SnapStrokeRect(p.BadgeRect, BadgeBorderStroke, dpr);
        var borderPen   = new Pen(palette.BadgeBorder, BadgeBorderStroke);
        context.DrawRectangle(palette.BadgeFill, borderPen, new RoundedRect(snappedRect, BadgeCorner), CreateBadgeShadow(palette.IsDark));

        var dotReserve = build.StatusDotBrush is not null ? BadgeDotDiameter + BadgeDotGap : 0d;
        var totalW     = dotReserve + build.Text.WidthIncludingTrailingWhitespace;
        var startX     = snappedRect.X + (snappedRect.Width - totalW) * 0.5d;
        if (build.StatusDotBrush is { } dotBrush)
        {
            var r    = BadgeDotDiameter * 0.5d;
            var dotX = StudioAnnotationGeometry.SnapToPhysicalPixel(startX + r, dpr);
            var dotY = StudioAnnotationGeometry.SnapToPhysicalPixel(snappedRect.Y + snappedRect.Height * 0.5d, dpr);
            context.DrawEllipse(dotBrush, null, new Point(dotX, dotY), r, r);
        }

        var inkCenterY = build.InkTop + build.InkHeight * 0.5d;
        var textX      = startX + dotReserve;
        var textY      = snappedRect.Y + snappedRect.Height * 0.5d - inkCenterY;
        DrawSnappedText(context, build.Text, textX, textY, dpr);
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
        var text                = CreateRichText(segments, InlineTagFontSize, palette.BadgeValueText);
        var (inkTop, inkHeight) = MeasureSingleLineInkBounds(text);
        var contentW            = Math.Ceiling(text.WidthIncludingTrailingWhitespace);
        var visualH             = Math.Ceiling(Math.Max(inkHeight, InlineTagFontSize));
        var boxW                = contentW + padX * 2d;
        var boxH                = visualH + padY * 2d;
        var boxX                = alignRight ? anchorX - boxW : anchorX;
        var boxRect             = StudioAnnotationGeometry.SnapStrokeRect(new Rect(boxX, centerY - boxH * 0.5d, boxW, boxH), BadgeBorderStroke, dpr);
        context.DrawRectangle(palette.BadgeFill, new Pen(palette.BadgeBorder, BadgeBorderStroke),
            new RoundedRect(boxRect, BadgeCorner), CreateBadgeShadow(palette.IsDark));
        var inkCenterY = inkTop + inkHeight * 0.5d;
        DrawSnappedText(context, text,
            boxRect.X + (boxRect.Width - text.WidthIncludingTrailingWhitespace) * 0.5d,
            boxRect.Y + boxRect.Height * 0.5d - inkCenterY,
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
        if ((barEdgeY - insideStartY) * dir > 1d)
        {
            DrawLine(context, inPen, new Point(sx, insideStartY), new Point(sx, barEdgeY));
        }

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
        if ((barEdgeX - insideStartX) * dir > 1d)
        {
            DrawLine(context, inPen, new Point(insideStartX, sy), new Point(barEdgeX, sy));
        }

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
    /// 测量整行 TextLayout 的真实墨迹纵向包围盒，供圆角胶囊把单行文本作为一个整体垂直居中，
    /// 保持行内中西文、数字与分隔符共享唯一自然基线。
    /// </summary>
    private static (double InkTop, double InkHeight) MeasureSingleLineInkBounds(TextLayout text)
    {
        if (text.Extent > 0d && double.IsFinite(text.Extent))
        {
            var inkCenter = StudioAnnotationGeometry.ComputeOpticalInkCenterY(
                text.Height, text.Extent, text.OverhangAfter);
            return (inkCenter - text.Extent * 0.5d, text.Extent);
        }

        var fallbackH = double.IsFinite(text.Height) && text.Height > 0d ? text.Height : 0d;
        return (0d, fallbackH);
    }

    private TextLayout CreateText(string text, IBrush brush, double fontSize, FontWeight weight) =>
        new(text,
            new Typeface(ResolveUiFontFamily(), FontStyle.Normal, weight),
            fontSize,
            brush,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.NoWrap,
            TextTrimming.None,
            textDecorations: null,
            FlowDirection.LeftToRight,
            maxWidth: double.PositiveInfinity,
            maxHeight: double.PositiveInfinity,
            fontFeatures: TabularNumbersFeatures);

    /// <summary>
    /// 在单个 TextLayout 中按区间设置前景色、字重与 tnum 等宽数字，保证中英文及数字混排共享同一排版基线，
    /// 并在实时拖拽手柄时消除胶囊宽度呼吸抖动。
    /// </summary>
    private TextLayout CreateRichText(
        IReadOnlyList<(string Text, IBrush Brush, bool Bold)> segments,
        double fontSize,
        IBrush defaultBrush)
    {
        var fontFamily = ResolveUiFontFamily();
        var fullText   = string.Concat(segments.Select(static s => s.Text));
        var spans      = new List<ValueSpan<TextRunProperties>>(segments.Count);
        var offset     = 0;
        foreach (var (text, brush, bold) in segments)
        {
            if (text.Length == 0)
            {
                continue;
            }

            var typeface = new Typeface(fontFamily, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal);
            spans.Add(new ValueSpan<TextRunProperties>(
                offset,
                text.Length,
                new GenericTextRunProperties(
                    typeface,
                    fontSize,
                    foregroundBrush: brush,
                    fontFeatures: TabularNumbersFeatures)));
            offset += text.Length;
        }

        return new TextLayout(
            fullText,
            new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal),
            fontSize,
            defaultBrush,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.NoWrap,
            TextTrimming.None,
            textDecorations: null,
            FlowDirection.LeftToRight,
            maxWidth: double.PositiveInfinity,
            maxHeight: double.PositiveInfinity,
            textStyleOverrides: spans,
            fontFeatures: TabularNumbersFeatures);
    }

    private TextLayout CreateDualUnitLabel(double du, ResolvedPalette palette, double fontSize, FontWeight valueWeight)
    {
        var fontFamily = ResolveUiFontFamily();
        var fullText   = FormatDuNumberOnly(du) + " du";
        var numLen     = fullText.Length - 3;
        List<ValueSpan<TextRunProperties>>? spans = null;
        if (numLen > 0)
        {
            spans =
            [
                new ValueSpan<TextRunProperties>(
                    0,
                    numLen,
                    new GenericTextRunProperties(
                        new Typeface(fontFamily, FontStyle.Normal, valueWeight),
                        fontSize,
                        foregroundBrush: palette.BadgeValueText,
                        fontFeatures: TabularNumbersFeatures)),
            ];
        }

        return new TextLayout(
            fullText,
            new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal),
            fontSize,
            palette.BadgeUnitText,
            Avalonia.Media.TextAlignment.Left,
            TextWrapping.NoWrap,
            TextTrimming.None,
            textDecorations: null,
            FlowDirection.LeftToRight,
            maxWidth: double.PositiveInfinity,
            maxHeight: double.PositiveInfinity,
            textStyleOverrides: spans,
            fontFeatures: TabularNumbersFeatures);
    }

    private static void DrawSnappedText(DrawingContext context, TextLayout text, double x, double y, double dpr) =>
        text.Draw(context, new Point(
            StudioAnnotationGeometry.SnapToPhysicalPixel(x, dpr),
            StudioAnnotationGeometry.SnapToPhysicalPixel(y, dpr)));

    private static void DrawTextRunsCenteredX(DrawingContext context, TextLayout label, double centerX, double y, double dpr) =>
        DrawSnappedText(context, label, centerX - label.WidthIncludingTrailingWhitespace * 0.5d, y, dpr);

    private static void DrawTextRunsSide(DrawingContext context, TextLayout label, double anchorX, double centerY, bool alignRight, double dpr)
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
            IsDark: isDark,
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
        bool IsDark,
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
