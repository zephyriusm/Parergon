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

    public bool HasLensMake
    {
        get;
        init;
    }

    public bool HasLensModel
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

    public bool HasCameraMake
    {
        get;
        init;
    }

    public bool HasCameraModel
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

    public bool HasFocalLength35mm
    {
        get;
        init;
    }

    public double? FocalLength35Millimeters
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

    public bool HasArtist
    {
        get;
        init;
    }

    public string? Artist
    {
        get;
        init;
    }

    public bool HasGpsCoordinates
    {
        get;
        init;
    }

    public double? GpsLatitude
    {
        get;
        init;
    }

    public double? GpsLongitude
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

    public bool IsEmpty => SampleMetadata is null && !(HasLens || HasLensMake || HasLensModel
                                                        || HasCamera || HasCameraMake || HasCameraModel
                                                        || HasFocalLength || HasFocalLength35mm
                                                        || HasAperture || HasShutter || HasIso || HasCaptured
                                                        || HasArtist || HasGpsCoordinates);

    public ImageMetadataOverride Merge(ImageMetadataOverride patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        var patchLensMake    = patch.HasLensMake || patch.HasLens;
        var patchLensModel   = patch.HasLensModel || patch.HasLens;
        var patchCameraMake  = patch.HasCameraMake || patch.HasCamera;
        var patchCameraModel = patch.HasCameraModel || patch.HasCamera;
        return new ImageMetadataOverride
        {
            HasLens                  = HasLens || patch.HasLens,
            HasLensMake              = HasLensMake || patch.HasLensMake,
            HasLensModel             = HasLensModel || patch.HasLensModel,
            LensMake                 = patchLensMake ? patch.LensMake : LensMake,
            LensModel                = patchLensModel ? patch.LensModel : LensModel,
            HasCamera                = HasCamera || patch.HasCamera,
            HasCameraMake            = HasCameraMake || patch.HasCameraMake,
            HasCameraModel           = HasCameraModel || patch.HasCameraModel,
            CameraMake               = patchCameraMake ? patch.CameraMake : CameraMake,
            CameraModel              = patchCameraModel ? patch.CameraModel : CameraModel,
            HasFocalLength           = HasFocalLength || patch.HasFocalLength,
            FocalLengthMillimeters   = patch.HasFocalLength ? patch.FocalLengthMillimeters : FocalLengthMillimeters,
            HasFocalLength35mm       = HasFocalLength35mm || patch.HasFocalLength35mm,
            FocalLength35Millimeters = patch.HasFocalLength35mm ? patch.FocalLength35Millimeters : FocalLength35Millimeters,
            HasAperture              = HasAperture || patch.HasAperture,
            Aperture                 = patch.HasAperture ? patch.Aperture : Aperture,
            HasShutter               = HasShutter || patch.HasShutter,
            ShutterSpeedSeconds      = patch.HasShutter ? patch.ShutterSpeedSeconds : ShutterSpeedSeconds,
            HasIso                   = HasIso || patch.HasIso,
            Iso                      = patch.HasIso ? patch.Iso : Iso,
            HasCaptured              = HasCaptured || patch.HasCaptured,
            DateTimeOriginal         = patch.HasCaptured ? patch.DateTimeOriginal : DateTimeOriginal,
            HasArtist                = HasArtist || patch.HasArtist,
            Artist                   = patch.HasArtist ? patch.Artist : Artist,
            HasGpsCoordinates        = HasGpsCoordinates || patch.HasGpsCoordinates,
            GpsLatitude              = patch.HasGpsCoordinates ? patch.GpsLatitude : GpsLatitude,
            GpsLongitude             = patch.HasGpsCoordinates ? patch.GpsLongitude : GpsLongitude,
            SampleMetadata           = patch.SampleMetadata ?? SampleMetadata,
        };
    }

    public ImageMetadata ApplyTo(ImageMetadata source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var baseline = SampleMetadata ?? source;
        return new ImageMetadata
        {
            CameraMake               = HasCameraMake || HasCamera ? CameraMake : baseline.CameraMake,
            CameraModel              = HasCameraModel || HasCamera ? CameraModel : baseline.CameraModel,
            LensMake                 = HasLensMake || HasLens ? LensMake : baseline.LensMake,
            LensModel                = HasLensModel || HasLens ? LensModel : baseline.LensModel,
            FocalLengthMillimeters   = HasFocalLength ? FocalLengthMillimeters : baseline.FocalLengthMillimeters,
            FocalLength35Millimeters = HasFocalLength35mm ? FocalLength35Millimeters : baseline.FocalLength35Millimeters,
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
            GpsLatitude              = HasGpsCoordinates ? GpsLatitude : baseline.GpsLatitude,
            GpsLongitude             = HasGpsCoordinates ? GpsLongitude : baseline.GpsLongitude,
            GpsAltitudeMeters        = baseline.GpsAltitudeMeters,
            GpsDirectionDegrees      = baseline.GpsDirectionDegrees,
            Orientation              = SampleMetadata?.Orientation ?? source.Orientation,
            SoftwareName             = baseline.SoftwareName,
            Artist                   = HasArtist ? Artist : baseline.Artist,
            Copyright                = baseline.Copyright,
            RawTags                  = source.RawTags,
            ReadError                = source.ReadError,
            Warnings                 = source.Warnings,
        };
    }
}
