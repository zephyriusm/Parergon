using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Images;

/// <summary>
/// Image information read from a source file, independent of any UI image-decoding implementation.
/// </summary>
public sealed class LoadedImage
{
    internal LoadedImage(
        string sourcePath,
        ImageFileFormat format,
        RasterImageSize pixelSize,
        EmbeddedIccProfile? iccProfile,
        ImageMetadata metadata)
    {
        SourcePath = sourcePath;
        Format     = format;
        PixelSize  = pixelSize;
        IccProfile = iccProfile;
        Metadata   = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public ImageFileFormat Format
    {
        get;
    }

    public EmbeddedIccProfile? IccProfile
    {
        get;
    }

    public ImageMetadata Metadata
    {
        get;
    }

    public RasterImageSize PixelSize
    {
        get;
    }

    /// <summary>Unrounded oriented source dimensions retained by preview proxies.</summary>
    public RasterImageSize? LayoutReferenceSize
    {
        get;
        internal init;
    }

    public string SourcePath
    {
        get;
    }

    public LoadedImage WithMetadata(ImageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return new LoadedImage(SourcePath, Format, PixelSize, IccProfile, metadata)
        {
            LayoutReferenceSize = LayoutReferenceSize,
        };
    }
}
