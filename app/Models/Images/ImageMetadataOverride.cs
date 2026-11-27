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

    /// <summary>
    /// Optional base metadata carried by a registered preview sample. Fields left null in this base
    /// remain null after application unless explicitly overridden.
    /// </summary>
    public ImageMetadata? SampleMetadata
    {
        get;
        init;
    }

    public bool IsEmpty => SampleMetadata is null && !(HasLens || HasCamera || HasFocalLength || HasAperture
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
            SampleMetadata         = patch.SampleMetadata ?? SampleMetadata,
        };
    }

    public ImageMetadata ApplyTo(ImageMetadata source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var baseline = SampleMetadata ?? source;
        return new ImageMetadata
        {
            CameraMake               = HasCamera ? CameraMake : baseline.CameraMake,
            CameraModel              = HasCamera ? CameraModel : baseline.CameraModel,
            LensMake                 = HasLens ? LensMake : baseline.LensMake,
            LensModel                = HasLens ? LensModel : baseline.LensModel,
            FocalLengthMillimeters   = HasFocalLength ? FocalLengthMillimeters : baseline.FocalLengthMillimeters,
            FocalLength35Millimeters = baseline.FocalLength35Millimeters,
            Aperture                 = HasAperture ? Aperture : baseline.Aperture,
            ShutterSpeedSeconds      = HasShutter ? ShutterSpeedSeconds : baseline.ShutterSpeedSeconds,
            Iso                      = HasIso ? Iso : baseline.Iso,
            ExposureCompensation     = baseline.ExposureCompensation,
            ExposureMode             = baseline.ExposureMode,
            ExposureProgram          = baseline.ExposureProgram,
            MeteringMode             = baseline.MeteringMode,
            Flash                    = baseline.Flash,
            WhiteBalance             = baseline.WhiteBalance,
            ColorSpace               = baseline.ColorSpace,
            DateTimeOriginal         = HasCaptured ? DateTimeOriginal : baseline.DateTimeOriginal,
            OffsetTimeOriginal       = baseline.OffsetTimeOriginal,
            SubSecTimeOriginal       = baseline.SubSecTimeOriginal,
            GpsLatitude              = baseline.GpsLatitude,
            GpsLongitude             = baseline.GpsLongitude,
            GpsAltitudeMeters        = baseline.GpsAltitudeMeters,
            GpsDirectionDegrees      = baseline.GpsDirectionDegrees,
            Orientation              = SampleMetadata?.Orientation ?? source.Orientation,
            SoftwareName             = baseline.SoftwareName,
            Artist                   = baseline.Artist,
            Copyright                = baseline.Copyright,
            RawTags                  = source.RawTags,
            ReadError                = source.ReadError,
            Warnings                 = source.Warnings,
        };
    }
}
