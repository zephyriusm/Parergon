using Parergon.App.Models.Images;

namespace Parergon.App.Services.Images;

/// <summary>
/// Opens JPEG and PNG files and returns their dimensions, embedded ICC profile, and metadata
/// via single-pass container header streaming without buffering pixel payloads.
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

        ImageContainerHeader header;
        try
        {
            header = ImageBinaryHeaderReader.Read(
                stream,
                ImageHeaderReadOptions.Dimensions | ImageHeaderReadOptions.IccProfile);
        }
        catch (UnsupportedImageFormatException)
        {
            throw new ImageLoadException(
                sourceName,
                "Only JPEG and PNG source images are supported in this phase.");
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
        {
            throw new ImageLoadException(
                sourceName,
                $"Image file '{sourceName}' could not be decoded.",
                exception);
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException)
        {
            throw new ImageLoadException(
                sourceName,
                $"Unable to read image stream '{sourceName}'.",
                exception);
        }

        try
        {
            var pixelSize = header.Dimensions
                            ?? throw new InvalidDataException("Image dimensions could not be determined.");
            var metadata = _metadataSource.Read(new ImageMetadataReadRequest(
                header.Format,
                sourceName,
                sourcePath));
            var iccProfile = CreateIccProfile(header.IccProfileBytes, metadata);

            return new LoadedImage(
                sourceName,
                header.Format,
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

    private static EmbeddedIccProfile? CreateIccProfile(
        byte[]? profileData,
        ImageMetadata metadata)
    {
        if (profileData is null || profileData.Length == 0)
        {
            return null;
        }

        return EmbeddedIccProfile.FromOwnedBytes(
            profileData,
            FindMetadataValue(
                metadata.RawTags,
                "ICC_Profile:ProfileDescription",
                "ICC_Profile:ProfileDescriptionML"),
            FindMetadataValue(
                metadata.RawTags,
                "ICC-header:ColorSpaceData",
                "ICC_Profile:ColorSpaceData"));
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
