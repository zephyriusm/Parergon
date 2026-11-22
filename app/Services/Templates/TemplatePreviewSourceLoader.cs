using System.Security.Cryptography;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates;

/// <summary>Validates portable master provenance before any generated preview is written.</summary>
internal static class TemplatePreviewSourceLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static (LoadedImage Source, string Sha256) Open(
        string sourcePath, string? sourceManifestPath, ImageService defaultImages)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(defaultImages);
        sourcePath = Path.GetFullPath(sourcePath);
        if (sourceManifestPath is null)
        {
            var source = defaultImages.Open(sourcePath);
            var backendFailure = source.Metadata.Warnings.FirstOrDefault(warning =>
                warning.StartsWith("ExifTool metadata could not be read:", StringComparison.Ordinal)
                || warning.StartsWith("ExifTool metadata reading requires", StringComparison.Ordinal));
            if (backendFailure is not null)
            {
                throw new ArgumentException($"Source metadata could not be loaded for '{sourcePath}': {backendFailure}",
                    nameof(sourcePath));
            }

            using var sourceStream = File.OpenRead(sourcePath);
            return (source, Convert.ToHexString(SHA256.HashData(sourceStream)));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceManifestPath);
        sourceManifestPath = Path.GetFullPath(sourceManifestPath);
        SourceManifest? manifest;
        try
        {
            using var stream = File.OpenRead(sourceManifestPath);
            manifest = JsonSerializer.Deserialize<SourceManifest>(stream, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new ArgumentException(
                $"Source manifest '{sourceManifestPath}' could not be read: {exception.Message}",
                nameof(sourceManifestPath), exception);
        }

        if (manifest is null || manifest.Version != 1 || manifest.Source is not { } registration)
        {
            throw InvalidManifest(sourceManifestPath, "version 1 and a source registration are required.");
        }

        if (!string.Equals(registration.File, Path.GetFileName(sourcePath), StringComparison.Ordinal))
        {
            throw InvalidManifest(sourceManifestPath, "source.file must match the master image filename.");
        }

        if (registration.Sha256 is null || registration.Sha256.Length != 64
                                        || !registration.Sha256.All(Uri.IsHexDigit))
        {
            throw InvalidManifest(sourceManifestPath, "source.sha256 must contain a 64-character SHA-256 hash.");
        }

        if (registration.Width <= 0 || registration.Height <= 0)
        {
            throw InvalidManifest(sourceManifestPath, "source.width and source.height must be positive.");
        }

        var metadata = CreateMetadata(registration.Metadata, sourceManifestPath);
        var bytes    = File.ReadAllBytes(sourcePath);
        var hash     = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(registration.Sha256, hash, StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidManifest(sourceManifestPath, "source.sha256 does not match the master image contents.");
        }

        // This service only consumes the supplied metadata; it never starts ExifTool.
        using var imageStream = new MemoryStream(bytes, writable: false);
        var       image       = new ImageService(new ManifestMetadataSource(metadata)).Open(imageStream, sourcePath);
        if (image.PixelSize.Width != registration.Width || image.PixelSize.Height != registration.Height)
        {
            throw InvalidManifest(sourceManifestPath, "source dimensions do not match the master image.");
        }

        return (image, hash);
    }

    internal static LoadedImage OpenSample(TemplatePreviewSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var registration = sample.Registration;
        if (registration is null || (registration.Sha256 is not null
                                     && (registration.Sha256.Length != 64 || !registration.Sha256.All(Uri.IsHexDigit)))
                                 || registration.Width <= 0 || registration.Height <= 0
                                 || Math.Max(registration.Width, registration.Height) >
                                 TemplatePreviewSample.MaximumLongEdge
                                 || registration.LayoutWidth <= 0 || registration.LayoutHeight <= 0
                                 || registration.Metadata is null ||
                                 registration.Metadata.Orientation is not (null or 1))
        {
            throw new ArgumentException("The bundled sample registration is invalid.", nameof(sample));
        }

        var bytes = File.ReadAllBytes(sample.FilePath);
        if (registration.Sha256 is not null)
        {
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            if (!string.Equals(hash, registration.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The bundled sample SHA-256 does not match its contents.", nameof(sample));
            }
        }

        using var stream = new MemoryStream(bytes, writable: false);
        var source = new ImageService(new ManifestMetadataSource(CreateSampleMetadata(registration.Metadata)))
            .Open(stream, sample.FilePath);
        if (source.Format != ImageFileFormat.Png
            || source.PixelSize.Width != registration.Width || source.PixelSize.Height != registration.Height)
        {
            throw new ArgumentException("The bundled sample must be a PNG with its registered dimensions.",
                nameof(sample));
        }

        return new LoadedImage(source.SourcePath, source.Format, source.PixelSize, source.IccProfile, source.Metadata)
        {
            LayoutReferenceSize = new RasterImageSize(registration.LayoutWidth, registration.LayoutHeight),
        };
    }

    internal static ImageMetadata CreateSampleMetadata(ImageMetadata metadata) =>
        CopyMetadata(metadata, orientation: 1, includeDiagnostics: false);

    private static ImageMetadata CreateMetadata(ImageMetadata? metadata, string manifestPath)
    {
        if (metadata is null || string.IsNullOrWhiteSpace(metadata.CameraMake)
                             || string.IsNullOrWhiteSpace(metadata.CameraModel) ||
                             string.IsNullOrWhiteSpace(metadata.LensModel)
                             || metadata.FocalLengthMillimeters is not { } focalLength ||
                             !double.IsFinite(focalLength) || focalLength <= 0
                             || metadata.Aperture is not { } aperture || !double.IsFinite(aperture) || aperture <= 0
                             || metadata.ShutterSpeedSeconds is not > 0 || metadata.Iso is not > 0
                             || metadata.DateTimeOriginal is null || metadata.DateTimeOriginal == default(DateTime))
        {
            throw InvalidManifest(manifestPath,
                "source.metadata requires cameraMake, cameraModel, lensModel, positive focalLengthMillimeters, "
                + "aperture, shutterSpeedSeconds and iso, and a valid dateTimeOriginal.");
        }

        if (metadata.Orientation is < 1 or > 8)
        {
            throw InvalidManifest(manifestPath, "source.metadata.orientation must be between 1 and 8.");
        }

        return CopyMetadata(metadata, metadata.Orientation ?? 1, includeDiagnostics: true);
    }

    private static ImageMetadata CopyMetadata(ImageMetadata metadata, int orientation, bool includeDiagnostics) =>
        new()
        {
            CameraMake               = metadata.CameraMake,
            CameraModel              = metadata.CameraModel,
            LensMake                 = metadata.LensMake,
            LensModel                = metadata.LensModel,
            FocalLengthMillimeters   = metadata.FocalLengthMillimeters,
            FocalLength35Millimeters = metadata.FocalLength35Millimeters,
            Aperture                 = metadata.Aperture,
            ShutterSpeedSeconds      = metadata.ShutterSpeedSeconds,
            Iso                      = metadata.Iso,
            ExposureCompensation     = metadata.ExposureCompensation,
            ExposureMode             = metadata.ExposureMode,
            ExposureProgram          = metadata.ExposureProgram,
            MeteringMode             = metadata.MeteringMode,
            Flash                    = metadata.Flash,
            WhiteBalance             = metadata.WhiteBalance,
            ColorSpace               = metadata.ColorSpace,
            DateTimeOriginal         = metadata.DateTimeOriginal,
            OffsetTimeOriginal       = metadata.OffsetTimeOriginal,
            SubSecTimeOriginal       = metadata.SubSecTimeOriginal,
            GpsLatitude              = metadata.GpsLatitude,
            GpsLongitude             = metadata.GpsLongitude,
            GpsAltitudeMeters        = metadata.GpsAltitudeMeters,
            GpsDirectionDegrees      = metadata.GpsDirectionDegrees,
            Orientation              = orientation,
            SoftwareName             = metadata.SoftwareName,
            Artist                   = metadata.Artist,
            Copyright                = metadata.Copyright,
            RawTags = includeDiagnostics
                ? metadata.RawTags ?? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal),
            Warnings = includeDiagnostics ? metadata.Warnings ?? [] : [],
        };

    private static ArgumentException InvalidManifest(string path, string reason) =>
        new($"Source manifest '{path}' is invalid: {reason}", "sourceManifestPath");

    private sealed class ManifestMetadataSource(ImageMetadata metadata) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }

    private sealed class SourceManifest
    {
        public int Version
        {
            get;
            init;
        }

        public SourceRegistration? Source
        {
            get;
            init;
        }
    }

    private sealed class SourceRegistration
    {
        public string? File
        {
            get;
            init;
        }

        public string? Sha256
        {
            get;
            init;
        }

        public int Width
        {
            get;
            init;
        }

        public int Height
        {
            get;
            init;
        }

        public ImageMetadata? Metadata
        {
            get;
            init;
        }
    }
}
