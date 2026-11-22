using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ExifToolMetadataMapperTests
{
    [Fact]
    public void Map_normalizes_equivalent_direct_sources()
    {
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
    public void Map_respects_direct_source_priority_and_unique_camera_model_fallback()
    {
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
    public void Map_ignores_disallowed_composite_and_processing_sources()
    {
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
    public void Map_resolves_iso_only_from_the_direct_or_sensitivity_selected_source()
    {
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
    public void Map_preserves_typed_v2_values_until_formatting()
    {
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

    [Fact]
    public void Map_uses_source_priority_and_first_valid_duplicate_but_keeps_the_last_raw_value()
    {
        var metadata = Map("""
                           {
                             "XMP-tiff:Make": "Fallback",
                             "IFD0:Make": " ",
                             "IFD0:Make": true,
                             "IFD0:Make": "First primary",
                             "IFD0:Make": "Last primary",
                             "XMP-exif:SubSecTimeOriginal": "fallback",
                             "ExifIFD:SubSecTimeOriginal": " ",
                             "ExifIFD:SubSecTimeOriginal": 7.42e2,
                             "ExifIFD:SubSecTimeOriginal": false
                           }
                           """);

        Assert.Equal("First primary", metadata.CameraMake);
        Assert.Equal("Last primary", metadata.RawTags["IFD0:Make"]);
        Assert.Equal("7.42e2", metadata.SubSecTimeOriginal);
        Assert.Equal("False", metadata.RawTags["ExifIFD:SubSecTimeOriginal"]);
    }

    [Fact]
    public void Map_preserves_numeric_source_priority_and_first_valid_duplicate()
    {
        var metadata = Map("""
                           {
                             "XMP-exif:FocalLength": 85,
                             "ExifIFD:FocalLength": "invalid",
                             "ExifIFD:FocalLength": 35,
                             "ExifIFD:FocalLength": 50,
                             "XMP-exif:ExposureMode": 2,
                             "ExifIFD:ExposureMode": {},
                             "ExifIFD:ExposureMode": 1,
                             "ExifIFD:ExposureMode": 3,
                             "XMP-exif:ExposureTime": 0.5,
                             "ExifIFD:ExposureTime": -1,
                             "ExifIFD:ExposureTime": 0.01,
                             "ExifIFD:ExposureTime": 0.02
                           }
                           """);

        Assert.Equal(35d, metadata.FocalLengthMillimeters);
        Assert.Equal(1, metadata.ExposureMode);
        Assert.Equal(0.01m, metadata.ShutterSpeedSeconds);
        Assert.Equal("50", metadata.RawTags["ExifIFD:FocalLength"]);
        Assert.Equal("3", metadata.RawTags["ExifIFD:ExposureMode"]);
        Assert.Equal("0.02", metadata.RawTags["ExifIFD:ExposureTime"]);
    }

    [Theory]
    [InlineData("742", "742")]
    [InlineData("7.42e2", "7.42e2")]
    [InlineData("true", "True")]
    [InlineData("false", "False")]
    public void Map_accepts_raw_subseconds_without_coercing_regular_text_fields(
        string jsonValue,
        string expectedRawText)
    {
        var metadata = Map($$"""
                             {
                               "IFD0:Make": {{jsonValue}},
                               "XMP-tiff:Make": "Fallback",
                               "IFD0:Software": {{jsonValue}},
                               "ExifIFD:SubSecTimeOriginal": {{jsonValue}},
                               "XMP-exif:SubSecTimeOriginal": "fallback"
                             }
                             """);

        Assert.Equal("Fallback", metadata.CameraMake);
        Assert.Null(metadata.SoftwareName);
        Assert.Equal(expectedRawText, metadata.SubSecTimeOriginal);
        Assert.Equal(expectedRawText, metadata.RawTags["IFD0:Make"]);
        Assert.Equal(expectedRawText, metadata.RawTags["IFD0:Software"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("\"   \"")]
    public void Map_skips_unusable_primary_text_and_raw_values(string jsonValue)
    {
        var metadata = Map($$"""
                             {
                               "IFD0:Make": {{jsonValue}},
                               "XMP-tiff:Make": "Fallback",
                               "ExifIFD:SubSecTimeOriginal": {{jsonValue}},
                               "XMP-exif:SubSecTimeOriginal": "008"
                             }
                             """);

        Assert.Equal("Fallback", metadata.CameraMake);
        Assert.Equal("008", metadata.SubSecTimeOriginal);
    }

    [Fact]
    public void Map_preserves_whitespace_in_nonblank_text_and_raw_values()
    {
        var metadata = Map("""
                           {
                             "IFD0:Make": "  NIKON  ",
                             "ExifIFD:SubSecTimeOriginal": " 00742 "
                           }
                           """);

        Assert.Equal("  NIKON  ", metadata.CameraMake);
        Assert.Equal(" 00742 ", metadata.SubSecTimeOriginal);
        Assert.Equal("  NIKON  ", metadata.RawTags["IFD0:Make"]);
        Assert.Equal(" 00742 ", metadata.RawTags["ExifIFD:SubSecTimeOriginal"]);
    }

    [Fact]
    public void Map_enumerates_tags_and_warnings_once_and_preserves_filtered_snapshots()
    {
        using var document = JsonDocument.Parse("""
                                                {
                                                  "IFD0:Make": "NIKON",
                                                  "": "ignored",
                                                  "   ": "ignored",
                                                  "IFD0:Software": null
                                                }
                                                """);
        var tags = new SingleUseEnumerable<KeyValuePair<string, JsonElement>>(document.RootElement
            .EnumerateObject()
            .Select(static property => new KeyValuePair<string, JsonElement>(property.Name, property.Value)));
        var warningValues = new List<string>
        {
            "",
            " ",
            "first",
            "first",
            "second"
        };
        var warnings = new SingleUseEnumerable<string>(warningValues);

        var metadata = ExifToolMetadataMapper.Map(tags, warnings);
        warningValues[2] = "changed";

        Assert.Equal(1, tags.EnumerationCount);
        Assert.Equal(1, warnings.EnumerationCount);
        Assert.Equal("NIKON", metadata.CameraMake);
        Assert.Equal(new[] { "IFD0:Make" }, metadata.RawTags.Keys);
        Assert.Equal(new[] { "first", "first", "second" }, metadata.Warnings);
    }

    [Theory]
    [InlineData("SourceFile")]
    [InlineData("System:FileName")]
    public void Map_validates_json_paths_before_enumerating_warnings(string mismatchedKey)
    {
        var expectedPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "photo 空格 #1.png"));
        var record = new Dictionary<string, string>
        {
            ["SourceFile"] = expectedPath.Replace('\\', '/'), ["System:FileName"] = Path.GetFileName(expectedPath),
        };
        record[mismatchedKey] = "wrong path or name";
        var warnings = new SingleUseEnumerable<string>(["warning"]);

        var exception = Assert.Throws<InvalidDataException>(() => ExifToolMetadataMapper.Map(
            JsonSerializer.Serialize(new[] { record }),
            expectedPath,
            warnings));

        Assert.Contains(mismatchedKey == "SourceFile" ? "SourceFile" : "FileName", exception.Message);
        Assert.Equal(0, warnings.EnumerationCount);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("[{}, {}]")]
    public void Map_rejects_invalid_json_record_shapes_before_enumerating_warnings(string json)
    {
        var expectedPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "photo.png"));
        var warnings     = new SingleUseEnumerable<string>(["warning"]);

        Assert.Throws<InvalidDataException>(() => ExifToolMetadataMapper.Map(json, expectedPath, warnings));
        Assert.Equal(0, warnings.EnumerationCount);
    }

    [Fact]
    public void Map_json_preserves_duplicate_values_and_enumerates_warnings_once()
    {
        var expectedPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "photo 空格 #1.png"));
        var json = $$"""
                     [{
                       "SourceFile": {{JsonSerializer.Serialize(expectedPath.Replace('\\', '/'))}},
                       "System:FileName": {{JsonSerializer.Serialize(Path.GetFileName(expectedPath))}},
                       "IFD0:Make": " First ",
                       "IFD0:Make": "Last",
                       "ExifIFD:SubSecTimeOriginal": 742,
                       "": "ignored"
                     }]
                     """;
        var warnings = new SingleUseEnumerable<string>(["", " ", "warning"]);

        var metadata = ExifToolMetadataMapper.Map(json, expectedPath, warnings);

        Assert.Equal(" First ", metadata.CameraMake);
        Assert.Equal("Last", metadata.RawTags["IFD0:Make"]);
        Assert.Equal("742", metadata.SubSecTimeOriginal);
        Assert.False(metadata.RawTags.ContainsKey(""));
        Assert.Equal(new[] { "warning" }, metadata.Warnings);
        Assert.Equal(1, warnings.EnumerationCount);
    }

    private sealed class SingleUseEnumerable<T>(IEnumerable<T> values) : IEnumerable<T>
    {
        public int EnumerationCount
        {
            get;
            private set;
        }

        public IEnumerator<T> GetEnumerator()
        {
            if (++EnumerationCount != 1)
            {
                throw new InvalidOperationException("The input was enumerated more than once.");
            }

            return values.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static ImageMetadata Map(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ExifToolMetadataMapper.Map(document.RootElement
            .EnumerateObject()
            .Select(static property => new KeyValuePair<string, JsonElement>(property.Name, property.Value)));
    }
}
