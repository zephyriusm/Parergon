using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Shell;

/// <summary>
/// 单个邻近标准画幅在详情浮层卡片中的本地化展示模型。
/// </summary>
public sealed record AspectRatioNeighborPresentation(
    string StandardLabel,
    string UsageDescription,
    string DeviationText,
    string AdjustmentDeltaText,
    string DeltaToolTip,
    bool IsCloser,
    string CloserBadgeText);

/// <summary>
/// 底部状态栏与画幅详情浮层共用的展示视图模型（支持弹层内 du / mix / px 三档实时切换，Gallery 与 Studio 统一复用）。
/// </summary>
public sealed class AspectRatioStatusPresentation : ObservableObject
{
    private readonly ILocalizationService            _localization;
    private readonly LayoutMeasurementUnit           _workingUnit;
    private readonly Action<AspectRatioDisplayMode>? _onDisplayModeChanged;
    private readonly string                          _originalPixelSizeText;
    private readonly string                          _originalDuSizeText;
    private readonly string                          _originalMpText;
    private readonly string                          _effectivePixelSizeText;
    private readonly string                          _effectiveDuSizeText;
    private readonly string                          _effectiveMpText;
    private readonly string                          _canvasPixelSizeText;
    private readonly string                          _canvasDuSizeText;
    private readonly string                          _canvasMpText;
    private readonly AspectRatioNeighborPresentation? _lowerPixelDetail;
    private readonly AspectRatioNeighborPresentation? _lowerDuDetail;
    private readonly AspectRatioNeighborPresentation? _upperPixelDetail;
    private readonly AspectRatioNeighborPresentation? _upperDuDetail;

    private AspectRatioDisplayMode _displayMode;

    private AspectRatioStatusPresentation(
        ILocalizationService localization,
        AspectRatioComparison comparison,
        AspectRatioDisplayMode initialMode,
        LayoutMeasurementUnit workingUnit,
        Action<AspectRatioDisplayMode>? onDisplayModeChanged,
        string lowerFullText,
        string lowerCompactText,
        string photoText,
        string canvasText,
        string upperFullText,
        string upperCompactText,
        string toolTipText,
        string accessibleName,
        string headerTitle,
        string primaryRatioFormulaText,
        string orientationBadgeText,
        string matchedStandardBadgeText,
        string originalPixelSizeText,
        string originalDuSizeText,
        string originalRatioText,
        string originalMpText,
        string effectiveRowLabel,
        string effectivePixelSizeText,
        string effectiveDuSizeText,
        string effectiveRatioText,
        string effectiveMpText,
        string canvasPixelSizeText,
        string canvasDuSizeText,
        string canvasRatioText,
        string canvasMpText,
        string scaleConversionNote,
        string paddingInfoText,
        string rulerPrimaryLabel,
        string rulerPhotoLabel,
        string rulerDirectionHint,
        AspectRatioNeighborPresentation? lowerPixelDetail,
        AspectRatioNeighborPresentation? lowerDuDetail,
        AspectRatioNeighborPresentation? upperPixelDetail,
        AspectRatioNeighborPresentation? upperDuDetail)
    {
        _localization            = localization;
        _workingUnit             = workingUnit;
        _onDisplayModeChanged    = onDisplayModeChanged;
        _displayMode             = initialMode;
        _originalPixelSizeText   = originalPixelSizeText;
        _originalDuSizeText      = originalDuSizeText;
        _originalMpText          = originalMpText;
        _effectivePixelSizeText  = effectivePixelSizeText;
        _effectiveDuSizeText     = effectiveDuSizeText;
        _effectiveMpText         = effectiveMpText;
        _canvasPixelSizeText     = canvasPixelSizeText;
        _canvasDuSizeText        = canvasDuSizeText;
        _canvasMpText            = canvasMpText;
        _lowerPixelDetail        = lowerPixelDetail;
        _lowerDuDetail           = lowerDuDetail;
        _upperPixelDetail        = upperPixelDetail;
        _upperDuDetail           = upperDuDetail;

        Comparison               = comparison;
        LowerFullText            = lowerFullText;
        LowerCompactText         = lowerCompactText;
        PhotoText                = photoText;
        CanvasText               = canvasText;
        UpperFullText            = upperFullText;
        UpperCompactText         = upperCompactText;
        ToolTipText              = toolTipText;
        AccessibleName           = accessibleName;
        HeaderTitle              = headerTitle;
        PrimaryRatioFormulaText  = primaryRatioFormulaText;
        OrientationBadgeText     = orientationBadgeText;
        MatchedStandardBadgeText = matchedStandardBadgeText;
        OriginalRatioText        = originalRatioText;
        EffectiveRowLabel        = effectiveRowLabel;
        EffectiveRatioText       = effectiveRatioText;
        CanvasRatioText          = canvasRatioText;
        ScaleConversionNote      = scaleConversionNote;
        PaddingInfoText          = paddingInfoText;
        RulerPrimaryLabel        = rulerPrimaryLabel;
        RulerPhotoLabel          = rulerPhotoLabel;
        RulerDirectionHint       = rulerDirectionHint;

        SelectDuModeCommand     = new RelayCommand(() => DisplayMode = AspectRatioDisplayMode.Du);
        SelectMixModeCommand    = new RelayCommand(() => DisplayMode = AspectRatioDisplayMode.Mix);
        SelectPixelsModeCommand = new RelayCommand(() => DisplayMode = AspectRatioDisplayMode.Pixels);
    }

    public AspectRatioComparison Comparison
    {
        get;
    }

    public AspectRatioSpectrum   Spectrum         => Comparison.Spectrum;
    public RasterImageSize       PrimaryPixelSize => Comparison.PrimaryMetrics.PixelSize;
    public int                   DecimalPlaces    => Comparison.DecimalPlaces;
    public LayoutMeasurementUnit WorkingUnit      => _workingUnit;

    public AspectRatioDisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (_displayMode == value)
            {
                return;
            }

            _displayMode = value;
            OnPropertyChanged(nameof(DisplayMode));
            OnPropertyChanged(nameof(IsDuMode));
            OnPropertyChanged(nameof(IsMixMode));
            OnPropertyChanged(nameof(IsPixelsMode));
            OnPropertyChanged(nameof(OriginalSizeText));
            OnPropertyChanged(nameof(OriginalMpDisplayText));
            OnPropertyChanged(nameof(EffectiveSizeText));
            OnPropertyChanged(nameof(EffectiveMpDisplayText));
            OnPropertyChanged(nameof(CanvasSizeText));
            OnPropertyChanged(nameof(CanvasMpDisplayText));
            OnPropertyChanged(nameof(LowerDetail));
            OnPropertyChanged(nameof(UpperDetail));
            _onDisplayModeChanged?.Invoke(value);
        }
    }

    public bool IsDuMode     => _displayMode == AspectRatioDisplayMode.Du;
    public bool IsMixMode    => _displayMode == AspectRatioDisplayMode.Mix;
    public bool IsPixelsMode => _displayMode == AspectRatioDisplayMode.Pixels;

    /// <summary>原始未裁照片（图片原本数据）的解析单位：mix 模式下固定为像素。</summary>
    public LayoutMeasurementUnit OriginalRowUnit => _displayMode switch
    {
        AspectRatioDisplayMode.Du => LayoutMeasurementUnit.Du,
        _                         => LayoutMeasurementUnit.Pixels,
    };

    /// <summary>送入模板的照片行解析单位：未裁剪时属原图数据（mix 用 px），已裁剪时属裁剪变更（mix 随工作单位）。</summary>
    public LayoutMeasurementUnit EffectiveRowUnit => _displayMode switch
    {
        AspectRatioDisplayMode.Du     => LayoutMeasurementUnit.Du,
        AspectRatioDisplayMode.Pixels => LayoutMeasurementUnit.Pixels,
        _                             => Comparison.IsCropped ? _workingUnit : LayoutMeasurementUnit.Pixels,
    };

    /// <summary>模板成片与目标画幅调整增量的解析单位：mix 模式下随当前工作单位。</summary>
    public LayoutMeasurementUnit EditingRowUnit => _displayMode switch
    {
        AspectRatioDisplayMode.Du     => LayoutMeasurementUnit.Du,
        AspectRatioDisplayMode.Pixels => LayoutMeasurementUnit.Pixels,
        _                             => _workingUnit,
    };

    public RelayCommand SelectDuModeCommand
    {
        get;
    }

    public RelayCommand SelectMixModeCommand
    {
        get;
    }

    public RelayCommand SelectPixelsModeCommand
    {
        get;
    }

    public bool HasLower      => Comparison.LowerNeighbor is not null;
    public bool HasUpper      => Comparison.UpperNeighbor is not null;
    public bool HasCanvas     => Comparison.HasFramedCanvas;
    public bool IsCropped     => Comparison.IsCropped;
    public bool IsLowerCloser => Comparison.CloserSide == AspectRatioNeighborSide.Lower;
    public bool IsUpperCloser => Comparison.CloserSide == AspectRatioNeighborSide.Upper;

    public AspectRatioNeighborSide CloserSide => Comparison.CloserSide;

    public string LowerFullText
    {
        get;
    }

    public string LowerCompactText
    {
        get;
    }

    public string PhotoText
    {
        get;
    }

    public string CanvasText
    {
        get;
    }

    public string UpperFullText
    {
        get;
    }

    public string UpperCompactText
    {
        get;
    }

    public string ToolTipText
    {
        get;
    }

    public string AccessibleName
    {
        get;
    }

    public string HeaderTitle
    {
        get;
    }

    /// <summary>顶栏展示的 W/H 公式说明（例如 "W/H = 1.41"）。</summary>
    public string PrimaryRatioFormulaText
    {
        get;
    }

    public string OrientationBadgeText
    {
        get;
    }

    public string MatchedStandardBadgeText
    {
        get;
    }

    public bool HasMatchedStandardBadge => !string.IsNullOrEmpty(MatchedStandardBadgeText);

    public string OriginalSizeText => OriginalRowUnit == LayoutMeasurementUnit.Du
        ? _originalDuSizeText
        : _originalPixelSizeText;

    public string OriginalRatioText
    {
        get;
    }

    public string OriginalMpDisplayText => OriginalRowUnit == LayoutMeasurementUnit.Pixels
        ? _originalMpText
        : "";

    public string EffectiveRowLabel
    {
        get;
    }

    public string EffectiveSizeText => EffectiveRowUnit == LayoutMeasurementUnit.Du
        ? _effectiveDuSizeText
        : _effectivePixelSizeText;

    public string EffectiveRatioText
    {
        get;
    }

    public string EffectiveMpDisplayText => EffectiveRowUnit == LayoutMeasurementUnit.Pixels
        ? _effectiveMpText
        : "";

    public string CanvasSizeText => EditingRowUnit == LayoutMeasurementUnit.Du
        ? _canvasDuSizeText
        : _canvasPixelSizeText;

    public string CanvasRatioText
    {
        get;
    }

    public string CanvasMpDisplayText => EditingRowUnit == LayoutMeasurementUnit.Pixels
        ? _canvasMpText
        : "";

    /// <summary>常驻单行换算基准注记（例如 "1 du = 7.01 px（按照片长边 7008 px = 1000 du）"）。</summary>
    public string ScaleConversionNote
    {
        get;
    }

    public string PaddingInfoText
    {
        get;
    }

    public bool HasPaddingInfo => !string.IsNullOrEmpty(PaddingInfoText);

    public bool ShowRuler => Comparison.Spectrum.Stops.Count > 0;

    public string RulerPrimaryLabel
    {
        get;
    }

    public string RulerPhotoLabel
    {
        get;
    }

    public string RulerDirectionHint
    {
        get;
    }

    public bool HasRulerDirectionHint => !string.IsNullOrEmpty(RulerDirectionHint);

    public AspectRatioNeighborPresentation? LowerDetail => EditingRowUnit == LayoutMeasurementUnit.Du
        ? _lowerDuDetail
        : _lowerPixelDetail;

    public AspectRatioNeighborPresentation? UpperDetail => EditingRowUnit == LayoutMeasurementUnit.Du
        ? _upperDuDetail
        : _upperPixelDetail;

    public bool HasLowerDetail => _lowerPixelDetail is not null;
    public bool HasUpperDetail => _upperPixelDetail is not null;

    /// <summary>将滑动条悬停查表探测结果按当前编辑域解析单位（du 或 px）格式化为实时说明。</summary>
    public string FormatHoverReadout(double ratio, StandardAspectRatioEntry? snappedStandard, int widthDeltaPx, int heightDeltaPx)
    {
        var ratioDec = AspectRatioAnalyzer.FormatDecimal(ratio, DecimalPlaces);
        string deltaText;
        if (EditingRowUnit == LayoutMeasurementUnit.Du)
        {
            var (wDu, hDu) = AspectRatioAnalyzer.ComputeDuDeltasForRatio(
                Comparison.PrimaryMetrics.PixelSize,
                Comparison.PixelsPerDu,
                ratio);
            deltaText = FormatDuDelta(wDu, hDu, _localization);
        }
        else
        {
            deltaText = FormatPixelDelta(widthDeltaPx, heightDeltaPx, _localization);
        }

        if (snappedStandard is not null)
        {
            return string.Format(
                _localization.Culture,
                _localization.Get("StatusBar_AspectHoverStandard", "{0} (W/H = {1}) · {2}"),
                snappedStandard.Label,
                ratioDec,
                deltaText);
        }

        return string.Format(
            _localization.Culture,
            _localization.Get("StatusBar_AspectHoverFree", "W/H = {0} · {1}"),
            ratioDec,
            deltaText);
    }

    public static AspectRatioStatusPresentation? Create(
        AspectRatioComparison? comparison,
        ILocalizationService localization,
        AspectRatioDisplayMode initialMode = AspectRatioDisplayMode.Mix,
        Action<AspectRatioDisplayMode>? onDisplayModeChanged = null,
        LayoutMeasurementUnit workingUnit = LayoutMeasurementUnit.Du)
    {
        ArgumentNullException.ThrowIfNull(localization);
        if (comparison is null)
        {
            return null;
        }

        var decimals    = comparison.DecimalPlaces;
        var pixelsPerDu = comparison.PixelsPerDu;
        var lower       = comparison.LowerNeighbor;
        var upper       = comparison.UpperNeighbor;
        var primary     = comparison.PrimaryMetrics;

        var lowerFull    = lower is null ? "" : AspectRatioAnalyzer.FormatStandardWithDecimal(lower.Entry, decimals);
        var lowerCompact = lower?.Entry.Label ?? "";
        var upperFull    = upper is null ? "" : AspectRatioAnalyzer.FormatStandardWithDecimal(upper.Entry, decimals);
        var upperCompact = upper?.Entry.Label ?? "";

        var photoText = FormatInlineMetrics(comparison.EffectivePhoto, decimals);
        var canvasText = comparison.FramedCanvas is { } canvas
            ? FormatInlineMetrics(canvas, decimals)
            : "";

        var headerTitle = localization.Get("StatusBar_AspectDetailsTitle", "Aspect Ratio Details");
        var primaryDec  = AspectRatioAnalyzer.FormatDecimal(primary.Ratio, decimals);
        var primaryRatioFormula = string.Create(CultureInfo.InvariantCulture, $"W/H = {primaryDec}");
        var orientationBadge = FormatOrientation(primary.Ratio, localization);
        var matchedBadge = primary.MatchedStandard is { } matched
            ? string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectMatchedBadge", "≈ {0}"),
                matched.Label)
            : "";

        var originalPixelSize = FormatFullPixelSize(comparison.OriginalPhoto.PixelSize);
        var originalDuSize    = FormatFullDuSize(comparison.OriginalPhoto.PixelSize, pixelsPerDu);
        var originalRatio     = FormatDetailRatio(comparison.OriginalPhoto, decimals);
        var originalMp        = FormatMegapixels(comparison.OriginalPhoto.Megapixels);

        var effectiveRowLabel = comparison.IsCropped
            ? localization.Get("StatusBar_AspectCroppedPhotoLabel", "Cropped photo")
            : localization.Get("StatusBar_AspectOriginalPhotoLabel", "Source photo");
        var effectivePixelSize = FormatFullPixelSize(comparison.EffectivePhoto.PixelSize);
        var effectiveDuSize    = FormatFullDuSize(comparison.EffectivePhoto.PixelSize, pixelsPerDu);
        var effectiveRatio     = FormatDetailRatio(comparison.EffectivePhoto, decimals);
        var effectiveMp        = FormatMegapixels(comparison.EffectivePhoto.Megapixels);

        var canvasPixelSize = comparison.FramedCanvas is { } fcPx ? FormatFullPixelSize(fcPx.PixelSize) : "";
        var canvasDuSize    = comparison.FramedCanvas is { } fcDu ? FormatFullDuSize(fcDu.PixelSize, pixelsPerDu) : "";
        var canvasRatio     = comparison.FramedCanvas is { } fcRatio ? FormatDetailRatio(fcRatio, decimals) : "";
        var canvasMp        = comparison.FramedCanvas is { } fcMp ? FormatMegapixels(fcMp.Megapixels) : "";

        var photoLongEdgePx = Math.Max(comparison.EffectivePhoto.PixelSize.Width, comparison.EffectivePhoto.PixelSize.Height);
        var scaleConversionNote = string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectDuScaleNote", "1 du = {0} px (photo long edge {1} px = 1000 du)"),
            pixelsPerDu.ToString("0.##", CultureInfo.InvariantCulture),
            photoLongEdgePx);

        var paddingInfo = FormatPaddingInfo(
            comparison.PaddingSource,
            comparison.AppliedTemplateMinimumAspectRatio,
            localization);

        var rulerPrimaryLabel  = primaryDec;
        var rulerPhotoLabel    = AspectRatioAnalyzer.FormatDecimal(comparison.EffectivePhoto.Ratio, decimals);
        var rulerDirectionHint = BuildDirectionHint(comparison, decimals, localization);

        var closerBadgeText = localization.Get("StatusBar_AspectCloserBadge", "Closer");
        var (lowerPixelDetail, lowerDuDetail) = lower is null
            ? (null, null)
            : BuildNeighborPair(
                lower,
                primary.PixelSize,
                pixelsPerDu,
                comparison.CloserSide == AspectRatioNeighborSide.Lower,
                closerBadgeText,
                decimals,
                localization);
        var (upperPixelDetail, upperDuDetail) = upper is null
            ? (null, null)
            : BuildNeighborPair(
                upper,
                primary.PixelSize,
                pixelsPerDu,
                comparison.CloserSide == AspectRatioNeighborSide.Upper,
                closerBadgeText,
                decimals,
                localization);

        var toolTip = BuildToolTip(comparison, lowerFull, upperFull, photoText, canvasText, localization);
        var accessibleName = string.IsNullOrEmpty(canvasText)
            ? string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectAccessiblePhotoOnly", "Photo aspect ratio: {0}"),
                photoText)
            : string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectAccessibleComparison", "Photo {0}, framed canvas {1}"),
                photoText,
                canvasText);

        return new AspectRatioStatusPresentation(
            localization,
            comparison,
            initialMode,
            workingUnit,
            onDisplayModeChanged,
            lowerFull,
            lowerCompact,
            photoText,
            canvasText,
            upperFull,
            upperCompact,
            toolTip,
            accessibleName,
            headerTitle,
            primaryRatioFormula,
            orientationBadge,
            matchedBadge,
            originalPixelSize,
            originalDuSize,
            originalRatio,
            originalMp,
            effectiveRowLabel,
            effectivePixelSize,
            effectiveDuSize,
            effectiveRatio,
            effectiveMp,
            canvasPixelSize,
            canvasDuSize,
            canvasRatio,
            canvasMp,
            scaleConversionNote,
            paddingInfo,
            rulerPrimaryLabel,
            rulerPhotoLabel,
            rulerDirectionHint,
            lowerPixelDetail,
            lowerDuDetail,
            upperPixelDetail,
            upperDuDetail);
    }

    private static string FormatInlineMetrics(AspectRatioMetrics metrics, int decimalPlaces)
    {
        var dec = AspectRatioAnalyzer.FormatDecimal(metrics.Ratio, decimalPlaces);
        return string.Create(CultureInfo.InvariantCulture,
            $"{metrics.PixelSize.Width}×{metrics.PixelSize.Height} ({dec})");
    }

    private static string FormatFullPixelSize(RasterImageSize size) =>
        string.Create(CultureInfo.InvariantCulture, $"{size.Width} × {size.Height} px");

    private static string FormatFullDuSize(RasterImageSize size, double pixelsPerDu)
    {
        var (wDu, hDu) = AspectRatioAnalyzer.ConvertSizeToWholeDu(size, pixelsPerDu);
        return string.Create(CultureInfo.InvariantCulture, $"{wDu} × {hDu} du");
    }

    private static string FormatMegapixels(double mp) =>
        string.Create(CultureInfo.InvariantCulture, $"{mp:F1} MP");

    private static string FormatDetailRatio(AspectRatioMetrics metrics, int decimalPlaces)
    {
        var dec = AspectRatioAnalyzer.FormatDecimal(metrics.Ratio, decimalPlaces);
        return metrics.MatchedStandard is { } matched
            ? string.Create(CultureInfo.InvariantCulture, $"{dec} · {matched.Label}")
            : dec;
    }

    private static string FormatOrientation(double ratio, ILocalizationService localization)
    {
        if (Math.Abs(ratio - 1d) <= 0.01d)
        {
            return localization.Get("StatusBar_AspectOrientationSquare", "Square");
        }

        return ratio > 1d
            ? localization.Get("StatusBar_AspectOrientationLandscape", "Landscape")
            : localization.Get("StatusBar_AspectOrientationPortrait", "Portrait");
    }

    private static string FormatPaddingInfo(
        CanvasPaddingAppliedSource paddingSource,
        double? appliedTemplateMinAspect,
        ILocalizationService localization)
    {
        return paddingSource switch
        {
            CanvasPaddingAppliedSource.OuterMatSymmetric =>
                localization.Get("StatusBar_AspectPaddingOuterMat", "Outer symmetric padding active"),
            CanvasPaddingAppliedSource.TemplateMinimumAspect => appliedTemplateMinAspect is { } minRatio
                ? string.Format(
                    localization.Culture,
                    localization.Get("StatusBar_AspectPaddingTemplateMin",
                        "Template minimum aspect ratio active (≥ {0})"),
                    AspectRatioAnalyzer.FormatDecimal(minRatio, 2))
                : localization.Get("StatusBar_AspectPaddingTemplateMinPlain",
                    "Template minimum aspect ratio active"),
            _ => "",
        };
    }

    private static string BuildDirectionHint(
        AspectRatioComparison comparison,
        int decimals,
        ILocalizationService localization)
    {
        if (comparison.FramedCanvas is not { } canvas)
        {
            return "";
        }

        var photoRatio  = comparison.EffectivePhoto.Ratio;
        var canvasRatio = canvas.Ratio;
        var photoDec    = AspectRatioAnalyzer.FormatDecimal(photoRatio, decimals);
        var canvasDec   = AspectRatioAnalyzer.FormatDecimal(canvasRatio, decimals);
        var logDelta    = Math.Log(canvasRatio / photoRatio);

        if (Math.Abs(logDelta) <= 0.002d)
        {
            return string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectShiftUnchanged", "Template preserves aspect ratio ({0})"),
                canvasDec);
        }

        return logDelta < 0d
            ? string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectShiftNarrower", "Template makes canvas narrower ({0} → {1})"),
                photoDec,
                canvasDec)
            : string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectShiftWider", "Template makes canvas wider ({0} → {1})"),
                photoDec,
                canvasDec);
    }

    private static (AspectRatioNeighborPresentation Pixel, AspectRatioNeighborPresentation Du) BuildNeighborPair(
        AspectRatioNeighbor neighbor,
        RasterImageSize currentPixelSize,
        double pixelsPerDu,
        bool isCloser,
        string closerBadgeText,
        int decimals,
        ILocalizationService localization)
    {
        var stdLabel   = AspectRatioAnalyzer.FormatStandardWithDecimal(neighbor.Entry, decimals);
        var usage      = localization.Get(neighbor.Entry.UsageResourceKey, neighbor.Entry.UsageFallback);
        var deviation  = AspectRatioAnalyzer.FormatDeviationPercent(neighbor.RelativeDeviationPercent);

        var pixelDelta = FormatPixelDelta(neighbor.WidthDeltaPixels, neighbor.HeightDeltaPixels, localization);
        var (wDu, hDu) = AspectRatioAnalyzer.ComputeDuDeltasForRatio(currentPixelSize, pixelsPerDu, neighbor.Entry.Ratio);
        var duDelta    = FormatDuDelta(wDu, hDu, localization);
        var perSideDu  = FormatPerSideSymmetricDu(wDu, hDu, localization);

        var pixelTip = string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectPixelDeltaTip", "Equivalent in du: {0} ({1})"),
            duDelta,
            perSideDu);
        var duTip = string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectDuDeltaTip", "{0} · Pixels: {1}"),
            perSideDu,
            pixelDelta);

        var pixelPres = new AspectRatioNeighborPresentation(
            stdLabel, usage, deviation, pixelDelta, pixelTip, isCloser, closerBadgeText);
        var duPres = new AspectRatioNeighborPresentation(
            stdLabel, usage, deviation, duDelta, duTip, isCloser, closerBadgeText);
        return (pixelPres, duPres);
    }

    internal static string FormatPixelDelta(int widthDeltaPx, int heightDeltaPx, ILocalizationService localization)
    {
        if (widthDeltaPx == 0 && heightDeltaPx == 0)
        {
            return localization.Get("StatusBar_AspectExactMatchDelta", "Exact match");
        }

        var widthPart  = FormatSignedIntAxis("W", widthDeltaPx, "px");
        var heightPart = FormatSignedIntAxis("H", heightDeltaPx, "px");
        return string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectPixelDelta", "{0} or {1}"),
            widthPart,
            heightPart);
    }

    internal static string FormatDuDelta(double widthDeltaDu, double heightDeltaDu, ILocalizationService localization)
    {
        if (Math.Abs(widthDeltaDu) < 0.05d && Math.Abs(heightDeltaDu) < 0.05d)
        {
            return localization.Get("StatusBar_AspectExactMatchDelta", "Exact match");
        }

        var widthPart  = FormatSignedDuAxis("W", widthDeltaDu);
        var heightPart = FormatSignedDuAxis("H", heightDeltaDu);
        return string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectPixelDelta", "{0} or {1}"),
            widthPart,
            heightPart);
    }

    private static string FormatPerSideSymmetricDu(double widthDeltaDu, double heightDeltaDu, ILocalizationService localization)
    {
        var halfW = FormatSignedDuAxis("L/R", widthDeltaDu * 0.5d, signedPrefixOnly: true);
        var halfH = FormatSignedDuAxis("T/B", heightDeltaDu * 0.5d, signedPrefixOnly: true);
        return string.Format(
            localization.Culture,
            localization.Get("StatusBar_AspectSymmetricPerSideDu", "Per side: L/R {0} each or T/B {1} each"),
            halfW,
            halfH);
    }

    private static string FormatSignedIntAxis(string axis, int delta, string unit) => delta switch
    {
        > 0 => string.Create(CultureInfo.InvariantCulture, $"+{axis} {delta} {unit}"),
        < 0 => string.Create(CultureInfo.InvariantCulture, $"-{axis} {Math.Abs(delta)} {unit}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{axis} 0 {unit}"),
    };

    private static string FormatSignedDuAxis(string axis, double deltaDu, bool signedPrefixOnly = false)
    {
        var abs = Math.Abs(deltaDu);
        var mag = AspectRatioAnalyzer.FormatDuMagnitude(abs);
        if (mag == "0")
        {
            return signedPrefixOnly
                ? "0 du"
                : string.Create(CultureInfo.InvariantCulture, $"{axis} 0 du");
        }

        var sign = deltaDu > 0d ? "+" : "-";
        return signedPrefixOnly
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}{mag} du")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}{axis} {mag} du");
    }

    private static string BuildToolTip(
        AspectRatioComparison comparison,
        string lowerFull,
        string upperFull,
        string photoText,
        string canvasText,
        ILocalizationService localization)
    {
        var lines = new List<string>(4);
        var photoLabel = comparison.IsCropped
            ? localization.Get("StatusBar_AspectCroppedPhotoLabel", "Cropped photo")
            : localization.Get("StatusBar_AspectOriginalPhotoLabel", "Source photo");
        lines.Add($"{photoLabel}: {photoText}");

        if (!string.IsNullOrEmpty(canvasText))
        {
            var canvasLabel = localization.Get("StatusBar_AspectFramedCanvasLabel", "Framed canvas");
            lines.Add($"{canvasLabel}: {canvasText}");
        }

        if (!string.IsNullOrEmpty(lowerFull) && !string.IsNullOrEmpty(upperFull))
        {
            lines.Add(string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectRangeSummary", "Adjacent ratios: {0} < T < {1}"),
                lowerFull,
                upperFull));
        }
        else if (!string.IsNullOrEmpty(lowerFull))
        {
            lines.Add(string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectLowerOnlySummary", "Adjacent ratio: {0} < T"),
                lowerFull));
        }
        else if (!string.IsNullOrEmpty(upperFull))
        {
            lines.Add(string.Format(
                localization.Culture,
                localization.Get("StatusBar_AspectUpperOnlySummary", "Adjacent ratio: T < {0}"),
                upperFull));
        }

        lines.Add(localization.Get("StatusBar_AspectClickHint", "Click for full aspect ratio comparison"));
        return string.Join(Environment.NewLine, lines);
    }
}
