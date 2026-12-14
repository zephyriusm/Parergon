using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Images;

/// <summary>
/// Reads just the image-container facts needed for a collection item and its
/// thumbnail request. It never launches ExifTool or decodes source pixels.
/// </summary>
public sealed class ImageProbeService
{
    internal const string UnsupportedFormatMessage = "Only JPEG and PNG source images are supported.";

    public ImageProbe Probe(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        var sourcePath = Path.GetFullPath(imagePath);
        var fileInfo   = new FileInfo(sourcePath);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("The selected image file was not found.", sourcePath);
        }

        using var stream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.SequentialScan);

        ImageContainerHeader header;
        try
        {
            header = ImageBinaryHeaderReader.Read(
                stream,
                ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.Orientation);
        }
        catch (UnsupportedImageFormatException)
        {
            throw new InvalidDataException(UnsupportedFormatMessage);
        }

        var encodedSize = header.Dimensions
                          ?? throw new InvalidDataException("Image dimensions could not be determined.");
        var orientation = header.Orientation;
        var normalizedSize = orientation is >= 5 and <= 8
            ? new RasterImageSize(encodedSize.Height, encodedSize.Width)
            : encodedSize;

        return new ImageProbe(
            sourcePath,
            new ImageFileVersion(fileInfo.Length, fileInfo.LastWriteTimeUtc.Ticks),
            sourcePath,
            header.Format,
            encodedSize,
            normalizedSize,
            orientation);
    }
}
