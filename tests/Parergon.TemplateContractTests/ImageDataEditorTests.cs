using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

// One case switches the process-wide UI culture and application resources, so the
// class joins the serialized localization collection instead of racing other tests.
[Collection(LocalizationTestCollection.Name)]
public sealed class ImageDataEditorTests
{
    [Fact]
    public void Draft_commits_only_changed_fields_without_rounding_untouched_values()
    {
        var source = CreateMetadata();
        var draft  = new ImageDataEditDraftViewModel(source) { IsoText = "400" };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.True(patch.HasIso);
        Assert.False(patch.HasLens);
        Assert.False(patch.HasCamera);
        Assert.False(patch.HasFocalLength);
        Assert.False(patch.HasAperture);
        Assert.False(patch.HasShutter);
        Assert.False(patch.HasCaptured);
        var effective = patch.ApplyTo(source);
        Assert.Equal(400, effective.Iso);
        Assert.Equal(source.Aperture, effective.Aperture);
        Assert.Equal(source.DateTimeOriginal, effective.DateTimeOriginal);
        Assert.Equal(source.CameraMake, effective.CameraMake);
        Assert.Equal(source.CameraModel, effective.CameraModel);
        Assert.Equal(200, source.Iso);
    }

    [Fact]
    public void Blank_inputs_explicitly_clear_all_editable_values()
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata())
        {
            LensText        = "",
            CameraText      = " ",
            FocalLengthText = "",
            ApertureText    = "",
            ShutterText     = "",
            IsoText         = "",
            CapturedText    = "",
        };
        Assert.True(draft.TryCreateOverride(out var patch));
        var effective = patch.ApplyTo(CreateMetadata());

        Assert.True(patch.HasLens && patch.HasCamera && patch.HasFocalLength && patch.HasAperture
                    && patch.HasShutter && patch.HasIso && patch.HasCaptured);
        Assert.Null(effective.LensMake);
        Assert.Null(effective.LensModel);
        Assert.Null(effective.CameraMake);
        Assert.Null(effective.CameraModel);
        Assert.Null(effective.FocalLengthMillimeters);
        Assert.Null(effective.Aperture);
        Assert.Null(effective.ShutterSpeedSeconds);
        Assert.Null(effective.Iso);
        Assert.Null(effective.DateTimeOriginal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e999")]
    [InlineData("70mm")]
    public void Focal_length_and_aperture_reject_nonpositive_or_nonfinite_values(string text)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { FocalLengthText = text, ApertureText = text, };

        Assert.False(draft.TryCreateOverride(out var patch));
        Assert.True(patch.IsEmpty);
        Assert.True(draft.HasFocalLengthError);
        Assert.True(draft.HasApertureError);
        draft.FocalLengthText = "35.5";
        draft.ApertureText    = "4";
        Assert.False(draft.HasFocalLengthError);
        Assert.False(draft.HasApertureError);
        Assert.True(draft.TryCreateOverride(out _));
    }

    [Theory]
    [InlineData("1/50", "0.02")]
    [InlineData("0.4", "0.4")]
    [InlineData("2", "2")]
    [InlineData("1 / 125", "0.008")]
    public void Shutter_accepts_positive_seconds_and_fractions(string text, string expected)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { ShutterText = text };
        Assert.True(draft.TryCreateOverride(out var patch));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            patch.ShutterSpeedSeconds);
    }

    [Theory]
    [InlineData("1/0")]
    [InlineData("1/-50")]
    [InlineData("-1/50")]
    [InlineData("1/50/2")]
    [InlineData("0")]
    [InlineData("NaN")]
    [InlineData("0.0000000000000000000000000001/9999999999999999999999999999")]
    public void Shutter_rejects_invalid_or_underflowing_exposures(string text)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { ShutterText = text };
        Assert.False(draft.TryCreateOverride(out _));
        Assert.True(draft.HasShutterError);
    }

    [Theory]
    [InlineData("\u00A0\u2003+1e0 \t/ \u2003+5e1\r\n", "0.02")]
    [InlineData("+2e-2", "0.02")]
    [InlineData("1e-28", "0.0000000000000000000000000001")]
    [InlineData("79228162514264337593543950335", "79228162514264337593543950335")]
    public void Shutter_preserves_whitespace_float_syntax_and_decimal_limits(string text, string expected)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { ShutterText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            patch.ShutterSpeedSeconds);
        Assert.False(draft.HasShutterError);
    }

    [Theory]
    [InlineData("/50")]
    [InlineData("1/")]
    [InlineData("1//50")]
    [InlineData("1/50/")]
    [InlineData("1,000")]
    [InlineData("1/1,000")]
    [InlineData("79228162514264337593543950336")]
    [InlineData("1e29")]
    [InlineData("1/1e29")]
    [InlineData("79228162514264337593543950335/0.1")]
    [InlineData("1e-29")]
    [InlineData("1/1e-29")]
    public void Shutter_rejects_empty_fraction_parts_separators_and_decimal_overflow(string text)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { ShutterText = text };

        Assert.False(draft.TryCreateOverride(out var patch));

        Assert.True(patch.IsEmpty);
        Assert.True(draft.HasShutterError);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    [InlineData("\u00A0\u2003")]
    public void Blank_shutter_inputs_explicitly_clear_the_original_exposure(string text)
    {
        var source = CreateMetadata();
        var draft  = new ImageDataEditDraftViewModel(source) { ShutterText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.True(patch.HasShutter);
        Assert.Null(patch.ShutterSpeedSeconds);
        Assert.Null(patch.ApplyTo(source).ShutterSpeedSeconds);
        Assert.Equal(0.02m, source.ShutterSpeedSeconds);
        Assert.False(draft.HasShutterError);
    }

    [Theory]
    [InlineData("1/50", false)]
    [InlineData("1 / 50", true)]
    [InlineData("0.02", true)]
    public void Shutter_change_detection_compares_the_original_text_even_when_values_match(string text, bool hasShutter)
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { ShutterText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.Equal(hasShutter, patch.HasShutter);
        Assert.Equal(0.02m, patch.ShutterSpeedSeconds);
        Assert.Equal(text, draft.ShutterText);
    }

    [Fact]
    public void Iso_and_captured_errors_hold_the_whole_edit_until_valid()
    {
        var submissions = new List<ImageMetadataOverride>();
        var model       = new ImageDataViewModel(applyOverride: submissions.Add);
        model.SetImage(Presentation(), CreateMetadata());
        model.BeginEditCommand.Execute(null);
        model.Draft!.LensText    = "New lens";
        model.Draft.IsoText      = "12.5";
        model.Draft.CapturedText = "2026-02-30 19:17:17";

        model.CompleteEditCommand.Execute(null);

        Assert.True(model.IsEditing);
        Assert.True(model.Draft.HasIsoError);
        Assert.True(model.Draft.HasCapturedError);
        Assert.Empty(submissions);
        model.Draft.IsoText      = "400";
        model.Draft.CapturedText = "2026-10-10 19:17:17";
        model.CompleteEditCommand.Execute(null);
        Assert.False(model.IsEditing);
        var patch = Assert.Single(submissions);
        Assert.Equal("New lens", patch.LensModel);
        Assert.Equal(400, patch.Iso);
        Assert.Equal(new DateTime(2026, 10, 10, 19, 17, 17), patch.DateTimeOriginal);
    }

    [Fact]
    public void Camera_edits_keep_a_matching_make_but_clear_it_for_a_different_full_name()
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata()) { CameraText = "Sony ILCE-7RM5" };
        Assert.True(draft.TryCreateOverride(out var sameMake));
        Assert.Equal("SONY", sameMake.CameraMake);
        Assert.Equal("Sony ILCE-7RM5", sameMake.CameraModel);

        draft.CameraText = "Nikon Z 8";
        Assert.True(draft.TryCreateOverride(out var otherMake));
        Assert.Null(otherMake.CameraMake);
        Assert.Equal("Nikon Z 8", otherMake.CameraModel);
        Assert.Equal("Nikon Z 8", otherMake.ApplyTo(CreateMetadata()).CameraModel);
    }

    [Theory]
    [InlineData("NIKON Z50_2")]
    [InlineData("NIKON Z 5_2C")]
    [InlineData("Nikon Z fc")]
    public void Camera_edits_preserve_the_complete_entered_model_and_matching_manufacturer(string text)
    {
        var source = new ImageMetadata { CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z 30", };
        var draft  = new ImageDataEditDraftViewModel(source) { CameraText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.True(patch.HasCamera);
        Assert.Equal("NIKON CORPORATION", patch.CameraMake);
        Assert.Equal(text, patch.CameraModel);
        Assert.Equal(text, patch.ApplyTo(source).CameraModel);
        Assert.Equal("NIKON Z 30", source.CameraModel);
    }

    [Theory]
    [InlineData("SONY", "Sony")]
    [InlineData("NIKON CORPORATION", "Nikon")]
    [InlineData("NIKON CORPORATION", "NIKON CORPORATION")]
    public void Camera_brand_without_a_model_retains_the_manufacturer_only(string make, string text)
    {
        var draft = new ImageDataEditDraftViewModel(new ImageMetadata { CameraMake = make }) { CameraText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.Equal(make, patch.CameraMake);
        Assert.Null(patch.CameraModel);
    }

    [Fact]
    public void Edited_camera_and_lens_values_remain_single_line()
    {
        var draft = new ImageDataEditDraftViewModel(CreateMetadata())
        {
            CameraText = "Nikon\nZ 8", LensText = "Example\r\nLens",
        };
        Assert.True(draft.TryCreateOverride(out var patch));
        Assert.Equal("Nikon Z 8", patch.CameraModel);
        Assert.Equal("Example  Lens", patch.LensModel);
        Assert.Null(patch.LensMake);
    }

    [Fact]
    public Task Localization_and_presentation_refresh_keep_drafts_and_confirmed_clipboard_separate() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var originalCulture        = CultureInfo.CurrentUICulture;
            var originalDefaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
            var localization           = new LocalizationService("en-US", preferencePath: null);
            try
            {
                var submissions = new List<ImageMetadataOverride>();
                var model       = new ImageDataViewModel(localization, submissions.Add);
                model.SetImage(Presentation(), CreateMetadata());
                model.BeginEditCommand.Execute(null);
                var draft = model.Draft!;
                draft.LensText = "Unconfirmed lens";
                draft.IsoText  = "invalid";
                model.CompleteEditCommand.Execute(null);
                var englishError = draft.IsoError;

                localization.SetCulture("zh-CN");
                model.SetPresentation(Presentation(clipboard: "confirmed Chinese"));
                model.RefreshLocalization();

                Assert.Same(draft, model.Draft);
                Assert.Equal("Unconfirmed lens", draft.LensText);
                Assert.NotEqual(englishError, draft.IsoError);
                Assert.Equal("confirmed Chinese", model.ClipboardText);
                Assert.Empty(submissions);
                model.CancelEditCommand.Execute(null);
                Assert.False(model.IsEditing);
                Assert.Null(model.Draft);
            }
            finally
            {
                localization.SetCulture(originalCulture.Name);
                CultureInfo.DefaultThreadCurrentUICulture = originalDefaultCulture;
                CultureInfo.CurrentUICulture              = originalCulture;
            }
        });

    [Fact]
    public void Loading_or_switching_images_cancels_drafts_and_missing_exif_remains_editable()
    {
        var submissions = new List<ImageMetadataOverride>();
        var model       = new ImageDataViewModel(applyOverride: submissions.Add);
        Assert.False(model.CanEdit);
        model.SetImage(Presentation(), new ImageMetadata());
        Assert.True(model.CanEdit);
        Assert.Equal(["File", "Image", "ICC Profile"], model.ReadOnlyFields.Select(field => field.Label));
        model.BeginEditCommand.Execute(null);
        model.Draft!.CameraText = "Unsaved";
        model.BeginLoading("other.png");
        Assert.False(model.CanEdit);
        Assert.False(model.IsEditing);
        Assert.Null(model.Draft);
        model.SetImage(Presentation("other.png"), CreateMetadata());
        model.BeginEditCommand.Execute(null);
        Assert.Equal("Sony ILCE-7M4", model.Draft!.CameraText);
        model.SetUnavailable("other.png");
        Assert.False(model.CanEdit);
        Assert.False(model.IsEditing);
        Assert.Empty(submissions);
    }

    [Fact]
    public void Untouched_completion_does_not_submit_or_rewrite_original_camera_or_date()
    {
        var submissions = new List<ImageMetadataOverride>();
        var model       = new ImageDataViewModel(applyOverride: submissions.Add);
        model.SetImage(Presentation(), CreateMetadata());
        model.BeginEditCommand.Execute(null);
        model.CompleteEditCommand.Execute(null);
        Assert.Empty(submissions);
        Assert.True(model.IsViewing);
        Assert.Null(model.Draft);
    }

    private static ImageDataPresentation Presentation(string name = "photo.png", string clipboard = "confirmed") => new(
        name,
        [
            new("File", name), new("Image", "7008 × 4672 · PNG"), new("Lens", "Original lens"),
            new("Camera", "Sony ILCE-7M4"), new("Shooting", "70mm · f/2.8 · 1/50s · ISO 200"),
            new("Captured", "2026-05-02 19:17:17"), new("ICC Profile", "Rec.2020")
        ],
        clipboard);

    private static ImageMetadata CreateMetadata() => new()
    {
        CameraMake             = "SONY",
        CameraModel            = "ILCE-7M4",
        LensMake               = "SIGMA",
        LensModel              = "24-70mm F2.8 DG DN | Art 019",
        FocalLengthMillimeters = 69.5,
        Aperture               = 2.79999,
        ShutterSpeedSeconds    = 0.02m,
        Iso                    = 200,
        DateTimeOriginal       = new DateTime(2026, 5, 2, 19, 17, 17).AddTicks(1234),
    };
}
