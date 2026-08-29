namespace Watermark.App.Models.Images;

/// <summary>
/// A source-only thumbnail request. The native producer receives no Preview
/// pipeline state and therefore cannot create a rendered watermark canvas.
/// </summary>
public sealed record ThumbnailRequest(
    ThumbnailKey Key,
    string SourcePath,
    ImageFileFormat Format,
    int Orientation);
