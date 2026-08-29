using Watermark.App.Models.Images;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Rendering;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class MetadataTextResolverTests {
    private readonly MetadataTextResolver _resolver = new();

    [Fact]
    public void Resolve_joins_only_visible_metadata_without_dangling_separators() {
        var content = new TextContent {
            Separator = " · ",
            Segments = [
                new MetadataField {
                    Source = "lens.model",
                    Priority = 300,
                },
                new MetadataField {
                    Source = "exposure.aperture",
                    Priority = 200,
                },
                new MetadataField {
                    Source = "exposure.iso",
                    Priority = 100,
                },
            ],
        };
        var metadata = new ImageMetadata {
            Aperture = 2.8,
            Iso = 400,
        };

        var result = _resolver.Resolve(content, metadata, new MetadataDefaults());

        Assert.Equal("f/2.8 · ISO400", result.Text);
        Assert.Equal(2, result.Segments.Count);
        Assert.Equal(200, result.Segments[0].Priority);
        Assert.Equal(100, result.Segments[1].Priority);
    }

    [Fact]
    public void Resolve_uses_field_fallback_and_applies_prefix_and_suffix() {
        var content = new TextContent {
            Segments = [
                new MetadataField {
                    Source = "camera.model",
                    OnMissing = MissingMetadataBehavior.Fallback,
                    Fallback = "Unknown",
                    Prefix = "Camera: ",
                    Suffix = ".",
                },
            ],
        };

        var result = _resolver.Resolve(content, new ImageMetadata(), new MetadataDefaults());

        Assert.Equal("Camera: Unknown.", result.Text);
    }

    [Fact]
    public void Resolve_formats_typed_capture_time() {
        var content = new TextContent {
            Segments = [
                new MetadataField {
                    Source = "capture.dateTimeOriginal",
                    DateFormat = "yyyy-MM-dd HH:mm",
                },
            ],
        };
        var metadata = new ImageMetadata {
            DateTimeOriginal = new DateTime(2026, 8, 11, 9, 30, 15, DateTimeKind.Unspecified),
        };

        var result = _resolver.Resolve(content, metadata, new MetadataDefaults());

        Assert.Equal("2026-08-11 09:30", result.Text);
    }

    [Fact]
    public void Resolve_formats_v2_typed_values_and_hides_unknown_enum_values() {
        var content = new TextContent {
            Separator = " · ",
            Segments = [
                new MetadataField { Source = "exposure.focalLength" },
                new MetadataField { Source = "exposure.aperture" },
                new MetadataField { Source = "exposure.shutterSpeed" },
                new MetadataField { Source = "exposure.compensation" },
                new MetadataField { Source = "color.whiteBalance" },
                new MetadataField { Source = "image.orientation" },
                new MetadataField { Source = "exposure.program" },
            ],
        };
        var metadata = new ImageMetadata {
            FocalLengthMillimeters = 70,
            Aperture = 2.8,
            ShutterSpeedSeconds = 1m / 160m,
            ExposureCompensation = 2d / 3d,
            WhiteBalance = 0,
            Orientation = 1,
            ExposureProgram = 99,
        };

        var result = _resolver.Resolve(content, metadata, new MetadataDefaults());

        Assert.Equal(
            "70mm · f/2.8 · 1/160s · +0.7 EV · Auto · Horizontal (normal)",
            result.Text);
    }

    [Fact]
    public void Resolve_returns_empty_content_when_all_segments_are_hidden() {
        var content = new TextContent {
            Segments = [
                new MetadataField {
                    Source = "camera.model",
                },
            ],
        };

        var result = _resolver.Resolve(content, new ImageMetadata(), new MetadataDefaults {
            OnMissing = MissingMetadataBehavior.Hide,
        });

        Assert.True(result.IsEmpty);
        Assert.Equal(string.Empty, result.Text);
    }
}
