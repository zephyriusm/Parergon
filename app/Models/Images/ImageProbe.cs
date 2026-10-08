using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Images;

/// <summary>
/// Lightweight image collection data read at import time. Full metadata and
/// ICC are intentionally loaded only when the image becomes SelectedImage.
/// </summary>
public sealed record ImageProbe(
    string Identity,
    ImageFileVersion Version,
    string SourcePath,
    ImageFileFormat Format,
    RasterImageSize EncodedPixelSize,
    RasterImageSize NormalizedPixelSize,
    int Orientation);
