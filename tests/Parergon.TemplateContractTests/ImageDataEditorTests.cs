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
        Assert.Equal(source.LensMake, effective.LensMake);
        Assert.Equal(source.LensModel, effective.LensModel);
        Assert.Equal(200, source.Iso);
    }

    [Fact]
    public void Blank_inputs_explicitly_clear_all_editable_values()
    {
        var baseMeta = CreateMetadata();
        var source = new ImageMetadata
        {
            CameraMake               = baseMeta.CameraMake,
            CameraModel              = baseMeta.CameraModel,
            LensMake                 = baseMeta.LensMake,
            LensModel                = baseMeta.LensModel,
            FocalLengthMillimeters   = baseMeta.FocalLengthMillimeters,
            FocalLength35Millimeters = 105,
            Aperture                 = baseMeta.Aperture,
            ShutterSpeedSeconds      = baseMeta.ShutterSpeedSeconds,
            Iso                      = baseMeta.Iso,
            DateTimeOriginal         = baseMeta.DateTimeOriginal,
            Artist                   = "Original Author",
            GpsLatitude              = 30.5728,
            GpsLongitude             = 104.0668,
        };
        var draft = new ImageDataEditDraftViewModel(source)
        {
            ArtistText          = "",
            GpsCoordinatesText  = " ",
            CameraMakeText      = "",
            CameraModelText     = " ",
            LensMakeText        = "",
            LensModelText       = "",
            FocalLengthText     = "",
            FocalLength35mmText = "",
            ApertureText        = "",
            ShutterText         = "",
            IsoText             = "",
            CapturedText        = "",
        };
        Assert.True(draft.TryCreateOverride(out var patch));
        var effective = patch.ApplyTo(source);

        Assert.True(patch.HasArtist && patch.HasGpsCoordinates
                    && patch.HasCameraMake && patch.HasCameraModel
                    && patch.HasLensMake && patch.HasLensModel
                    && patch.HasFocalLength && patch.HasFocalLength35mm
                    && patch.HasAperture && patch.HasShutter && patch.HasIso && patch.HasCaptured);
        Assert.Null(effective.Artist);
        Assert.Null(effective.GpsLatitude);
        Assert.Null(effective.GpsLongitude);
        Assert.Null(effective.LensMake);
        Assert.Null(effective.LensModel);
        Assert.Null(effective.CameraMake);
        Assert.Null(effective.CameraModel);
        Assert.Null(effective.FocalLengthMillimeters);
        Assert.Null(effective.FocalLength35Millimeters);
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
    public void Camera_and_lens_make_and_model_edit_independently_without_clobbering_each_other()
    {
        var source = CreateMetadata();
        var draft = new ImageDataEditDraftViewModel(source) { CameraModelText = "ILCE-7RM5" };
        Assert.True(draft.TryCreateOverride(out var modelOnly));
        Assert.False(modelOnly.HasCameraMake);
        Assert.True(modelOnly.HasCameraModel);
        Assert.Equal("SONY", modelOnly.ApplyTo(source).CameraMake);
        Assert.Equal("ILCE-7RM5", modelOnly.ApplyTo(source).CameraModel);

        draft.LensMakeText  = "TAMRON";
        draft.LensModelText = "35-150mm F2-2.8";
        Assert.True(draft.TryCreateOverride(out var withLens));
        Assert.True(withLens.HasLensMake && withLens.HasLensModel);
        Assert.Equal("TAMRON", withLens.LensMake);
        Assert.Equal("35-150mm F2-2.8", withLens.LensModel);
    }

    [Theory]
    [InlineData("NIKON Z50_2")]
    [InlineData("NIKON Z 5_2C")]
    [InlineData("Nikon Z fc")]
    public void Camera_edits_preserve_the_complete_entered_model_and_existing_manufacturer(string text)
    {
        var source = new ImageMetadata { CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z 30", };
        var draft  = new ImageDataEditDraftViewModel(source) { CameraModelText = text };

        Assert.True(draft.TryCreateOverride(out var patch));

        Assert.True(patch.HasCameraModel);
        Assert.False(patch.HasCameraMake);
        Assert.Equal(text, patch.CameraModel);
        var effective = patch.ApplyTo(source);
        Assert.Equal("NIKON CORPORATION", effective.CameraMake);
        Assert.Equal(text, effective.CameraModel);
        Assert.Equal("NIKON Z 30", source.CameraModel);
    }

    [Fact]
    public void Edited_camera_and_lens_values_remain_single_line()
    {
        var source = CreateMetadata();
        var draft = new ImageDataEditDraftViewModel(source)
        {
            CameraModelText = "Nikon\nZ 8", LensModelText = "Example\r\nLens",
        };
        Assert.True(draft.TryCreateOverride(out var patch));
        Assert.Equal("Nikon Z 8", patch.CameraModel);
        Assert.Equal("Example  Lens", patch.LensModel);
        Assert.False(patch.HasLensMake);
        Assert.Equal("SIGMA", patch.ApplyTo(source).LensMake);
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
        Assert.Equal("ILCE-7M4", model.Draft!.CameraModelText);
        Assert.Equal("SONY", model.Draft.CameraMakeText);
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

    [Fact]
    public void Focal_length_live_reference_converts_bidirectionally_without_writing_to_override()
    {
        var source = new ImageMetadata();
        var draft  = new ImageDataEditDraftViewModel(source) { FocalLengthText = "50" };

        Assert.True(draft.HasFocalLength35mmReference);
        Assert.False(draft.HasFocalLengthReference);
        Assert.Equal("≈ 75", draft.FocalLength35mmPlaceholder);
        Assert.Contains("1.5×", draft.FocalReferenceNote, StringComparison.Ordinal);
        Assert.Equal(string.Empty, draft.FocalLength35mmText);

        Assert.True(draft.TryCreateOverride(out var forwardPatch));
        Assert.True(forwardPatch.HasFocalLength);
        Assert.Equal(50d, forwardPatch.FocalLengthMillimeters);
        Assert.False(forwardPatch.HasFocalLength35mm);
        Assert.Null(forwardPatch.ApplyTo(source).FocalLength35Millimeters);

        // 反向填写等效焦距时，原始焦距显示反算参考且同样不写入 EXIF
        var reverseDraft = new ImageDataEditDraftViewModel(source) { FocalLength35mmText = "75" };
        Assert.True(reverseDraft.HasFocalLengthReference);
        Assert.Contains("50", reverseDraft.FocalLengthPlaceholder, StringComparison.Ordinal);
        Assert.True(reverseDraft.TryCreateOverride(out var reversePatch));
        Assert.False(reversePatch.HasFocalLength);
        Assert.True(reversePatch.HasFocalLength35mm);
        Assert.Equal(75d, reversePatch.FocalLength35Millimeters);
    }

    [Fact]
    public void Batch_mode_supports_mixed_set_and_clear_patches_dynamic_selection_and_restore()
    {
        var batchSubmissions = new List<ImageMetadataOverride>();
        var singleResets     = 0;
        var batchResets      = 0;
        var model = new ImageDataViewModel(
            applyOverride: _ => { },
            applyBatchOverride: batchSubmissions.Add,
            resetSingleOverride: () => singleResets++,
            resetBatchOverride: () => batchResets++,
            allowBatchEdit: true);

        model.SetImage(Presentation("first.png"), CreateMetadata());
        model.UpdateBatchSelection(totalPhotoCount: 3, selectedPhotoCount: 2, hasSelectedOverrides: true);

        model.BeginBatchEditCommand.Execute(null);
        Assert.True(model.IsBatchEditing);
        Assert.True(model.Draft!.IsBatchMode);
        // 批量模式所有输入初始为空且切图不丢草稿
        Assert.Equal(string.Empty, model.Draft.CameraModelText);
        Assert.Equal(string.Empty, model.Draft.FocalLengthText);
        Assert.False(model.CompleteEditCommand.CanExecute(null));

        model.Draft.ArtistText = "Chang He";
        model.Draft.ToggleClearFieldCommand.Execute(ImageDataEditDraftViewModel.FieldGpsCoordinates);
        Assert.True(model.Draft.IsGpsCoordinatesCleared);
        Assert.Equal(2, model.Draft.PendingBatchChangeCount);

        // 切图到另一张照片应保留批量草稿
        model.SetImage(Presentation("second.png"), CreateMetadata());
        Assert.True(model.IsBatchEditing);
        Assert.Equal("Chang He", model.Draft.ArtistText);

        // 动态调整勾选数至 1 张仍允许批量确认，0 张才禁用
        model.UpdateBatchSelection(totalPhotoCount: 3, selectedPhotoCount: 1, hasSelectedOverrides: true);
        Assert.True(model.CompleteEditCommand.CanExecute(null));
        model.UpdateBatchSelection(totalPhotoCount: 3, selectedPhotoCount: 0, hasSelectedOverrides: true);
        Assert.False(model.CompleteEditCommand.CanExecute(null));
        model.UpdateBatchSelection(totalPhotoCount: 3, selectedPhotoCount: 1, hasSelectedOverrides: true);

        model.CompleteEditCommand.Execute(null);
        Assert.False(model.IsEditing);
        var patch = Assert.Single(batchSubmissions);
        Assert.True(patch.HasArtist);
        Assert.Equal("Chang He", patch.Artist);
        Assert.True(patch.HasGpsCoordinates);
        Assert.Null(patch.GpsLatitude);
        Assert.Null(patch.GpsLongitude);
        Assert.False(patch.HasFocalLength);
        Assert.False(patch.HasShutter);
        Assert.False(patch.HasIso);
        Assert.False(patch.HasCaptured);

        // 批量与单张恢复原图命令
        model.BeginBatchEditCommand.Execute(null);
        model.ResetBatchCommand.Execute(null);
        Assert.Equal(1, batchResets);
        Assert.False(model.IsEditing);

        model.SetCurrentOverrideState(true);
        Assert.True(model.CanResetCurrent);
        model.ResetCurrentCommand.Execute(null);
        Assert.Equal(1, singleResets);
    }

    [Fact]
    public void Accordion_groups_remember_expansion_per_session_and_expand_on_validation_error()
    {
        var submissions = new List<ImageMetadataOverride>();
        var model = new ImageDataViewModel(
            applyOverride: submissions.Add,
            applyBatchOverride: submissions.Add,
            allowBatchEdit: true);
        model.SetImage(Presentation(), CreateMetadata());
        model.UpdateBatchSelection(totalPhotoCount: 1, selectedPhotoCount: 1, hasSelectedOverrides: false);

        Assert.True(model.IsGeneralSectionExpanded);
        Assert.False(model.IsGearSectionExpanded);
        Assert.False(model.IsShootingSectionExpanded);

        model.BeginEditCommand.Execute(null);
        model.IsGeneralSectionExpanded = false;
        model.IsGearSectionExpanded    = true;
        model.CancelEditCommand.Execute(null);

        model.BeginBatchEditCommand.Execute(null);
        Assert.False(model.IsGeneralSectionExpanded);
        Assert.True(model.IsGearSectionExpanded);
        Assert.False(model.IsShootingSectionExpanded);

        model.Draft!.CapturedText = "invalid-date";
        model.Draft.IsoText       = "12.5";
        model.CompleteEditCommand.Execute(null);

        Assert.True(model.IsEditing);
        Assert.Empty(submissions);
        Assert.True(model.IsGeneralSectionExpanded);
        Assert.True(model.IsShootingSectionExpanded);
    }

    [Fact]
    public void Batch_group_counts_cleared_flags_and_concise_placeholders()
    {
        var model = new ImageDataViewModel(
            applyOverride: _ => { },
            applyBatchOverride: _ => { },
            allowBatchEdit: true);
        model.SetImage(Presentation(), CreateMetadata());
        model.UpdateBatchSelection(totalPhotoCount: 1, selectedPhotoCount: 1, hasSelectedOverrides: false);
        model.BeginBatchEditCommand.Execute(null);

        var draft = model.Draft!;
        Assert.Equal(string.Empty, draft.ArtistPlaceholder);
        Assert.Equal(string.Empty, draft.CameraModelPlaceholder);
        Assert.Equal(string.Empty, draft.IsoPlaceholder);
        Assert.Equal("30.5728, 104.0668", draft.GpsCoordinatesPlaceholder);
        Assert.Equal("yyyy-MM-dd HH:mm:ss", draft.CapturedPlaceholder);

        draft.ArtistText = "Chang He";
        draft.ToggleClearFieldCommand.Execute(ImageDataEditDraftViewModel.FieldGpsCoordinates);
        draft.CameraModelText = "ILCE-7RM5";
        draft.ToggleClearFieldCommand.Execute(ImageDataEditDraftViewModel.FieldIso);

        Assert.Equal(2, draft.GeneralBatchChangeCount);
        Assert.True(draft.HasGeneralBatchChanges);
        Assert.True(draft.HasGeneralCleared);

        Assert.Equal(1, draft.GearBatchChangeCount);
        Assert.True(draft.HasGearBatchChanges);
        Assert.False(draft.HasGearCleared);

        Assert.Equal(1, draft.ShootingBatchChangeCount);
        Assert.True(draft.HasShootingBatchChanges);
        Assert.True(draft.HasShootingCleared);
        Assert.Equal("Clear", draft.IsoPlaceholder);
    }

    private static ImageDataPresentation Presentation(string name = "photo.png", string clipboard = "confirmed") => new(
        name,
        [
            new("File", name) { IsReadOnly = true },
            new("Image", "7008 × 4672 · PNG") { IsReadOnly = true },
            new("Lens", "Original lens"),
            new("Camera", "Sony ILCE-7M4"),
            new("Shooting", "70mm · f/2.8 · 1/50s · ISO 200"),
            new("Captured", "2026-05-02 19:17:17"),
            new("Author", "—"),
            new("GPS", "—"),
            new("ICC Profile", "Rec.2020") { IsReadOnly = true },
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
