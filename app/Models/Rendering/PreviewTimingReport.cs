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
}

public sealed record PreviewStageTiming(string Stage, int Calls, double Milliseconds);

public sealed record PreviewLayerTiming(
    bool BaseReused, ulong CachedPixelBytes, uint CachedBases,
    double BaseRenderMilliseconds, double ContentRenderMilliseconds);
