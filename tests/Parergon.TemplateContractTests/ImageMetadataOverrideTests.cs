using Parergon.App.Models.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageMetadataOverrideTests
{
    [Fact]
    public void Applying_a_patch_preserves_every_unedited_source_field()
    {
        var      tags     = new Dictionary<string, string> { ["Exif:ColorSpace"] = "1" };
        string[] warnings = ["source warning"];
        var source = new ImageMetadata
        {
            CameraMake               = "SONY",
            CameraModel              = "ILCE-7M4",
            LensMake                 = "SIGMA",
            LensModel                = "24-70mm",
            FocalLengthMillimeters   = 70,
            FocalLength35Millimeters = 70,
            Aperture                 = 2.8,
            ShutterSpeedSeconds      = 0.02m,
            Iso                      = 200,
            ExposureCompensation     = -0.3,
            ExposureMode             = 1,
            ExposureProgram          = 3,
            MeteringMode             = 5,
            Flash                    = 0,
            WhiteBalance             = 1,
            ColorSpace               = 1,
            DateTimeOriginal         = new DateTime(2026, 5, 2, 19, 17, 17),
            OffsetTimeOriginal       = "+08:00",
            SubSecTimeOriginal       = "1234",
            GpsLatitude              = 31.2,
            GpsLongitude             = 121.5,
            GpsAltitudeMeters        = 3.2,
            GpsDirectionDegrees      = 90,
            Orientation              = 6,
            SoftwareName             = "Editor",
            Artist                   = "Owner",
            Copyright                = "Copyright",
            RawTags                  = tags,
            Warnings                 = warnings,
        };
        var patch = new ImageMetadataOverride { HasIso = true, Iso = 400 };

        var effective = patch.ApplyTo(source);

        foreach (var property in typeof(ImageMetadata).GetProperties())
        {
            Assert.Equal(property.Name == nameof(ImageMetadata.Iso) ? 400 : property.GetValue(source),
                property.GetValue(effective));
        }

        Assert.Same(tags, effective.RawTags);
        Assert.Same(warnings, effective.Warnings);
        Assert.Equal(200, source.Iso);
    }

    [Fact]
    public void Merge_retains_prior_changes_and_supports_explicit_null_replacements()
    {
        var first = new ImageMetadataOverride { HasLens = true, LensModel = "New lens", HasIso = true, Iso = 400 };
        var second =
            new ImageMetadataOverride { HasCamera = true, CameraModel = "New camera", HasIso = true, Iso = null };

        var merged = first.Merge(second);

        Assert.True(merged.HasLens);
        Assert.Equal("New lens", merged.LensModel);
        Assert.True(merged.HasCamera);
        Assert.Equal("New camera", merged.CameraModel);
        Assert.True(merged.HasIso);
        Assert.Null(merged.Iso);
        Assert.False(merged.HasFocalLength);
        Assert.Equal(400, first.Iso);
        Assert.False(first.IsEmpty);
        Assert.True(new ImageMetadataOverride().IsEmpty);
        Assert.Equal(first, first.Merge(new ImageMetadataOverride()));
    }

    [Fact]
    public void Extended_12_fields_merge_and_apply_independently_including_null_clears()
    {
        var source = new ImageMetadata
        {
            CameraMake               = "SONY",
            CameraModel              = "ILCE-7M4",
            LensMake                 = "SIGMA",
            LensModel                = "24-70mm",
            FocalLengthMillimeters   = 50,
            FocalLength35Millimeters = 75,
            Artist                   = "Original Author",
            GpsLatitude              = 30.5,
            GpsLongitude             = 104.0,
        };

        var patch1 = new ImageMetadataOverride
        {
            HasArtist                = true,
            Artist                   = "New Author",
            HasFocalLength35mm       = true,
            FocalLength35Millimeters = 50,
            HasCameraMake            = true,
            CameraMake               = "LEICA",
        };
        var patch2 = new ImageMetadataOverride
        {
            HasGpsCoordinates = true,
            GpsLatitude       = null,
            GpsLongitude      = null,
            HasLensModel      = true,
            LensModel         = "35mm F1.4",
        };

        var merged    = patch1.Merge(patch2);
        var effective = merged.ApplyTo(source);

        Assert.Equal("New Author", effective.Artist);
        Assert.Null(effective.GpsLatitude);
        Assert.Null(effective.GpsLongitude);
        Assert.Equal("LEICA", effective.CameraMake);
        Assert.Equal("ILCE-7M4", effective.CameraModel);
        Assert.Equal("SIGMA", effective.LensMake);
        Assert.Equal("35mm F1.4", effective.LensModel);
        Assert.Equal(50, effective.FocalLengthMillimeters);
        Assert.Equal(50, effective.FocalLength35Millimeters);
    }
}
