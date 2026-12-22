using System.Globalization;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// 无状态画幅比例分析器：基于摄影与印制扩展比例库计算原图、裁后图与模板成片的精确比例、左右邻近标准画幅及多档位光谱窗口。
/// </summary>
public static class AspectRatioAnalyzer
{
    /// <summary>
    /// 命中标准画幅的对数相对误差容差（0.45%）；最小相邻档位间距（7:5 与 √2:1）约 1.01%，保证至多命中唯一标准档位。
    /// </summary>
    public const double StandardMatchLogTolerance = 0.0045d;

    private static readonly double Sqrt2 = Math.Sqrt(2d);

    /// <summary>
    /// 扩展摄影与印制标准比例库（按 W / H 严格递增，横竖对称围绕 1:1 分布）。
    /// </summary>
    public static IReadOnlyList<StandardAspectRatioEntry> Catalog
    {
        get;
    } =
    [
        new("24:65", 24d / 65d, "Aspect_Usage_XPanPortrait", "XPan vertical panorama"),
        new("1:2.39", 1d / 2.39d, "Aspect_Usage_ScopePortrait", "CinemaScope vertical"),
        new("1:2", 0.5d, "Aspect_Usage_2to1Portrait", "Univisium / 6×12 vertical"),
        new("9:16", 9d / 16d, "Aspect_Usage_9x16", "Mobile vertical / short video"),
        new("10:16", 10d / 16d, "Aspect_Usage_10x16", "Tall widescreen"),
        new("2:3", 2d / 3d, "Aspect_Usage_2x3", "35mm portrait / 4×6 print"),
        new("1:√2", 1d / Sqrt2, "Aspect_Usage_IsoAPortrait", "ISO A-series portrait (A4/A3)"),
        new("5:7", 5d / 7d, "Aspect_Usage_5x7", "5×7 portrait print"),
        new("3:4", 3d / 4d, "Aspect_Usage_3x4", "M4/3 · 645 · Xiaohongshu"),
        new("4:5", 4d / 5d, "Aspect_Usage_4x5", "4×5 large format · Instagram portrait"),
        new("1:1", 1d, "Aspect_Usage_1x1", "Square · 6×6 medium format"),
        new("5:4", 5d / 4d, "Aspect_Usage_5x4", "4×5 large format · 8×10 print"),
        new("4:3", 4d / 3d, "Aspect_Usage_4x3", "M4/3 · 645 · tablet"),
        new("7:5", 7d / 5d, "Aspect_Usage_7x5", "5×7 landscape print"),
        new("√2:1", Sqrt2, "Aspect_Usage_IsoALandscape", "ISO A-series landscape (A4/A3)"),
        new("3:2", 3d / 2d, "Aspect_Usage_3x2", "35mm full-frame / 4×6 print"),
        new("16:10", 16d / 10d, "Aspect_Usage_16x10", "Widescreen display / laptop"),
        new("16:9", 16d / 9d, "Aspect_Usage_16x9", "HD video / desktop wallpaper"),
        new("2:1", 2d, "Aspect_Usage_2to1Landscape", "Univisium / 6×12 panorama"),
        new("2.39:1", 2.39d, "Aspect_Usage_ScopeLandscape", "CinemaScope widescreen", OmitDecimalWhenTwoPlaces: true),
        new("65:24", 65d / 24d, "Aspect_Usage_XPanLandscape", "XPan panoramic frame"),
    ];

    /// <summary>
    /// 分析原图、实际送入模板的照片（可能已裁剪）与模板成片画布的比例、左右相近标准画幅与局部多档位光谱。
    /// </summary>
    public static AspectRatioComparison? Analyze(
        RasterImageSize originalPhotoSize,
        RasterImageSize effectivePhotoSize,
        RasterImageSize? framedCanvasSize = null,
        CanvasPaddingAppliedSource paddingSource = CanvasPaddingAppliedSource.None,
        double? appliedTemplateMinimumAspectRatio = null)
    {
        if (!IsValidSize(effectivePhotoSize))
        {
            return null;
        }

        var normalizedOriginal = IsValidSize(originalPhotoSize) ? originalPhotoSize : effectivePhotoSize;
        var originalMetrics    = BuildMetrics(normalizedOriginal);
        var effectiveMetrics   = normalizedOriginal == effectivePhotoSize ? originalMetrics : BuildMetrics(effectivePhotoSize);
        var canvasMetrics      = framedCanvasSize is { } canvas && IsValidSize(canvas) ? BuildMetrics(canvas) : null;
        var isCropped          = normalizedOriginal != effectivePhotoSize;

        var primary = canvasMetrics ?? effectiveMetrics;
        var (lowerIndex, upperIndex) = FindNeighborIndices(primary.Ratio, primary.MatchedStandard);
        var lowerEntry = lowerIndex >= 0 ? Catalog[lowerIndex] : null;
        var upperEntry = upperIndex >= 0 ? Catalog[upperIndex] : null;

        var lowerNeighbor = lowerEntry is null ? null : BuildNeighbor(primary.PixelSize, primary.Ratio, lowerEntry);
        var upperNeighbor = upperEntry is null ? null : BuildNeighbor(primary.PixelSize, primary.Ratio, upperEntry);

        var closerSide = ResolveCloserSide(lowerNeighbor, upperNeighbor);
        var decimals   = ResolveDecimalPlaces(lowerNeighbor?.Entry.Ratio, primary.Ratio, upperNeighbor?.Entry.Ratio);
        var spectrum   = BuildSpectrum(primary, canvasMetrics is not null ? effectiveMetrics : null, lowerIndex, upperIndex);

        return new AspectRatioComparison(
            originalMetrics,
            effectiveMetrics,
            canvasMetrics,
            isCropped,
            canvasMetrics is not null ? paddingSource : CanvasPaddingAppliedSource.None,
            canvasMetrics is not null ? appliedTemplateMinimumAspectRatio : null,
            lowerNeighbor,
            upperNeighbor,
            closerSide,
            decimals,
            spectrum);
    }

    /// <summary>
    /// 计算从当前像素尺寸调整到目标 W/H 比例所需的单边像素增量（保持高不变调宽，或保持宽不变调高）。
    /// </summary>
    public static (int WidthDeltaPixels, int HeightDeltaPixels) ComputePixelDeltasForRatio(
        RasterImageSize currentSize,
        double targetRatio)
    {
        if (!IsValidSize(currentSize) || !double.IsFinite(targetRatio) || targetRatio <= 0d)
        {
            return (0, 0);
        }

        var targetWidthPx  = (int)Math.Round(currentSize.Height * targetRatio, MidpointRounding.AwayFromZero);
        var targetHeightPx = (int)Math.Round(currentSize.Width / targetRatio, MidpointRounding.AwayFromZero);
        return (targetWidthPx - currentSize.Width, targetHeightPx - currentSize.Height);
    }

    /// <summary>
    /// 计算从当前像素尺寸调整到目标 W/H 比例所需的精确单边 du 增量（避免经像素取整后再除产生二次舍入误差）。
    /// </summary>
    public static (double WidthDeltaDu, double HeightDeltaDu) ComputeDuDeltasForRatio(
        RasterImageSize currentSize,
        double pixelsPerDu,
        double targetRatio)
    {
        if (!IsValidSize(currentSize)
            || !double.IsFinite(pixelsPerDu) || pixelsPerDu <= 0d
            || !double.IsFinite(targetRatio) || targetRatio <= 0d)
        {
            return (0d, 0d);
        }

        var deltaWidthDu  = (currentSize.Height * targetRatio - currentSize.Width) / pixelsPerDu;
        var deltaHeightDu = (currentSize.Width / targetRatio - currentSize.Height) / pixelsPerDu;
        return (deltaWidthDu, deltaHeightDu);
    }

    /// <summary>
    /// 将像素尺寸按 PixelsPerDu 换算为整数 du 尺寸（对齐 DuInputPolicy 整数 du 约定）。
    /// </summary>
    public static (int WidthDu, int HeightDu) ConvertSizeToWholeDu(RasterImageSize pixelSize, double pixelsPerDu)
    {
        if (!IsValidSize(pixelSize) || !double.IsFinite(pixelsPerDu) || pixelsPerDu <= 0d)
        {
            return (0, 0);
        }

        var w = (int)Math.Round(pixelSize.Width / pixelsPerDu, MidpointRounding.AwayFromZero);
        var h = (int)Math.Round(pixelSize.Height / pixelsPerDu, MidpointRounding.AwayFromZero);
        return (Math.Max(1, w), Math.Max(1, h));
    }

    /// <summary>
    /// 格式化 du 增量幅值：≥ 10 du 按整数显示便于直接输入；(0, 10) du 保留 1 位小数避免小偏差被抹零。
    /// </summary>
    public static string FormatDuMagnitude(double absDu)
    {
        if (!double.IsFinite(absDu) || absDu < 0.05d)
        {
            return "0";
        }

        return absDu >= 9.95d
            ? Math.Round(absDu, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
            : absDu.ToString("0.0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 将归一化轨道位置 [0, 1] 反向映射回真实对数比例 W / H（供滑动条悬停查表使用）。
    /// </summary>
    public static double InverseRulerPosition(double normalizedPosition, double minRatio, double maxRatio)
    {
        if (!double.IsFinite(minRatio) || !double.IsFinite(maxRatio) || minRatio <= 0d || maxRatio <= minRatio)
        {
            return Math.Max(0.1d, minRatio);
        }

        var clamped = Math.Clamp(normalizedPosition, 0d, 1d);
        var logMin  = Math.Log(minRatio);
        var logMax  = Math.Log(maxRatio);
        return Math.Exp(logMin + (logMax - logMin) * clamped);
    }

    /// <summary>
    /// 格式化单侧标准画幅的完整展示文本（如 "3:2 (1.50)" 或 "2.39:1"）。
    /// </summary>
    public static string FormatStandardWithDecimal(StandardAspectRatioEntry entry, int decimalPlaces)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.OmitDecimalWhenTwoPlaces && decimalPlaces <= 2)
        {
            return entry.Label;
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"{entry.Label} ({FormatDecimal(entry.Ratio, decimalPlaces)})");
    }

    /// <summary>
    /// 格式化指定精度的小数比例（恒定使用 InvariantCulture，确保跨区域小数点一致）。
    /// </summary>
    public static string FormatDecimal(double ratio, int decimalPlaces = 2)
    {
        var format = decimalPlaces >= 3 ? "F3" : "F2";
        return ratio.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 格式化相对偏差百分比（正值表示当前画幅比该标准更宽，负值表示更窄）。
    /// </summary>
    public static string FormatDeviationPercent(double relativeDeviationPercent)
    {
        var rounded = Math.Round(relativeDeviationPercent, 1, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 0.05d)
        {
            return "0.0%";
        }

        return rounded > 0d
            ? string.Create(CultureInfo.InvariantCulture, $"+{rounded:F1}%")
            : string.Create(CultureInfo.InvariantCulture, $"{rounded:F1}%");
    }

    /// <summary>
    /// 计算用于一维标尺的归一化位置（对数比例线性映射，确保横竖对称）。
    /// </summary>
    public static double ComputeRulerPosition(double ratio, double lowerRatio, double upperRatio)
    {
        if (!double.IsFinite(ratio) || !double.IsFinite(lowerRatio) || !double.IsFinite(upperRatio)
            || ratio <= 0d || lowerRatio <= 0d || upperRatio <= lowerRatio)
        {
            return 0.5d;
        }

        var logMin = Math.Log(lowerRatio);
        var logMax = Math.Log(upperRatio);
        var span   = logMax - logMin;
        if (span <= 1e-12)
        {
            return 0.5d;
        }

        return Math.Clamp((Math.Log(ratio) - logMin) / span, 0d, 1d);
    }

    private static bool IsValidSize(RasterImageSize size) => size.Width > 0 && size.Height > 0;

    private static AspectRatioMetrics BuildMetrics(RasterImageSize size)
    {
        var ratio = (double)size.Width / size.Height;
        var mp    = (double)size.Width * size.Height / 1_000_000d;
        var match = FindExactStandardMatch(ratio);
        return new AspectRatioMetrics(size, ratio, mp, match);
    }

    private static StandardAspectRatioEntry? FindExactStandardMatch(double ratio)
    {
        StandardAspectRatioEntry? best = null;
        var bestDistance               = double.PositiveInfinity;

        for (var i = 0; i < Catalog.Count; i++)
        {
            var entry    = Catalog[i];
            var distance = Math.Abs(Math.Log(ratio / entry.Ratio));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best         = entry;
            }
        }

        return bestDistance <= StandardMatchLogTolerance ? best : null;
    }

    private static (int LowerIndex, int UpperIndex) FindNeighborIndices(
        double ratio,
        StandardAspectRatioEntry? matchedStandard)
    {
        if (matchedStandard is not null)
        {
            var matchedIndex = FindCatalogIndex(matchedStandard);
            if (matchedIndex >= 0)
            {
                var lower = matchedIndex > 0 ? matchedIndex - 1 : -1;
                var upper = matchedIndex + 1 < Catalog.Count ? matchedIndex + 1 : -1;
                return (lower, upper);
            }
        }

        var upperIndex = Catalog.Count;
        for (var i = 0; i < Catalog.Count; i++)
        {
            if (Catalog[i].Ratio > ratio)
            {
                upperIndex = i;
                break;
            }
        }

        var lowerFallback = upperIndex > 0 ? upperIndex - 1 : -1;
        var upperFallback = upperIndex < Catalog.Count ? upperIndex : -1;
        return (lowerFallback, upperFallback);
    }

    private static int FindCatalogIndex(StandardAspectRatioEntry entry)
    {
        for (var i = 0; i < Catalog.Count; i++)
        {
            if (ReferenceEquals(Catalog[i], entry))
            {
                return i;
            }
        }

        return -1;
    }

    private static AspectRatioSpectrum BuildSpectrum(
        AspectRatioMetrics primary,
        AspectRatioMetrics? referencePhoto,
        int lowerIndex,
        int upperIndex)
    {
        var count = Catalog.Count;
        int startIndex;
        int endIndex;

        if (primary.MatchedStandard is { } matched)
        {
            var m = FindCatalogIndex(matched);
            startIndex = Math.Clamp(m - 2, 0, Math.Max(0, count - 5));
            endIndex   = Math.Min(count - 1, startIndex + 4);
        }
        else if (lowerIndex >= 0 && upperIndex >= 0)
        {
            startIndex = Math.Max(0, lowerIndex - 1);
            endIndex   = Math.Min(count - 1, upperIndex + 1);
            // 保证至少 4 个标准停靠点；若区间较窄（如 1:√2 与 5:7 周边）则向外扩展至 5 档以增强参照视野。
            while (endIndex - startIndex + 1 < 4 && (startIndex > 0 || endIndex < count - 1))
            {
                if (startIndex > 0)
                {
                    startIndex--;
                }
                else if (endIndex < count - 1)
                {
                    endIndex++;
                }
            }

            if (endIndex - startIndex + 1 < 5
                && Math.Log(Catalog[endIndex].Ratio / Catalog[startIndex].Ratio) < 0.14d)
            {
                if (endIndex < count - 1)
                {
                    endIndex++;
                }
                else if (startIndex > 0)
                {
                    startIndex--;
                }
            }
        }
        else if (lowerIndex >= 0)
        {
            // 超宽全景（高于目录上限）
            endIndex   = count - 1;
            startIndex = Math.Max(0, endIndex - 3);
        }
        else
        {
            // 超窄竖图（低于目录下限）
            startIndex = 0;
            endIndex   = Math.Min(count - 1, 3);
        }

        var minRatio = Catalog[startIndex].Ratio;
        var maxRatio = Catalog[endIndex].Ratio;

        if (primary.Ratio < minRatio)
        {
            minRatio = primary.Ratio / 1.04d;
        }
        else if (primary.Ratio > maxRatio)
        {
            maxRatio = primary.Ratio * 1.04d;
        }

        var stops = new List<AspectRatioSpectrumStop>(endIndex - startIndex + 1);
        for (var i = startIndex; i <= endIndex; i++)
        {
            var entry = Catalog[i];
            var pos   = ComputeRulerPosition(entry.Ratio, minRatio, maxRatio);
            stops.Add(new AspectRatioSpectrumStop(
                entry,
                pos,
                IsAdjacentBound: i == lowerIndex || i == upperIndex,
                IsExactMatch: ReferenceEquals(entry, primary.MatchedStandard)));
        }

        var primaryPos = ComputeRulerPosition(primary.Ratio, minRatio, maxRatio);

        double? photoPos   = null;
        var     outOfRange = 0;
        if (referencePhoto is not null)
        {
            var pr = referencePhoto.Ratio;
            if (pr < minRatio * 0.998d)
            {
                outOfRange = -1;
            }
            else if (pr > maxRatio * 1.002d)
            {
                outOfRange = 1;
            }
            else
            {
                photoPos = ComputeRulerPosition(pr, minRatio, maxRatio);
            }
        }

        return new AspectRatioSpectrum(
            minRatio,
            maxRatio,
            primaryPos,
            photoPos,
            outOfRange,
            stops);
    }

    private static AspectRatioNeighbor BuildNeighbor(
        RasterImageSize currentSize,
        double currentRatio,
        StandardAspectRatioEntry entry)
    {
        var logDistance            = Math.Abs(Math.Log(currentRatio / entry.Ratio));
        var deviationPct           = (currentRatio / entry.Ratio - 1d) * 100d;
        var (widthDelta, heightDelta) = ComputePixelDeltasForRatio(currentSize, entry.Ratio);
        return new AspectRatioNeighbor(entry, deviationPct, logDistance, widthDelta, heightDelta);
    }

    private static AspectRatioNeighborSide ResolveCloserSide(
        AspectRatioNeighbor? lower,
        AspectRatioNeighbor? upper)
    {
        if (lower is null && upper is null)
        {
            return AspectRatioNeighborSide.None;
        }

        if (lower is null)
        {
            return AspectRatioNeighborSide.Upper;
        }

        if (upper is null)
        {
            return AspectRatioNeighborSide.Lower;
        }

        return lower.LogDistance <= upper.LogDistance
            ? AspectRatioNeighborSide.Lower
            : AspectRatioNeighborSide.Upper;
    }

    private static int ResolveDecimalPlaces(double? lowerRatio, double primaryRatio, double? upperRatio)
    {
        var primary2 = FormatDecimal(primaryRatio, 2);
        var lower2   = lowerRatio is { } low ? FormatDecimal(low, 2) : null;
        var upper2   = upperRatio is { } high ? FormatDecimal(high, 2) : null;

        if ((lower2 is not null && lower2 == primary2)
            || (upper2 is not null && upper2 == primary2)
            || (lower2 is not null && upper2 is not null && lower2 == upper2))
        {
            return 3;
        }

        return 2;
    }
}
