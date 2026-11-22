namespace Parergon.App.Models.Images;

/// <summary>
/// Session-only changes to the editable Image Data fields. A present field
/// with a null value explicitly clears it; absent fields retain source values.
/// </summary>
public sealed record ImageMetadataOverride
{
    public bool HasLens
    {
        get;
        init;
    }

    public string? LensMake
    {
        get;
        init;
    }

    public string? LensModel
    {
        get;
        init;
    }

    public bool HasCamera
    {
        get;
        init;
    }

    public string? CameraMake
    {
        get;
        init;
    }

    public string? CameraModel
    {
        get;
        init;
    }

    public bool HasFocalLength
    {
        get;
        init;
    }

    public double? FocalLengthMillimeters
    {
        get;
        init;
    }

    public bool HasAperture
    {
        get;
        init;
    }

    public double? Aperture
    {
        get;
        init;
    }

    public bool HasShutter
    {
        get;
        init;
    }

    public decimal? ShutterSpeedSeconds
    {
        get;
        init;
    }

    public bool HasIso
    {
        get;
        init;
    }

    public int? Iso
    {
        get;
        init;
    }

    public bool HasCaptured
    {
        get;
        init;
    }

    public DateTime? DateTimeOriginal
    {
        get;
        init;
    }

    public bool IsEmpty => !(HasLens || HasCamera || HasFocalLength || HasAperture
                             || HasShutter || HasIso || HasCaptured);

    public ImageMetadataOverride Merge(ImageMetadataOverride patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return new ImageMetadataOverride
        {
            HasLens                = HasLens || patch.HasLens,
            LensMake               = patch.HasLens ? patch.LensMake : LensMake,
            LensModel              = patch.HasLens ? patch.LensModel : LensModel,
            HasCamera              = HasCamera || patch.HasCamera,
            CameraMake             = patch.HasCamera ? patch.CameraMake : CameraMake,
            CameraModel            = patch.HasCamera ? patch.CameraModel : CameraModel,
            HasFocalLength         = HasFocalLength || patch.HasFocalLength,
            FocalLengthMillimeters = patch.HasFocalLength ? patch.FocalLengthMillimeters : FocalLengthMillimeters,
            HasAperture            = HasAperture || patch.HasAperture,
            Aperture               = patch.HasAperture ? patch.Aperture : Aperture,
            HasShutter             = HasShutter || patch.HasShutter,
            ShutterSpeedSeconds    = patch.HasShutter ? patch.ShutterSpeedSeconds : ShutterSpeedSeconds,
            HasIso                 = HasIso || patch.HasIso,
            Iso                    = patch.HasIso ? patch.Iso : Iso,
            HasCaptured            = HasCaptured || patch.HasCaptured,
            DateTimeOriginal       = patch.HasCaptured ? patch.DateTimeOriginal : DateTimeOriginal,
        };
    }

    public ImageMetadata ApplyTo(ImageMetadata source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new ImageMetadata
        {
            CameraMake               = HasCamera ? CameraMake : source.CameraMake,
            CameraModel              = HasCamera ? CameraModel : source.CameraModel,
            LensMake                 = HasLens ? LensMake : source.LensMake,
            LensModel                = HasLens ? LensModel : source.LensModel,
            FocalLengthMillimeters   = HasFocalLength ? FocalLengthMillimeters : source.FocalLengthMillimeters,
            FocalLength35Millimeters = source.FocalLength35Millimeters,
            Aperture                 = HasAperture ? Aperture : source.Aperture,
            ShutterSpeedSeconds      = HasShutter ? ShutterSpeedSeconds : source.ShutterSpeedSeconds,
            Iso                      = HasIso ? Iso : source.Iso,
            ExposureCompensation     = source.ExposureCompensation,
            ExposureMode             = source.ExposureMode,
            ExposureProgram          = source.ExposureProgram,
            MeteringMode             = source.MeteringMode,
            Flash                    = source.Flash,
            WhiteBalance             = source.WhiteBalance,
            ColorSpace               = source.ColorSpace,
            DateTimeOriginal         = HasCaptured ? DateTimeOriginal : source.DateTimeOriginal,
            OffsetTimeOriginal       = source.OffsetTimeOriginal,
            SubSecTimeOriginal       = source.SubSecTimeOriginal,
            GpsLatitude              = source.GpsLatitude,
            GpsLongitude             = source.GpsLongitude,
            GpsAltitudeMeters        = source.GpsAltitudeMeters,
            GpsDirectionDegrees      = source.GpsDirectionDegrees,
            Orientation              = source.Orientation,
            SoftwareName             = source.SoftwareName,
            Artist                   = source.Artist,
            Copyright                = source.Copyright,
            RawTags                  = source.RawTags,
            ReadError                = source.ReadError,
            Warnings                 = source.Warnings,
        };
    }
}
