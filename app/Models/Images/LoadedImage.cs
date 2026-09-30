using Watermark.App.Models.Rendering;

namespace Watermark.App.Models.Images;

/// <summary>
/// Image information read from a source file, independent of any UI image-decoding implementation.
/// </summary>
public sealed class LoadedImage {
    internal LoadedImage(
        string sourcePath,
        ImageFileFormat format,
        RasterImageSize pixelSize,
        EmbeddedIccProfile? iccProfile,
        ImageMetadata metadata) {
        SourcePath = sourcePath;
        Format = format;
        PixelSize = pixelSize;
        IccProfile = iccProfile;
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public ImageFileFormat Format { get; }

    public EmbeddedIccProfile? IccProfile { get; }

    public ImageMetadata Metadata { get; }

    public RasterImageSize PixelSize { get; }

    /// <summary>Unrounded oriented source dimensions retained by preview proxies.</summary>
    public RasterImageSize? LayoutReferenceSize { get; internal init; }

    public string SourcePath { get; }
}
