namespace Watermark.App.Models.Templates;

/// <summary>A detached saved configuration for the fixed template preview sample.</summary>
public sealed record TemplateThumbnailRequest(string Key, EffectiveTemplate Template, int TargetLongEdge);
