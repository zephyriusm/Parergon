namespace Watermark.App.Services.Templates;

/// <summary>
/// Limits for the independent in-memory template-thumbnail cache.
/// </summary>
public sealed class TemplateThumbnailSettings {
    public int TargetLongEdge { get; init; } = 384;

    public long MaxBytes { get; init; } = 32L * 1024L * 1024L;

    public int MaxEntries { get; init; } = 128;
}
