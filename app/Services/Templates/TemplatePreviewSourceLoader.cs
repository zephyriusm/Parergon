using System.Security.Cryptography;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates;

/// <summary>Validates portable registered preview sample assets.</summary>
internal static class TemplatePreviewSourceLoader
{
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
            Orientation              = 1,
            SoftwareName             = metadata.SoftwareName,
            Artist                   = metadata.Artist,
            Copyright                = metadata.Copyright,
            RawTags                  = new Dictionary<string, string>(StringComparer.Ordinal),
            Warnings                 = [],
        };

    private sealed class ManifestMetadataSource(ImageMetadata metadata) : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }
}
