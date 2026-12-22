namespace Parergon.App.Models.Rendering;

/// <summary>
/// 标准画幅比例参考条目（按宽高比 W / H 严格递增排列）。
/// </summary>
public sealed record StandardAspectRatioEntry(
    string Label,
    double Ratio,
    string UsageResourceKey,
    string UsageFallback,
    bool OmitDecimalWhenTwoPlaces = false);

/// <summary>
/// 当前画幅与某一邻近标准画幅的对比指标。
/// </summary>
public sealed record AspectRatioNeighbor(
    StandardAspectRatioEntry Entry,
    double RelativeDeviationPercent,
    double LogDistance,
    int WidthDeltaPixels,
    int HeightDeltaPixels);

/// <summary>
/// 单个画面（原图、裁后照片或模板成片）的像素与比例指标。
/// </summary>
public sealed record AspectRatioMetrics(
    RasterImageSize PixelSize,
    double Ratio,
    double Megapixels,
    StandardAspectRatioEntry? MatchedStandard);

/// <summary>
/// 模板与裁剪工作区的度量单位（为未来设置页的全局 du / px 开关预留，当前默认使用 Du）。
/// </summary>
public enum LayoutMeasurementUnit
{
    Du,
    Pixels,
}

/// <summary>
/// 画幅详情弹层中的三档单位展示模式：
/// Du（全设计单位）、Mix（原图 px，裁剪与模板变更随当前工作单位）、Pixels（全像素）。
/// </summary>
public enum AspectRatioDisplayMode
{
    Du,
    Mix,
    Pixels,
}

/// <summary>
/// 距离当前比例更近的邻近一侧（空间不足时优先保留）。
/// </summary>
public enum AspectRatioNeighborSide
{
    None,
    Lower,
    Upper,
}

/// <summary>
/// 多档位画幅光谱滑动条中的单个标准画幅停靠点（真实对数坐标）。
/// </summary>
public sealed record AspectRatioSpectrumStop(
    StandardAspectRatioEntry Entry,
    double NormalizedPosition,
    bool IsAdjacentBound,
    bool IsExactMatch);

/// <summary>
/// 局部多档位画幅光谱滑动条数据快照（纯领域模型）。
/// </summary>
public sealed record AspectRatioSpectrum(
    double MinRatio,
    double MaxRatio,
    double PrimaryPosition,
    double? PhotoPosition,
    int PhotoOutOfRangeDirection,
    IReadOnlyList<AspectRatioSpectrumStop> Stops);

/// <summary>
/// 完整的原图 / 裁后 / 模板成片画幅分析快照（纯领域模型，无 UI 框架依赖）。
/// </summary>
public sealed record AspectRatioComparison(
    AspectRatioMetrics OriginalPhoto,
    AspectRatioMetrics EffectivePhoto,
    AspectRatioMetrics? FramedCanvas,
    bool IsCropped,
    CanvasPaddingAppliedSource PaddingSource,
    double? AppliedTemplateMinimumAspectRatio,
    AspectRatioNeighbor? LowerNeighbor,
    AspectRatioNeighbor? UpperNeighbor,
    AspectRatioNeighborSide CloserSide,
    int DecimalPlaces,
    AspectRatioSpectrum Spectrum)
{
    /// <summary>不等式比较的主基准：套用模板后以成片画布为准，否则以当前照片为准。</summary>
    public AspectRatioMetrics PrimaryMetrics => FramedCanvas ?? EffectivePhoto;

    /// <summary>是否存在已渲染的模板成片画布。</summary>
    public bool HasFramedCanvas => FramedCanvas is not null;

    /// <summary>与 ContainerOutputContext 一致的换算比例：1000 du = 送入模板的照片长边像素。</summary>
    public double PixelsPerDu =>
        Math.Max(EffectivePhoto.PixelSize.Width, EffectivePhoto.PixelSize.Height) / 1000d;
}
