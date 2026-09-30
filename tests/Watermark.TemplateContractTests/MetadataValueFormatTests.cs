using System.Text.Json.Nodes;
using Watermark.App.Models.Images;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Rendering;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class MetadataValueFormatTests {
    [Theory]
    [InlineData(MetadataFieldNames.ExposureAperture, "2.8", "f/2.8")]
    [InlineData(MetadataFieldNames.ExposureShutterSpeed, "1/125", "1/125s")]
    [InlineData(MetadataFieldNames.ExposureIso, "400", "ISO400")]
    public void Value_only_removes_the_label_while_default_formatting_stays_unchanged(
        string source, string bareValue, string defaultValue) {
        var metadata = new ImageMetadata { Aperture = 2.8, ShutterSpeedSeconds = 1m / 125m, Iso = 400 };
        var formatter = new MetadataFormatter();

        Assert.Equal(bareValue, formatter.Format(source, metadata, valueFormat: "valueOnly"));
        Assert.Equal(defaultValue, formatter.Format(source, metadata));
    }

    [Fact]
    public void Long_exposures_and_whole_apertures_are_bare_numeric_values() {
        var formatter = new MetadataFormatter();
        var metadata = new ImageMetadata { Aperture = 4, ShutterSpeedSeconds = 2.5m };

        Assert.Equal("4", formatter.Format(MetadataFieldNames.ExposureAperture, metadata, valueFormat: "valueOnly"));
        Assert.Equal("2.5", formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata, valueFormat: "valueOnly"));
        Assert.Equal("f/4.0", formatter.Format(MetadataFieldNames.ExposureAperture, metadata));
        Assert.Equal("2.5s", formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata));
    }

    [Theory]
    [InlineData("exposure.aperture")]
    [InlineData("exposure.shutterSpeed")]
    [InlineData("exposure.iso")]
    public void Missing_value_keeps_hide_or_fallback_and_explicit_affixes(string source) {
        var resolver = new MetadataTextResolver();
        var content = new TextContent { Segments = [new MetadataField {
            Source = source, ValueFormat = "valueOnly", Prefix = "[", Suffix = "]",
            OnMissing = MissingMetadataBehavior.Fallback, Fallback = "Unknown",
        }] };

        Assert.Equal("[Unknown]", resolver.Resolve(content, new ImageMetadata(), new MetadataDefaults()).Text);
        Assert.Equal(string.Empty, resolver.Resolve(new TextContent { Segments = [new MetadataField {
            Source = source, ValueFormat = "valueOnly",
        }] }, new ImageMetadata(), new MetadataDefaults()).Text);
    }

    [Theory]
    [InlineData("camera.model", "valueOnly")]
    [InlineData("exposure.aperture", "raw")]
    [InlineData("exposure.iso", "")]
    public void Unsupported_value_formats_are_rejected_by_both_validator_and_runtime(string source, string valueFormat) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "classic_camera", "template.json")))!;
        var segment = root["infoBars"]![0]!["items"]![0]!["content"]!["segments"]![0]!;
        segment["source"] = source;
        segment["valueFormat"] = valueFormat;
        var template = serializer.Deserialize(root.ToJsonString());

        Assert.Contains(new WatermarkTemplateValidator().Validate(template),
            error => error.Path.EndsWith(".valueFormat", StringComparison.Ordinal));
        Assert.Throws<ArgumentException>(() => new MetadataFormatter().Format(source, new ImageMetadata(), valueFormat: valueFormat));
    }

    [Fact]
    public void Clone_comparison_and_runtime_merging_preserve_value_format() {
        var content = new TextContent { Segments = [new MetadataField {
            Source = MetadataFieldNames.ExposureIso, ValueFormat = "valueOnly", Priority = 1,
        }] };
        var clone = TextContentUtilities.Clone(content);
        var defaultContent = new TextContent { Segments = [new MetadataField {
            Source = MetadataFieldNames.ExposureIso, Priority = 1,
        }] };
        var merged = TextContentOverrideMerger.Merge(defaultContent, content);

        Assert.True(TextContentUtilities.AreEqual(content, clone));
        Assert.True(TextContentUtilities.AreTokensEqual(content, clone));
        Assert.False(TextContentUtilities.AreEqual(content, defaultContent));
        Assert.False(TextContentUtilities.AreTokensEqual(content, defaultContent));
        Assert.Equal("valueOnly", Assert.IsType<MetadataField>(clone.Segments[0]).ValueFormat);
        Assert.Equal("400", new MetadataTextResolver().Resolve(merged,
            new ImageMetadata { Iso = 400 }, new MetadataDefaults()).Text);
    }
}
