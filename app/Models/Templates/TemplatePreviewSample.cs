using Parergon.App.Models.Images;

namespace Parergon.App.Models.Templates;

/// <summary>A portable, oriented sRGB sample used by both built-in and saved previews.</summary>
public sealed record TemplatePreviewSampleRegistration(
    string File,
    string? Sha256,
    int Width,
    int Height,
    int LayoutWidth,
    int LayoutHeight,
    ImageMetadata Metadata);

public sealed record TemplatePreviewSample(string FilePath, TemplatePreviewSampleRegistration Registration)
{
    public const int MaximumLongEdge = 1536;
}
