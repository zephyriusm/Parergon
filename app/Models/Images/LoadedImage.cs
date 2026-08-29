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

    public string SourcePath { get; }
}
