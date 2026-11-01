using System.Globalization;
using System.Text.Json.Nodes;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class MetadataValueFormatTests {
    [Theory]
    [InlineData("NIKON CORPORATION", "Nikon")]
    [InlineData(" canon inc. ", "Canon")]
    [InlineData("SONY", "Sony")]
    [InlineData("LEICA CAMERA AG", "Leica")]
    [InlineData("Unknown Camera", "Unknown Camera")]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    public void Friendly_names_simplify_known_manufacturers_and_preserve_unknown_or_missing_values(
        string? make, string? expected) {
        Assert.Equal(expected, new MetadataFormatter().Format(MetadataFieldNames.CameraMake,
            new ImageMetadata { CameraMake = make }, valueFormat: "friendlyName"));
    }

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
    public void Decimal_exposures_and_whole_apertures_keep_one_decimal() {
        var formatter = new MetadataFormatter();
        var metadata = new ImageMetadata { Aperture = 4, ShutterSpeedSeconds = 2.5m };

        Assert.Equal("4.0", formatter.Format(MetadataFieldNames.ExposureAperture, metadata, valueFormat: "valueOnly"));
        Assert.Equal("2.5", formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata, valueFormat: "valueOnly"));
        Assert.Equal("f/4.0", formatter.Format(MetadataFieldNames.ExposureAperture, metadata));
        Assert.Equal("2.5s", formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata));
        Assert.Equal("F 8.0", formatter.Format(MetadataFieldNames.ExposureAperture,
            new ImageMetadata { Aperture = 8 }, valueFormat: MetadataValueFormats.LabelWithSpace));
    }

    [Theory]
    [InlineData(70.4, "70mm")]
    [InlineData(70.5, "71mm")]
    public void Focal_lengths_and_35mm_equivalents_round_to_whole_millimeters(double value, string expected) {
        var metadata = new ImageMetadata { FocalLengthMillimeters = value, FocalLength35Millimeters = value };
        var formatter = new MetadataFormatter();

        Assert.Equal(expected, formatter.Format(MetadataFieldNames.ExposureFocalLength, metadata));
        Assert.Equal(expected, formatter.Format(MetadataFieldNames.ExposureFocalLength35mm, metadata));
        Assert.Equal(value, metadata.FocalLengthMillimeters);
        Assert.Equal(value, metadata.FocalLength35Millimeters);
    }

    [Theory]
    [InlineData(null, "f/8.0", "f/2.9")]
    [InlineData(MetadataValueFormats.ValueOnly, "8.0", "2.9")]
    [InlineData(MetadataValueFormats.LabelWithSpace, "F 8.0", "F 2.9")]
    public void Aperture_has_one_decimal_in_every_supported_style(
        string? valueFormat, string wholeExpected, string fractionalExpected) {
        var formatter = new MetadataFormatter();

        Assert.Equal(wholeExpected, formatter.Format(MetadataFieldNames.ExposureAperture,
            new ImageMetadata { Aperture = 8 }, valueFormat: valueFormat));
        Assert.Equal(fractionalExpected, formatter.Format(MetadataFieldNames.ExposureAperture,
            new ImageMetadata { Aperture = 2.85 }, valueFormat: valueFormat));
    }

    [Theory]
    [InlineData("0.01", "1/100")]
    [InlineData("0.00800001", "1/125")]
    [InlineData("0.0083", "1/120")]
    [InlineData("0.3", "0.3")]
    [InlineData("0.4", "0.4")]
    [InlineData("0.8", "0.8")]
    [InlineData("1", "1")]
    [InlineData("1.25", "1.3")]
    [InlineData("2", "2")]
    [InlineData("2.04", "2.0")]
    [InlineData("2.5", "2.5")]
    [InlineData("2.55", "2.6")]
    public void Shutter_keeps_fractional_form_or_formats_decimal_seconds_to_one_place(
        string seconds, string expected) {
        var value = decimal.Parse(seconds, CultureInfo.InvariantCulture);
        var metadata = new ImageMetadata { ShutterSpeedSeconds = value };
        var formatter = new MetadataFormatter();

        Assert.Equal(expected, formatter.Format(MetadataFieldNames.ExposureShutterSpeed,
            metadata, valueFormat: MetadataValueFormats.ValueOnly));
        Assert.Equal($"{expected}s", formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata));
        Assert.Equal(value, metadata.ShutterSpeedSeconds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Missing_or_invalid_lengths_and_apertures_do_not_become_numeric_text(double? value) {
        var metadata = new ImageMetadata {
            FocalLengthMillimeters = value, FocalLength35Millimeters = value, Aperture = value,
        };
        var formatter = new MetadataFormatter();

        Assert.Null(formatter.Format(MetadataFieldNames.ExposureFocalLength, metadata));
        Assert.Null(formatter.Format(MetadataFieldNames.ExposureFocalLength35mm, metadata));
        foreach (var valueFormat in new string?[] { null, MetadataValueFormats.ValueOnly, MetadataValueFormats.LabelWithSpace }) {
            Assert.Null(formatter.Format(MetadataFieldNames.ExposureAperture, metadata, valueFormat: valueFormat));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Missing_or_nonpositive_shutter_and_iso_remain_missing(int? value) {
        var metadata = new ImageMetadata { ShutterSpeedSeconds = value, Iso = value };
        var formatter = new MetadataFormatter();

        Assert.Null(formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata));
        Assert.Null(formatter.Format(MetadataFieldNames.ExposureShutterSpeed, metadata,
            valueFormat: MetadataValueFormats.ValueOnly));
        foreach (var valueFormat in new string?[] { null, MetadataValueFormats.ValueOnly, MetadataValueFormats.LabelWithSpace }) {
            Assert.Null(formatter.Format(MetadataFieldNames.ExposureIso, metadata, valueFormat: valueFormat));
        }
    }

    [Fact]
    public void Numeric_rounding_preserves_template_labels_affixes_and_invariant_decimal_points() {
        var previousCulture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var content = new TextContent { Separator = string.Empty, Segments = [
                new MetadataField { Source = MetadataFieldNames.ExposureFocalLength, Prefix = "[", Suffix = "]" },
                new MetadataField { Source = MetadataFieldNames.ExposureAperture,
                    ValueFormat = MetadataValueFormats.ValueOnly, Prefix = " F ", Suffix = ";" },
                new MetadataField { Source = MetadataFieldNames.ExposureShutterSpeed,
                    ValueFormat = MetadataValueFormats.ValueOnly, Prefix = " ", Suffix = " sec;" },
                new MetadataField { Source = MetadataFieldNames.ExposureIso,
                    ValueFormat = MetadataValueFormats.LabelWithSpace, Prefix = " ", Suffix = "." },
            ] };
            var metadata = new ImageMetadata { FocalLengthMillimeters = 69.5, Aperture = 8, ShutterSpeedSeconds = 0.01m, Iso = 50 };

            Assert.Equal("[70mm] F 8.0; 1/100 sec; ISO 50.",
                new MetadataTextResolver().Resolve(content, metadata, new MetadataDefaults()).Text);
        } finally {
            CultureInfo.CurrentCulture = previousCulture;
        }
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
    [InlineData("camera.model", "friendlyName")]
    [InlineData("exposure.iso", "friendlyName")]
    [InlineData("camera.make", "stylized")]
    [InlineData("lens.model", "stylized")]
    [InlineData("exposure.iso", "stylized")]
    public void Unsupported_value_formats_are_rejected_by_both_validator_and_runtime(string source, string valueFormat) {
        var serializer = new TemplateJsonSerializer();
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json")))!;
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
