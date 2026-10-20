namespace Parergon.App.Models.Rendering;

/// <summary>Diagnostic timings contain no image paths, names, or metadata values.</summary>
public sealed record PreviewTimingReport(
    long OperationId,
    DateTimeOffset StartedAt,
    string Kind,
    string TemplateId,
    bool ResumedSession,
    string Outcome,
    double TotalMilliseconds,
    int SourceWidth,
    int SourceHeight,
    string? ProxyLevel,
    bool? ProxyReused,
    string? FailureType,
    IReadOnlyList<PreviewStageTiming> Stages) {
    public PreviewLayerTiming? Layers { get; init; }
    public PreviewNativeTiming? Native { get; init; }
}

public sealed record PreviewStageTiming(string Stage, int Calls, double Milliseconds);

public sealed record PreviewLayerTiming(
    bool BaseReused, ulong CachedPixelBytes, uint CachedBases,
    double BaseRenderMilliseconds, double ContentRenderMilliseconds);

/// <summary>Inclusive parent stages and their children must not be summed together.</summary>
public sealed record PreviewNativeTiming(double TotalMilliseconds, IReadOnlyList<PreviewNativeStageTiming> Stages) {
    public PreviewPhotoCompositeTiming? PhotoComposite { get; init; }
}

/// <summary>Photo placement children; already included in the Native source_place stage.</summary>
public sealed record PreviewPhotoCompositeTiming(
    ulong OpaqueRows, ulong TransparentRows, ulong MixedRows,
    IReadOnlyList<PreviewNativeStageTiming> Stages);

public sealed record PreviewNativeStageTiming(string Stage, double Milliseconds, bool IncludesChildren = false);
