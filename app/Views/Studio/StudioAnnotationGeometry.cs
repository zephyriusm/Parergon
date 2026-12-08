using Avalonia;

namespace Parergon.App.Views.Studio;

/// <summary>外部尺寸圆角标签的定位结果（含自动翻转与视口安全边距钳位）。</summary>
public readonly record struct ExternalBadgePlacement(
    Rect BadgeRect,
    Point LeaderStart,
    Point LeaderEnd,
    bool IsFlipped);

/// <summary>竖向信息栏右侧（或左侧）主轴高度轨道的动态偏移量（方案 A：按内层标签实测宽度外推）。</summary>
public readonly record struct VerticalRulerTrackOffsets(
    double InnerOffset,
    double OuterOffset,
    double ChainOffset,
    double TotalRequiredWidth);

/// <summary>交叉轴双轨（外层总尺寸 + 内层目标尺寸）的放置侧分配结果。</summary>
public readonly record struct CrossAxisDualSides(
    bool OuterOnHighSide,
    bool InnerOnHighSide)
{
    public bool IsSplit => OuterOnHighSide != InnerOnHighSide;
}

/// <summary>Level 3 链式分段标注的单个原始分段区间（主轴方向）。</summary>
public readonly record struct ChainSegmentInput(
    double Start,
    double End,
    string Label);

/// <summary>Level 3 链式分段标注的避让排版结果。</summary>
public readonly record struct ChainSegmentLayout(
    double Start,
    double End,
    string Label,
    double AnchorCenter,
    double LabelCenter,
    double LabelTrackCoord,
    bool IsStaggered);

/// <summary>
/// 画布尺寸标注纯函数几何与 DPR 物理像素对齐工具集，不依赖具体渲染上下文以便单元测试直接覆盖。
/// </summary>
public static class StudioAnnotationGeometry
{
    public const double MinCornerHandleTargetSize  = 16d;
    public const double DefaultBadgeOffset         = 10d;
    public const double DefaultViewportSafeMargin  = 8d;
    public const double ExtensionGap               = 4d;
    public const double DefaultSelectionPadding    = 1.0d;
    public const double BorderedSelectionPadding   = 4.0d;
    public const double SelectionFlashDurationMs   = 1400d;

    /// <summary>有可见容器线框时外推选框与悬停框留白，防止与真实边框粘连及控制点压角。</summary>
    public static double ResolveSelectionPadding(bool hasVisibleBorder) =>
        hasVisibleBorder ? BorderedSelectionPadding : DefaultSelectionPadding;

    /// <summary>计算信息栏无标注模式下切换选区时的柔和双脉冲闪烁透明度（0..1）。</summary>
    public static double ComputeSelectionFlashOpacity(
        double elapsedMs,
        double durationMs = SelectionFlashDurationMs)
    {
        if (!double.IsFinite(elapsedMs) || elapsedMs < 0d || durationMs <= 0d || elapsedMs >= durationMs)
        {
            return 0d;
        }

        var t = elapsedMs / durationMs;
        if (t < 0.15d)
        {
            return 0.5d * (1d - Math.Cos(Math.PI * (t / 0.15d)));
        }

        if (t < 0.45d)
        {
            return 1d - 0.78d * (0.5d * (1d - Math.Cos(Math.PI * ((t - 0.15d) / 0.30d))));
        }

        if (t < 0.65d)
        {
            return 0.22d + 0.68d * (0.5d * (1d - Math.Cos(Math.PI * ((t - 0.45d) / 0.20d))));
        }

        return 0.90d * (0.5d * (1d + Math.Cos(Math.PI * ((t - 0.65d) / 0.35d))));
    }

    /// <summary>计算在指定 DPR 下的物理像素线宽，最小为 1 物理像素。</summary>
    public static int ComputePhysicalStrokeWidth(double logicalWidth, double dpr)
    {
        var scale = NormalizeDpr(dpr);
        return Math.Max(1, (int)Math.Round(Math.Max(0.5d, logicalWidth) * scale, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// 按设备像素比进行防发虚对齐：
    /// 物理线宽为奇数时对齐像素中心 (floor(coord * dpr) + 0.5) / dpr；
    /// 物理线宽为偶数时对齐像素边界 round(coord * dpr) / dpr。
    /// </summary>
    public static double SnapStrokeCoordinate(double logicalCoord, double logicalStrokeWidth, double dpr)
    {
        var scale    = NormalizeDpr(dpr);
        var physical = ComputePhysicalStrokeWidth(logicalStrokeWidth, scale);
        return physical % 2 == 1
            ? (Math.Floor(logicalCoord * scale) + 0.5d) / scale
            : Math.Round(logicalCoord * scale, MidpointRounding.AwayFromZero) / scale;
    }

    /// <summary>将矩形四条边分别按指定线宽与 DPR 做物理像素对齐。</summary>
    public static Rect SnapStrokeRect(Rect rect, double logicalStrokeWidth, double dpr)
    {
        var left   = SnapStrokeCoordinate(rect.Left, logicalStrokeWidth, dpr);
        var top    = SnapStrokeCoordinate(rect.Top, logicalStrokeWidth, dpr);
        var right  = SnapStrokeCoordinate(rect.Right, logicalStrokeWidth, dpr);
        var bottom = SnapStrokeCoordinate(rect.Bottom, logicalStrokeWidth, dpr);
        return new Rect(left, top, Math.Max(0d, right - left), Math.Max(0d, bottom - top));
    }

    /// <summary>
    /// 按纯外描边 + 视觉呼吸留白规则对矩形进行单调向外物理像素对齐：
    /// 先向外扩展 <paramref name="visualPadding"/> + 半线宽，再对左/上边向下取整、对右/下边向上取整，
    /// 确保描边内沿与像素对齐误差均不会侵入元素内容区域。
    /// </summary>
    public static Rect SnapOuterStrokeRect(
        Rect rect,
        double logicalStrokeWidth,
        double dpr,
        double visualPadding = 0d)
    {
        var scale      = NormalizeDpr(dpr);
        var stroke     = Math.Max(0.5d, logicalStrokeWidth);
        var halfStroke = stroke * 0.5d;
        var pad        = Math.Max(0d, visualPadding);
        var offset     = pad + halfStroke;

        var left   = SnapOutwardCoordinate(rect.Left - offset, stroke, scale, outwardHigh: false);
        var top    = SnapOutwardCoordinate(rect.Top - offset, stroke, scale, outwardHigh: false);
        var right  = SnapOutwardCoordinate(rect.Right + offset, stroke, scale, outwardHigh: true);
        var bottom = SnapOutwardCoordinate(rect.Bottom + offset, stroke, scale, outwardHigh: true);
        return new Rect(left, top, Math.Max(0d, right - left), Math.Max(0d, bottom - top));
    }

    private static double SnapOutwardCoordinate(
        double logicalCoord,
        double logicalStrokeWidth,
        double dpr,
        bool outwardHigh)
    {
        var scale    = NormalizeDpr(dpr);
        var physical = ComputePhysicalStrokeWidth(logicalStrokeWidth, scale);
        var scaled   = logicalCoord * scale;
        if (physical % 2 == 1)
        {
            return outwardHigh
                ? (Math.Ceiling(scaled - 0.5d - 1e-9d) + 0.5d) / scale
                : (Math.Floor(scaled - 0.5d + 1e-9d) + 0.5d) / scale;
        }

        return outwardHigh
            ? Math.Ceiling(scaled - 1e-9d) / scale
            : Math.Floor(scaled + 1e-9d) / scale;
    }

    /// <summary>将逻辑坐标按指定 DPR 四舍五入对齐至整数物理像素边界，用于消除自绘文本的亚像素插值模糊。</summary>
    public static double SnapToPhysicalPixel(double logicalCoord, double dpr)
    {
        var scale = NormalizeDpr(dpr);
        return Math.Round(logicalCoord * scale, MidpointRounding.AwayFromZero) / scale;
    }

    /// <summary>
    /// 基于字体真实字形墨迹高度与下伸量推算视觉垂直中心，用于在圆角标签内消除中西文字体基线与顶部前导留白差异；
    /// 当度量缺失或无效时回退至逻辑行高中心。
    /// </summary>
    public static double ComputeOpticalInkCenterY(double height, double extent, double overhangAfter)
    {
        if (double.IsFinite(height) && double.IsFinite(extent) && double.IsFinite(overhangAfter) && extent > 0d)
        {
            var inkCenter = height + overhangAfter - extent * 0.5d;
            if (double.IsFinite(inkCenter) && inkCenter > 0d)
            {
                return inkCenter;
            }
        }

        return double.IsFinite(height) && height > 0d ? height * 0.5d : 0d;
    }

    /// <summary>极小元素退让规则：目标屏幕空间宽高任一小于 16px 时隐藏四角控制点。</summary>
    public static bool ShouldDrawCornerHandles(Rect targetView) =>
        targetView.Width >= MinCornerHandleTargetSize && targetView.Height >= MinCornerHandleTargetSize;

    /// <summary>
    /// 计算标注排斥区：取信息栏边界与当前视口照片绘制区域的并集，
    /// 确保叠加信息栏场景下所有外部标尺和圆角标签均避让到暗房留白区而不遮挡照片本体。
    /// </summary>
    public static Rect ComputeExclusionRect(Rect barView, Rect imageRect) =>
        barView.Width > 0d && barView.Height > 0d
            ? barView.Union(imageRect)
            : imageRect;

    /// <summary>判断高侧（底/右）还是低侧（顶/左）适合放置外部轨道。</summary>
    public static bool ChooseOuterSide(double lowMargin, double highMargin, double requiredSpace, bool preferHigh) =>
        preferHigh
            ? highMargin >= requiredSpace || highMargin >= lowMargin
            : !(lowMargin >= requiredSpace || lowMargin >= highMargin);

    /// <summary>
    /// 计算竖向信息栏主轴高度各轨道的动态水平偏移（方案 A）：
    /// 根据内层与外层横排标签的实测宽度动态外推外层总高轨与 Detailed 链式轨，彻底避免穿线及文字遮挡。
    /// </summary>
    public static VerticalRulerTrackOffsets ComputeVerticalRulerTrackOffsets(
        double innerTrackGap,
        double minOuterTrackGap,
        double minChainTrackGap,
        double innerLabelWidth,
        double outerLabelWidth,
        double labelPadding = 6d,
        double trackClearance = 14d)
    {
        var safeInner = Math.Max(12d, innerTrackGap);
        var innerW    = Math.Max(0d, innerLabelWidth);
        var outerW    = Math.Max(0d, outerLabelWidth);
        var outerOff = innerW > 0d
            ? Math.Max(minOuterTrackGap, safeInner + labelPadding + innerW + trackClearance)
            : Math.Max(minOuterTrackGap, safeInner + 22d);
        var chainOff = outerW > 0d
            ? Math.Max(minChainTrackGap, outerOff + labelPadding + outerW + trackClearance)
            : Math.Max(minChainTrackGap, outerOff + 22d);
        var totalWidth = outerOff + labelPadding + outerW + 8d;
        return new VerticalRulerTrackOffsets(safeInner, outerOff, chainOff, totalWidth);
    }

    /// <summary>
    /// 为交叉轴双轨（外层总对照轨 + 内层目标主轨）分配放置侧：
    /// 优先将双轨叠放在同一宽裕侧；若单侧空间不足以容纳双轨且对侧可容纳单轨，则自动分置两侧（外层去对侧、内层留主侧）。
    /// </summary>
    public static CrossAxisDualSides ResolveCrossAxisDualSides(
        double lowMargin,
        double highMargin,
        double sameSideRequired,
        double singleTrackRequired,
        bool preferHigh = true)
    {
        var primaryHigh  = ChooseOuterSide(lowMargin, highMargin, sameSideRequired, preferHigh);
        var primaryRoom  = primaryHigh ? highMargin : lowMargin;
        var oppositeRoom = primaryHigh ? lowMargin : highMargin;
        if (primaryRoom >= sameSideRequired)
        {
            return new CrossAxisDualSides(primaryHigh, primaryHigh);
        }

        if (oppositeRoom >= singleTrackRequired * 0.75d)
        {
            return new CrossAxisDualSides(OuterOnHighSide: !primaryHigh, InnerOnHighSide: primaryHigh);
        }

        return new CrossAxisDualSides(primaryHigh, primaryHigh);
    }

    /// <summary>
    /// 计算外部圆角矩形标签的安全位置：
    /// 可通过 <paramref name="preferLowSide"/> 指定优先放置于低侧（上方/左侧，与高侧标尺对侧分置），
    /// 当首选侧剩余视口空间不足时自动翻转至对侧，并对垂直于扩展方向的坐标执行视口安全边距钳位。
    /// </summary>
    public static ExternalBadgePlacement ComputeExternalBadgePlacement(
        Rect targetView,
        Rect exclusionRect,
        Size badgeSize,
        Size viewportSize,
        bool isHorizontalBar,
        double offset = DefaultBadgeOffset,
        double safeMargin = DefaultViewportSafeMargin,
        bool preferLowSide = false)
    {
        var clampedW = Math.Min(badgeSize.Width, Math.Max(1d, viewportSize.Width - safeMargin * 2d));
        var clampedH = Math.Min(badgeSize.Height, Math.Max(1d, viewportSize.Height - safeMargin * 2d));

        if (isHorizontalBar)
        {
            var roomBelow = viewportSize.Height - safeMargin - exclusionRect.Bottom;
            var roomAbove = exclusionRect.Top - safeMargin;
            var need      = badgeSize.Height + offset;
            var placeTop  = preferLowSide
                ? roomAbove >= need || roomAbove >= roomBelow
                : roomBelow < need && roomAbove > roomBelow;

            var maxY = Math.Max(safeMargin, viewportSize.Height - clampedH - safeMargin);
            var rawY = placeTop
                ? exclusionRect.Top - offset - badgeSize.Height
                : exclusionRect.Bottom + offset;
            var y = Math.Clamp(rawY, safeMargin, maxY);

            var maxX = Math.Max(safeMargin, viewportSize.Width - clampedW - safeMargin);
            var x    = Math.Clamp(targetView.Center.X - badgeSize.Width / 2d, safeMargin, maxX);

            var badgeRect   = new Rect(x, y, badgeSize.Width, badgeSize.Height);
            var anchorX     = Math.Clamp(targetView.Center.X, badgeRect.Left + 6d, badgeRect.Right - 6d);
            var leaderStart = new Point(anchorX, placeTop ? exclusionRect.Top - ExtensionGap : exclusionRect.Bottom + ExtensionGap);
            var leaderEnd   = new Point(anchorX, placeTop ? badgeRect.Bottom : badgeRect.Top);
            return new ExternalBadgePlacement(badgeRect, leaderStart, leaderEnd, placeTop);
        }
        else
        {
            var roomRight = viewportSize.Width - safeMargin - exclusionRect.Right;
            var roomLeft  = exclusionRect.Left - safeMargin;
            var need      = badgeSize.Width + offset;
            var placeLeft = preferLowSide
                ? roomLeft >= need || roomLeft >= roomRight
                : roomRight < need && roomLeft > roomRight;

            var maxX = Math.Max(safeMargin, viewportSize.Width - clampedW - safeMargin);
            var rawX = placeLeft
                ? exclusionRect.Left - offset - badgeSize.Width
                : exclusionRect.Right + offset;
            var x = Math.Clamp(rawX, safeMargin, maxX);

            var maxY = Math.Max(safeMargin, viewportSize.Height - clampedH - safeMargin);
            var y    = Math.Clamp(targetView.Center.Y - badgeSize.Height / 2d, safeMargin, maxY);

            var badgeRect   = new Rect(x, y, badgeSize.Width, badgeSize.Height);
            var anchorY     = Math.Clamp(targetView.Center.Y, badgeRect.Top + 6d, badgeRect.Bottom - 6d);
            var leaderStart = new Point(placeLeft ? exclusionRect.Left - ExtensionGap : exclusionRect.Right + ExtensionGap, anchorY);
            var leaderEnd   = new Point(placeLeft ? badgeRect.Right : badgeRect.Left, anchorY);
            return new ExternalBadgePlacement(badgeRect, leaderStart, leaderEnd, placeLeft);
        }
    }

    /// <summary>
    /// 为 Level 3 链式分段尺寸计算互不重叠的标签排布，窄段自动采用 45° 折线错层避让。
    /// </summary>
    public static IReadOnlyList<ChainSegmentLayout> LayoutChainSegments(
        IReadOnlyList<ChainSegmentInput> segments,
        double baseTrackCoord,
        double outwardSign,
        double labelExtent,
        double staggerStep = 18d,
        double minGap = 6d)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        var results           = new List<ChainSegmentLayout>(segments.Count);
        var lastBaseRight     = double.NegativeInfinity;
        var lastStaggerRight  = double.NegativeInfinity;
        var sign              = outwardSign >= 0d ? 1d : -1d;

        foreach (var seg in segments)
        {
            var span         = Math.Max(0d, seg.End - seg.Start);
            var anchorCenter = (seg.Start + seg.End) * 0.5d;
            var halfExtent   = Math.Max(8d, labelExtent * 0.5d);
            var fitsInSpan   = span >= labelExtent + 4d;
            var canFitBase   = fitsInSpan && anchorCenter - halfExtent >= lastBaseRight + minGap;

            if (canFitBase)
            {
                lastBaseRight = anchorCenter + halfExtent;
                results.Add(new ChainSegmentLayout(
                    seg.Start, seg.End, seg.Label,
                    anchorCenter, anchorCenter, baseTrackCoord, IsStaggered: false));
                continue;
            }

            // 窄段或紧邻冲突段：向更外侧错开一层并用 45° 斜引线微偏移，保证横向不重叠。
            var minAllowedCenter = lastStaggerRight + minGap + halfExtent;
            var labelCenter      = Math.Max(anchorCenter + staggerStep * 0.65d, minAllowedCenter);
            lastStaggerRight     = labelCenter + halfExtent;
            results.Add(new ChainSegmentLayout(
                seg.Start, seg.End, seg.Label,
                anchorCenter, labelCenter, baseTrackCoord + sign * staggerStep, IsStaggered: true));
        }

        return results;
    }

    private static double NormalizeDpr(double dpr) =>
        double.IsFinite(dpr) && dpr > 0d ? dpr : 1d;
}
