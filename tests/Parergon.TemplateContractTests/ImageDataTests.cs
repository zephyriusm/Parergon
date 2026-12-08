using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shared;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageDataTests
{
    private readonly ImageColorProfileResolver _colorProfileResolver = new();

    [Fact]
    public void Formatter_builds_the_fixed_nine_rows_and_exact_clipboard_text()
    {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata = new ImageMetadata
        {
            CameraMake             = "SONY",
            CameraModel            = "ILCE-7RM5",
            LensModel              = "FE 24-70mm F2.8 GM II",
            FocalLengthMillimeters = 70d,
            Aperture               = 8d,
            ShutterSpeedSeconds    = 0.01m,
            Iso                    = 50,
            DateTimeOriginal       = new DateTime(2026, 8, 23, 1, 23, 54),
            Artist                 = "Chang He",
            GpsLatitude            = 30.5728d,
            GpsLongitude           = 104.0668d,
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
            new ImageDataField("File", "_DSC9219.png") { IsReadOnly = true },
            new ImageDataField("Image", "7008 × 4672 · PNG") { IsReadOnly = true },
            new ImageDataField("Lens", "FE 24-70mm F2.8 GM II"),
            new ImageDataField("Camera", "Sony ILCE-7RM5"),
            new ImageDataField(
                "Shooting",
                "70mm · f/8.0 · 1/100s · ISO 50",
                "70mm · f/8.0",
                "1/100s · ISO 50"),
            new ImageDataField("Captured", "2026-08-23 01:23:54") { WrapValue = true },
            new ImageDataField("Author", "Chang He"),
            new ImageDataField("GPS", "30.5728° N, 104.0668° E") { WrapValue = true },
            new ImageDataField("ICC Profile", "Display P3") { IsReadOnly = true },
        ], presentation.Fields);

        var expectedClipboardText = string.Join(Environment.NewLine, [
            "File    _DSC9219.png",
            "Image        7008 × 4672 · PNG",
            "Lens         FE 24-70mm F2.8 GM II",
            "Camera       Sony ILCE-7RM5",
            "Shooting     70mm · f/8.0 · 1/100s · ISO 50",
            "Captured     2026-08-23 01:23:54",
            "Author       Chang He",
            "GPS          30.5728° N, 104.0668° E",
            "ICC Profile  Display P3",
        ]);
        Assert.Equal(expectedClipboardText, presentation.ClipboardText);
        var shooting = GetField(presentation, "Shooting");
        Assert.Equal("70mm · f/8.0", shooting.PrimaryValue);
        Assert.Equal("1/100s · ISO 50", shooting.SecondaryValue);
        Assert.DoesNotContain('\n', shooting.Value);
        Assert.True(GetField(presentation, "Captured").WrapValue);
        Assert.True(GetField(presentation, "GPS").WrapValue);
        Assert.All(presentation.Fields.Where(field => field.Label is not "Captured" and not "GPS"),
            field => Assert.False(field.WrapValue));
    }

    [Fact]
    public void Formatter_copies_file_first_with_localized_labels_and_complete_single_line_values()
    {
        var formatter = new ImageDataFormatter(
            _colorProfileResolver,
            new LocalizationService(LocalizationService.ChineseCultureName, preferencePath: null));
        var metadata = new ImageMetadata
        {
            CameraMake             = "SONY",
            CameraModel            = "ILCE-7M4",
            LensModel              = "24-70mm F2.8 DG DN | Art 019",
            FocalLengthMillimeters = 70d,
            Aperture               = 2.8d,
            ShutterSpeedSeconds    = 0.02m,
            Iso                    = 200,
            DateTimeOriginal       = new DateTime(2026, 5, 2, 19, 17, 17),
        };
        var presentation = formatter.Format(
            "_DSC8013-编辑.png",
            CreateImage(ImageFileFormat.Png, 7008, 4672, metadata,
                new EmbeddedIccProfile([1], "ITU-R BT.2020", "RGB ")));

        Assert.Equal(9, presentation.Fields.Count);
        Assert.Equal(new ImageDataField("文件", "_DSC8013-编辑.png") { IsReadOnly = true }, presentation.Fields[0]);
        Assert.Equal(string.Join(Environment.NewLine, [
            "文件    _DSC8013-编辑.png",
            "图像".PadRight(13) + "7008 × 4672 · PNG",
            "镜头".PadRight(13) + "24-70mm F2.8 DG DN | Art 019",
            "相机".PadRight(13) + "Sony ILCE-7M4",
            "拍摄参数".PadRight(13) + "70mm · f/2.8 · 1/50s · ISO 200",
            "拍摄时间".PadRight(13) + "2026-05-02 19:17:17",
            "作者".PadRight(13) + "—",
            "GPS".PadRight(13) + "—",
            "ICC 配置文件".PadRight(13) + "Rec.2020",
        ]), presentation.ClipboardText);
        Assert.DoesNotContain(Environment.NewLine + Environment.NewLine, presentation.ClipboardText);
        Assert.False(presentation.ClipboardText.EndsWith(Environment.NewLine, StringComparison.Ordinal));
    }

    [Fact]
    public void Presentation_marks_only_an_entirely_missing_value_as_missing()
    {
        var presentation = new ImageDataFormatter(_colorProfileResolver).Format(
            "partial.jpg",
            CreateImage(ImageFileFormat.Jpeg, 1200, 800, new ImageMetadata { Iso = 200 }));

        Assert.False(GetField(presentation, "File").IsMissing);
        Assert.False(GetField(presentation, "Image").IsMissing);
        Assert.False(GetField(presentation, "Shooting").IsMissing);
        Assert.Equal("—", GetField(presentation, "Shooting").PrimaryValue);
        Assert.Equal("ISO 200", GetField(presentation, "Shooting").SecondaryValue);
        Assert.All(presentation.Fields.Where(field => field.Value == "—"), field => Assert.True(field.IsMissing));
        Assert.True(GetField(presentation, "Captured").IsMissing);
        Assert.True(GetField(presentation, "Captured").WrapValue);
    }

    [Theory]
    [InlineData("SONY", "Sony ILCE-7M4", "Sony ILCE-7M4")]
    [InlineData("NIKON CORPORATION", "NIKON Z 30", "Nikon Z 30")]
    [InlineData(null, "Custom Camera", "Custom Camera")]
    [InlineData("SONY", null, "Sony")]
    [InlineData(null, null, "—")]
    public void Camera_display_can_be_reused_by_the_editor_without_losing_normalization(
        string? make,
        string? model,
        string expected)
    {
        var metadata = new ImageMetadata { CameraMake = make, CameraModel = model };

        Assert.Equal(expected, ImageDataFormatter.FormatCameraDisplay(metadata));
    }

    [Fact]
    public void Shooting_panel_and_clipboard_keep_numeric_rules_without_changing_metadata()
    {
        var metadata = new ImageMetadata
        {
            FocalLengthMillimeters = 69.5, Aperture = 7.95, ShutterSpeedSeconds = 0.00800001m, Iso = 50,
        };
        var presentation = new ImageDataFormatter(_colorProfileResolver).Format(
            "rounded.jpg", CreateImage(ImageFileFormat.Jpeg, 1200, 800, metadata));
        var expectedFromSharedFormatter = string.Join(" · ", [
            ShootingParameterValueFormatter.FormatFocalLength(metadata.FocalLengthMillimeters) + "mm",
            "f/" + ShootingParameterValueFormatter.FormatAperture(metadata.Aperture),
            ShootingParameterValueFormatter.FormatShutterSpeed(metadata.ShutterSpeedSeconds) + "s",
            "ISO " + ShootingParameterValueFormatter.FormatIso(metadata.Iso),
        ]);

        var shooting = GetField(presentation, "Shooting");
        Assert.Equal("70mm · f/8.0 · 1/125s · ISO 50", shooting.Value);
        Assert.Equal(expectedFromSharedFormatter, shooting.Value);
        Assert.Equal("70mm · f/8.0", shooting.PrimaryValue);
        Assert.Equal("1/125s · ISO 50", shooting.SecondaryValue);
        Assert.Contains($"Shooting     {shooting.Value}", presentation.ClipboardText);
        Assert.Equal(69.5, metadata.FocalLengthMillimeters);
        Assert.Equal(7.95, metadata.Aperture);
        Assert.Equal(0.00800001m, metadata.ShutterSpeedSeconds);
    }

    [Theory]
    [InlineData("0.4", "0.4s")]
    [InlineData("2.55", "2.6s")]
    public void Decimal_shutter_seconds_keep_one_place_in_the_panel_and_clipboard(string seconds, string expected)
    {
        var metadata = new ImageMetadata
        {
            ShutterSpeedSeconds = decimal.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture),
        };
        var presentation = new ImageDataFormatter(_colorProfileResolver).Format(
            "decimal-shutter.jpg", CreateImage(ImageFileFormat.Jpeg, 1200, 800, metadata));

        Assert.Equal(expected, GetValue(presentation, "Shooting"));
        Assert.Equal(expected, GetField(presentation, "Shooting").SecondaryValue);
        Assert.Contains($"Shooting     {expected}", presentation.ClipboardText);
        Assert.Equal(expected, ShootingParameterValueFormatter.FormatShutterSpeed(metadata.ShutterSpeedSeconds) + "s");
    }

    [Fact]
    public void Invalid_shooting_numbers_do_not_appear_in_the_panel_or_clipboard()
    {
        var metadata = new ImageMetadata
        {
            FocalLengthMillimeters = double.PositiveInfinity, Aperture = double.NaN, ShutterSpeedSeconds = 0m, Iso = 0,
        };
        var presentation = new ImageDataFormatter(_colorProfileResolver).Format(
            "invalid.jpg", CreateImage(ImageFileFormat.Jpeg, 1200, 800, metadata));

        Assert.Equal(new ImageDataField("Shooting", "—", "—", null), GetField(presentation, "Shooting"));
        Assert.Contains("Shooting     —", presentation.ClipboardText);
    }

    [Fact]
    public void Formatter_omits_missing_shooting_parts_and_uses_em_dash_for_empty_values()
    {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata  = new ImageMetadata { FocalLengthMillimeters = 35d, Iso = 200, };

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
    public void Formatter_de_duplicates_and_normalizes_a_camera_make_already_in_the_model()
    {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata  = new ImageMetadata { CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z 30", };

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
        string expected)
    {
        var profile = new EmbeddedIccProfile([1], description, "RGB ");

        var result = _colorProfileResolver.Resolve(profile, new ImageMetadata());

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Color_profile_resolver_preserves_an_unknown_embedded_profile_description()
    {
        var profile = new EmbeddedIccProfile([1], "Studio Working Space", "RGB ");

        var result = _colorProfileResolver.Resolve(profile, new ImageMetadata { ColorSpace = 1 });

        Assert.Equal("Studio Working Space", result);
    }

    [Theory]
    [InlineData("R98", "sRGB")]
    [InlineData("R03", "Adobe RGB")]
    public void Color_profile_resolver_uses_exif_interoperability_as_a_fallback(
        string interoperabilityIndex,
        string expected)
    {
        var metadata = new ImageMetadata
        {
            RawTags = new Dictionary<string, string> { ["InteropIFD:InteropIndex"] = interoperabilityIndex, },
        };

        Assert.Equal(expected, _colorProfileResolver.Resolve(null, metadata));
    }

    [Fact]
    public void View_model_replaces_rows_with_compact_empty_and_loading_states()
    {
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

    [Fact]
    public void Formatter_displays_lens_make_without_duplication_and_shows_35mm_equivalent_inline()
    {
        var formatter = new ImageDataFormatter(_colorProfileResolver);
        var metadata = new ImageMetadata
        {
            LensMake                 = "SIGMA",
            LensModel                = "24-70mm F2.8 DG DN",
            FocalLengthMillimeters   = 50d,
            FocalLength35Millimeters = 75d,
        };

        var presentation = formatter.Format("apsc.jpg", CreateImage(ImageFileFormat.Jpeg, 6000, 4000, metadata));

        Assert.Equal("SIGMA 24-70mm F2.8 DG DN", GetValue(presentation, "Lens"));
        Assert.Equal("50mm (35mm eq. 75mm)", GetValue(presentation, "Shooting"));
    }

    [Theory]
    [InlineData("30.5728, 104.0668", 30.5728, 104.0668)]
    [InlineData("30.5728， -104.0668", 30.5728, -104.0668)]
    [InlineData("30.5728° N, 104.0668° E", 30.5728, 104.0668)]
    [InlineData("33.8688° S, 151.2093° E", -33.8688, 151.2093)]
    [InlineData("E 104.0668, N 30.5728", 30.5728, 104.0668)]
    public void GpsCoordinatesFormatting_parses_decimal_and_cardinal_inputs(string input, double expectedLat, double expectedLon)
    {
        Assert.True(GpsCoordinatesFormatting.TryParse(input, out var lat, out var lon));
        Assert.Equal(expectedLat, lat!.Value, 4);
        Assert.Equal(expectedLon, lon!.Value, 4);
    }

    [Theory]
    [InlineData("91, 104")]
    [InlineData("30, 181")]
    [InlineData("30° N, 40° S")]
    [InlineData("-30° S, 104° E")]
    [InlineData("not-gps")]
    public void GpsCoordinatesFormatting_rejects_out_of_range_or_conflicting_coordinates(string input)
    {
        Assert.False(GpsCoordinatesFormatting.TryParse(input, out var lat, out var lon));
        Assert.Null(lat);
        Assert.Null(lon);
    }

    private static LoadedImage CreateImage(
        ImageFileFormat format,
        int width,
        int height,
        ImageMetadata metadata,
        EmbeddedIccProfile? profile = null)
    {
        return new LoadedImage(
            "source",
            format,
            new RasterImageSize(width, height),
            profile,
            metadata);
    }

    private static string GetValue(ImageDataPresentation presentation, string label)
    {
        return GetField(presentation, label).Value;
    }

    private static ImageDataField GetField(ImageDataPresentation presentation, string label)
    {
        return Assert.Single(presentation.Fields, field => field.Label == label);
    }
}
