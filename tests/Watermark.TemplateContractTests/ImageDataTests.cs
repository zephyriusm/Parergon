using Watermark.App.Models.Images;
using Watermark.App.Models.Rendering;
using Watermark.App.Services.Images;
using Watermark.App.ViewModels;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class ImageDataTests {
    private readonly ImageColorProfileResolver _colorProfileResolver = new();

    [Fact]
    public void Formatter_builds_the_fixed_six_rows_and_exact_clipboard_text() {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata = new ImageMetadata {
            CameraMake = "SONY",
            CameraModel = "ILCE-7RM5",
            LensModel = "FE 24-70mm F2.8 GM II",
            FocalLengthMillimeters = 70d,
            Aperture = 8d,
            ShutterSpeedSeconds = 0.01m,
            Iso = 50,
            DateTimeOriginal = new DateTime(2026, 8, 23, 1, 23, 54),
        };
        var image = CreateImage(
            ImageFileFormat.Png,
            7008,
            4672,
            metadata,
            new EmbeddedIccProfile([1], "Display P3", "RGB "));

        var presentation = formatter.Format("_DSC9219.png", image);

        Assert.Equal("_DSC9219.png", presentation.FileName);
        Assert.Equal([
            new ImageDataField("Image", "7008 × 4672 · PNG"),
            new ImageDataField("Lens", "FE 24-70mm F2.8 GM II"),
            new ImageDataField("Camera", "Sony ILCE-7RM5"),
            new ImageDataField(
                "Shooting",
                "70mm · f/8 · 1/100s · ISO 50",
                "70mm · f/8",
                "1/100s · ISO 50"),
            new ImageDataField("Captured", "2026-08-23 01:23:54"),
            new ImageDataField("ICC Profile", "Display P3"),
        ], presentation.Fields);

        var expectedClipboardText = string.Join(Environment.NewLine, [
            "Image Data    _DSC9219.png",
            string.Empty,
            "Image        7008 × 4672 · PNG",
            "Lens         FE 24-70mm F2.8 GM II",
            "Camera       Sony ILCE-7RM5",
            "Shooting     70mm · f/8 · 1/100s · ISO 50",
            "Captured     2026-08-23 01:23:54",
            "ICC Profile  Display P3",
        ]);
        Assert.Equal(expectedClipboardText, presentation.ClipboardText);
        var shooting = GetField(presentation, "Shooting");
        Assert.Equal("70mm · f/8", shooting.PrimaryValue);
        Assert.Equal("1/100s · ISO 50", shooting.SecondaryValue);
        Assert.DoesNotContain('\n', shooting.Value);
    }

    [Fact]
    public void Formatter_omits_missing_shooting_parts_and_uses_em_dash_for_empty_values() {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata = new ImageMetadata {
            FocalLengthMillimeters = 35d,
            Iso = 200,
        };

        var presentation = formatter.Format(
            "partial.jpg",
            CreateImage(ImageFileFormat.Jpeg, 1200, 800, metadata));

        Assert.Equal("—", GetValue(presentation, "Lens"));
        Assert.Equal("—", GetValue(presentation, "Camera"));
        Assert.Equal("35mm · ISO 200", GetValue(presentation, "Shooting"));
        var shooting = GetField(presentation, "Shooting");
        Assert.Equal("35mm", shooting.PrimaryValue);
        Assert.Equal("ISO 200", shooting.SecondaryValue);
        Assert.Equal("—", GetValue(presentation, "Captured"));
        Assert.Equal("—", GetValue(presentation, "ICC Profile"));
    }

    [Fact]
    public void Formatter_de_duplicates_and_normalizes_a_camera_make_already_in_the_model() {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata = new ImageMetadata {
            CameraMake = "NIKON CORPORATION",
            CameraModel = "NIKON Z 30",
        };

        var presentation = formatter.Format(
            "nikon.jpg",
            CreateImage(ImageFileFormat.Jpeg, 2, 1, metadata));

        Assert.Equal("Nikon Z 30", GetValue(presentation, "Camera"));
    }

    [Theory]
    [InlineData("sRGB IEC61966-2.1", "sRGB")]
    [InlineData("Display P3 D65", "Display P3")]
    [InlineData("Adobe RGB (1998)", "Adobe RGB")]
    [InlineData("ProPhoto RGB", "ProPhoto RGB")]
    [InlineData("ITU-R BT.2020", "Rec.2020")]
    public void Color_profile_resolver_normalizes_common_embedded_profile_names(
        string description,
        string expected) {
        var profile = new EmbeddedIccProfile([1], description, "RGB ");

        var result = _colorProfileResolver.Resolve(profile, new ImageMetadata());

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Color_profile_resolver_preserves_an_unknown_embedded_profile_description() {
        var profile = new EmbeddedIccProfile([1], "Studio Working Space", "RGB ");

        var result = _colorProfileResolver.Resolve(profile, new ImageMetadata { ColorSpace = 1 });

        Assert.Equal("Studio Working Space", result);
    }

    [Theory]
    [InlineData("R98", "sRGB")]
    [InlineData("R03", "Adobe RGB")]
    public void Color_profile_resolver_uses_exif_interoperability_as_a_fallback(
        string interoperabilityIndex,
        string expected) {
        var metadata = new ImageMetadata {
            RawTags = new Dictionary<string, string> {
                ["InteropIFD:InteropIndex"] = interoperabilityIndex,
            },
        };

        Assert.Equal(expected, _colorProfileResolver.Resolve(null, metadata));
    }

    [Fact]
    public void View_model_replaces_rows_with_compact_empty_and_loading_states() {
        var viewModel = new ImageDataViewModel();

        Assert.Equal("No image selected", viewModel.Placeholder);
        Assert.True(viewModel.IsPlaceholderVisible);
        Assert.False(viewModel.HasFileName);
        Assert.False(viewModel.CanCopy);

        viewModel.BeginLoading("photo.png");

        Assert.Equal("photo.png", viewModel.FileName);
        Assert.Equal("Loading…", viewModel.Placeholder);
        Assert.Empty(viewModel.Fields);

        viewModel.SetPresentation(new ImageDataPresentation(
            "photo.png",
            [new ImageDataField("Image", "2 × 1 · PNG")],
            "copied text"));

        Assert.True(viewModel.HasFields);
        Assert.False(viewModel.IsPlaceholderVisible);
        Assert.True(viewModel.CanCopy);

        viewModel.Clear();

        Assert.Equal("No image selected", viewModel.Placeholder);
        Assert.False(viewModel.HasFileName);
        Assert.Empty(viewModel.Fields);
    }

    private static LoadedImage CreateImage(
        ImageFileFormat format,
        int width,
        int height,
        ImageMetadata metadata,
        EmbeddedIccProfile? profile = null) {
        return new LoadedImage(
            "source",
            format,
            new RasterImageSize(width, height),
            profile,
            metadata);
    }

    private static string GetValue(ImageDataPresentation presentation, string label) {
        return GetField(presentation, label).Value;
    }

    private static ImageDataField GetField(ImageDataPresentation presentation, string label) {
        return Assert.Single(presentation.Fields, field => field.Label == label);
    }
}
