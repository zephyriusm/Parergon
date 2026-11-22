using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Opens JPEG and PNG files and returns their decoded pixels, dimensions, ICC profile, and metadata.
/// </summary>
public sealed class ImageService
{
    private readonly IImageMetadataSource _metadataSource;

    public ImageService()
        : this(new ExifToolImageMetadataSource())
    {
    }

    public ImageService(IImageMetadataSource metadataSource)
    {
        _metadataSource = metadataSource ?? throw new ArgumentNullException(nameof(metadataSource));
    }

    public LoadedImage Open(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        var fullImagePath = Path.GetFullPath(imagePath);
        try
        {
            using var stream = File.OpenRead(fullImagePath);
            return OpenCore(stream, fullImagePath, fullImagePath);
        }
        catch (ImageLoadException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ImageLoadException(
                fullImagePath,
                $"Unable to read image file '{fullImagePath}'.",
                exception);
        }
    }

    public LoadedImage Open(Stream stream, string sourceName)
    {
        return OpenCore(stream, sourceName, sourcePath: null);
    }

    private LoadedImage OpenCore(Stream stream, string sourceName, string? sourcePath)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);

        if (!stream.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(stream));
        }

        var imageData = ReadImageData(stream, sourceName);
        var format    = DetectFormat(imageData.Span, sourceName);
        try
        {
            var pixelSize = ImageDimensionReader.Read(imageData.Span, format);
            var metadata = _metadataSource.Read(new ImageMetadataReadRequest(
                imageData,
                format,
                sourceName,
                sourcePath));
            var iccProfile = CreateIccProfile(imageData.Span, format, metadata);

            return new LoadedImage(
                sourceName,
                format,
                pixelSize,
                iccProfile,
                metadata);
        }
        catch (ImageLoadException)
        {
            throw;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException)
        {
            throw new ImageLoadException(
                sourceName,
                $"Image file '{sourceName}' could not be decoded.",
                exception);
        }
    }

    private static ReadOnlyMemory<byte> ReadImageData(Stream stream, string sourceName)
    {
        try
        {
            using var output = new MemoryStream();
            stream.CopyTo(output);
            var sourceType = stream.GetType();
            if (sourceType == typeof(FileStream) || sourceType == typeof(MemoryStream))
            {
                return output.GetBuffer().AsMemory(0, checked((int)output.Length));
            }

            // Custom CopyTo overrides can retain the destination buffer, so isolate their snapshot.
            return output.ToArray();
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException)
        {
            throw new ImageLoadException(
                sourceName,
                $"Unable to read image stream '{sourceName}'.",
                exception);
        }
    }

    private static ImageFileFormat DetectFormat(ReadOnlySpan<byte> imageData, string sourceName)
    {
        if (imageData.Length >= 3 && imageData[..3].SequenceEqual(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return ImageFileFormat.Jpeg;
        }

        if (imageData.Length >= 8 && imageData[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            return ImageFileFormat.Png;
        }

        throw new ImageLoadException(
            sourceName,
            "Only JPEG and PNG source images are supported in this phase.");
    }

    private static EmbeddedIccProfile? CreateIccProfile(
        ReadOnlySpan<byte> imageData,
        ImageFileFormat format,
        ImageMetadata metadata)
    {
        var profileData = IccProfileReader.Extract(imageData, format);
        if (profileData is null || profileData.Length == 0)
        {
            return null;
        }

        return EmbeddedIccProfile.FromOwnedBytes(
            profileData,
            FindMetadataValue(
                metadata.RawTags,
                "ICC_Profile:ProfileDescription",
                "ICC_Profile:ProfileDescriptionML",
                "ICC Profile.Profile Description"),
            FindMetadataValue(
                metadata.RawTags,
                "ICC-header:ColorSpaceData",
                "ICC_Profile:ColorSpaceData",
                "ICC Profile.Profile Color Space",
                "ICC Profile.Color Space"));
    }

    private static string? FindMetadataValue(
        IReadOnlyDictionary<string, string> values,
        params string[] keys)
    {
        foreach (var key in keys)
        {
            if (values.TryGetValue(key, out var value))
            {
                return value;
            }
        }

        return null;
    }
}
