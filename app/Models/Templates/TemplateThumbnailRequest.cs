using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Templates;

/// <summary>A detached saved configuration and its fixed template preview sample.</summary>
public sealed record TemplateThumbnailRequest(string Key, EffectiveTemplate Template, int TargetLongEdge) {
    public MetadataFormattingOptions FormattingOptions { get; init; } = new();
    public TemplatePreviewSample? Sample { get; init; }
    public bool UseRegisteredPreview { get; init; }
}
