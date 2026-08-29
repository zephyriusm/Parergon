using System.Text.Json;
using Watermark.App.Models.Images;
using Watermark.App.Services.Images;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class ExifToolMetadataMapperTests {
    [Fact]
    public void Map_normalizes_equivalent_direct_sources() {
        Assert.Equal("NIKON", Map("""{ "IFD0:Make": "NIKON" }""").CameraMake);
        Assert.Equal("SONY", Map("""{ "XMP-tiff:Make": "SONY" }""").CameraMake);
        Assert.Equal(
            "NIKKOR Z 50mm f/1.8 S",
            Map("""{ "ExifIFD:LensModel": "NIKKOR Z 50mm f/1.8 S" }""").LensModel);
        Assert.Equal(
            "24-70mm F2.8 DG DN",
            Map("""{ "XMP-exifEX:LensModel": "24-70mm F2.8 DG DN" }""").LensModel);
    }

    [Fact]
    public void Map_respects_direct_source_priority_and_unique_camera_model_fallback() {
        var preferred = Map("""
            {
              "IFD0:Model": "NIKON Z 30",
              "ExifIFD:UniqueCameraModel": "Fallback Camera"
            }
            """);
        var fallback = Map("""{ "ExifIFD:UniqueCameraModel": "DJI AC003 OsmoAction4" }""");

        Assert.Equal("NIKON Z 30", preferred.CameraModel);
        Assert.Equal("DJI AC003 OsmoAction4", fallback.CameraModel);
        Assert.Null(fallback.CameraMake);
    }

    [Fact]
    public void Map_ignores_disallowed_composite_and_processing_sources() {
        var metadata = Map("""
            {
              "Composite:LensID": "12345",
              "Composite:FocalLength35efl": "105 mm",
              "XMP-crs:WhiteBalance": "Daylight",
              "Composite:Flash": 16,
              "ExifIFD:ApertureValue": 3.0,
              "ExifIFD:CreateDate": "2026:05:02 19:17:17"
            }
            """);

        Assert.Null(metadata.LensModel);
        Assert.Null(metadata.FocalLength35Millimeters);
        Assert.Null(metadata.WhiteBalance);
        Assert.Null(metadata.Flash);
        Assert.Null(metadata.Aperture);
        Assert.Null(metadata.DateTimeOriginal);
    }

    [Fact]
    public void Map_resolves_iso_only_from_the_direct_or_sensitivity_selected_source() {
        Assert.Equal(320, Map("""
            { "ExifIFD:ISO": 320, "ExifIFD:SensitivityType": 3, "ExifIFD:ISOSpeed": 640 }
            """).Iso);
        Assert.Equal(640, Map("""
            { "ExifIFD:SensitivityType": 3, "ExifIFD:ISOSpeed": 640 }
            """).Iso);
        Assert.Equal(320, Map("""
            { "ExifIFD:SensitivityType": 2, "ExifIFD:RecommendedExposureIndex": 320 }
            """).Iso);
        Assert.Equal(100, Map("""
            { "ExifIFD:SensitivityType": 1, "ExifIFD:StandardOutputSensitivity": 100 }
            """).Iso);
        Assert.Null(Map("""{ "ExifIFD:SensitivityType": 3 }""").Iso);
        Assert.Null(Map("""
            { "ExifIFD:SensitivityType": 4, "ExifIFD:ISOSpeed": 400, "ExifIFD:RecommendedExposureIndex": 200 }
            """).Iso);
    }

    [Fact]
    public void Map_preserves_typed_v2_values_until_formatting() {
        var metadata = Map("""
            {
              "ExifIFD:FocalLength": 70,
              "ExifIFD:FocalLengthIn35mmFormat": 105,
              "ExifIFD:FNumber": 2.8,
              "ExifIFD:ExposureTime": 0.00625,
              "ExifIFD:ExposureCompensation": -1,
              "ExifIFD:ExposureMode": 1,
              "ExifIFD:ExposureProgram": 3,
              "ExifIFD:MeteringMode": 5,
              "ExifIFD:Flash": 16,
              "ExifIFD:WhiteBalance": 0,
              "ExifIFD:ColorSpace": 1,
              "ExifIFD:DateTimeOriginal": "2026:05:02 19:17:17.742+08:00",
              "ExifIFD:OffsetTimeOriginal": "+08:00",
              "ExifIFD:SubSecTimeOriginal": 742,
              "GPS:GPSLatitude": 31.2304,
              "GPS:GPSLongitude": 121.4737,
              "GPS:GPSAltitude": 4.5,
              "GPS:GPSImgDirection": 180,
              "IFD0:Orientation": 1,
              "IFD0:Software": "RimLume Test",
              "IFD0:Artist": "Alice",
              "IFD0:Copyright": "Copyright Alice"
            }
            """);

        Assert.Equal(70d, metadata.FocalLengthMillimeters);
        Assert.Equal(105d, metadata.FocalLength35Millimeters);
        Assert.Equal(2.8d, metadata.Aperture);
        Assert.Equal(0.00625m, metadata.ShutterSpeedSeconds);
        Assert.Equal(-1d, metadata.ExposureCompensation);
        Assert.Equal(1, metadata.ExposureMode);
        Assert.Equal(3, metadata.ExposureProgram);
        Assert.Equal(5, metadata.MeteringMode);
        Assert.Equal(16, metadata.Flash);
        Assert.Equal(0, metadata.WhiteBalance);
        Assert.Equal(1, metadata.ColorSpace);
        Assert.Equal(
            new DateTime(2026, 5, 2, 19, 17, 17, DateTimeKind.Unspecified).AddMilliseconds(742),
            metadata.DateTimeOriginal);
        Assert.Equal("+08:00", metadata.OffsetTimeOriginal);
        Assert.Equal("742", metadata.SubSecTimeOriginal);
        Assert.Equal(31.2304d, metadata.GpsLatitude);
        Assert.Equal(121.4737d, metadata.GpsLongitude);
        Assert.Equal(4.5d, metadata.GpsAltitudeMeters);
        Assert.Equal(180d, metadata.GpsDirectionDegrees);
        Assert.Equal(1, metadata.Orientation);
        Assert.Equal("RimLume Test", metadata.SoftwareName);
        Assert.Equal("Alice", metadata.Artist);
        Assert.Equal("Copyright Alice", metadata.Copyright);
    }

    private static ImageMetadata Map(string json) {
        using var document = JsonDocument.Parse(json);
        return ExifToolMetadataMapper.Map(document.RootElement
            .EnumerateObject()
            .Select(static property => new KeyValuePair<string, JsonElement>(property.Name, property.Value)));
    }
}
