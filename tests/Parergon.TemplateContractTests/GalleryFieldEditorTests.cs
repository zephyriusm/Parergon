using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryFieldEditorTests
{
    [Fact]
    public void Missing_style_and_explicit_inherit_remain_distinct_editor_intents()
    {
        var editor = Editor("text.fontSize", new GalleryMissingValue());
        Assert.False(editor.IsDirty);
        Assert.Equal("template", editor.SelectedMode.Value);
        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "inherit");
        Assert.True(editor.IsDirty);
        Assert.IsType<GalleryInheritValue>(editor.Capture().Value);
        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "template");
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Editing_a_simple_metadata_binding_keeps_its_prefix_suffix_missing_policy_and_separator()
    {
        var content = new DesignTextContent
        {
            Separator = " | ",
            Segments =
            [
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.CameraModel,
                    Prefix    = "Camera: ",
                    Suffix    = "!",
                    OnMissing = new FallbackTextPolicy { Text = "Unknown camera" },
                }
            ]
        };
        var editor = Editor("text.content", new GalleryValue<DesignTextContent>(content));
        Assert.True(editor.IsMetadataText);
        Assert.False(editor.IsDirty);

        editor.MetadataField = MetadataFieldNames.LensModel;
        var candidate = Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;
        var binding   = Assert.IsType<MetadataBinding>(Assert.Single(candidate.Segments));

        Assert.Equal(MetadataFieldNames.LensModel, binding.Field);
        Assert.Equal("Camera: ", binding.Prefix);
        Assert.Equal("!", binding.Suffix);
        Assert.Equal("Unknown camera", Assert.IsType<FallbackTextPolicy>(binding.OnMissing).Text);
        Assert.Equal(" | ", candidate.Separator);
        Assert.Equal(MetadataFieldNames.CameraModel, Assert.IsType<MetadataBinding>(content.Segments[0]).Field);
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void Complex_content_stays_complete_until_the_user_replaces_it()
    {
        var content = new DesignTextContent
        {
            Separator = " · ",
            Segments =
            [
                new LiteralSegment { Value = "Captured " },
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.CaptureDateTimeOriginal,
                    Formatter = new DateTimeFormatter { Format = "yyyy/MM/dd" },
                    Suffix    = " UTC"
                },
            ]
        };
        var editor = Editor("text.content", new GalleryValue<DesignTextContent>(content));
        Assert.True(editor.IsComplexText);
        Assert.False(editor.IsDirty);
        Assert.Same(content, Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value);
        editor.LiteralText = "A deliberate caption";
        Assert.True(editor.IsLiteralText);
        Assert.True(editor.IsDirty);
        var candidate = Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;
        Assert.Equal("A deliberate caption", Assert.IsType<LiteralSegment>(Assert.Single(candidate.Segments)).Value);
        Assert.Equal(2, content.Segments.Length);
        Assert.IsType<DateTimeFormatter>(Assert.IsType<MetadataBinding>(content.Segments[1]).Formatter);
    }

    [Fact]
    public void A_formatted_binding_takes_the_new_fields_formatting_and_bad_metadata_keeps_its_buffer()
    {
        var content = new DesignTextContent
        {
            Segments =
            [
                new MetadataBinding
                {
                    Field     = MetadataFieldNames.ExposureShutterSpeed,
                    Formatter = new ShutterSpeedFormatter { Precision = 3 },
                }
            ]
        };
        var editor = Editor("text.content", new GalleryValue<DesignTextContent>(content));
        Assert.True(editor.IsMetadataText);
        Assert.False(editor.IsDirty);
        editor.MetadataField = "unsupported-field";
        Assert.True(editor.IsDirty);
        Assert.Throws<InvalidOperationException>(() => editor.Capture());
        Assert.Equal("unsupported-field", editor.MetadataField);
        editor.MetadataField = MetadataFieldNames.ExposureIso;
        var converted = Assert.IsType<MetadataBinding>(
            Assert.Single(Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value.Segments));
        Assert.Equal("0", Assert.IsType<NumberFormatter>(converted.Formatter).Format);
        Assert.Equal("ISO ", converted.Prefix);
        Assert.IsType<ShutterSpeedFormatter>(Assert.IsType<MetadataBinding>(content.Segments[0]).Formatter);
    }

    [Fact]
    public void Font_size_keeps_inherit_intent_without_losing_invalid_input()
    {
        var editor = Editor(Rule("text.fontSize"), new GalleryInheritValue());
        Assert.False(editor.IsDirty);
        Assert.IsType<GalleryInheritValue>(editor.Capture().Value);
        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "explicit");
        editor.FontSizeText = "18";
        var font = Assert.IsType<GalleryValue<DesignFontSize>>(editor.Capture().Value).Value;
        Assert.Equal(18, font.Value);
        Assert.True(editor.IsDirty);

        foreach (var invalid in new[] { "NaN", "0", "unfinished" })
        {
            editor.FontSizeText = invalid;
            Assert.True(editor.IsDirty);
            Assert.Throws<InvalidOperationException>(() => editor.Capture());
            Assert.Equal(invalid, editor.FontSizeText);
        }

        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "inherit");
        Assert.False(editor.IsDirty);
        Assert.IsType<GalleryInheritValue>(editor.Capture().Value);
    }

    [Fact]
    public void Equivalent_numeric_typing_is_not_an_edit()
    {
        var editor = Editor(Rule("text.fontSize"), new GalleryValue<DesignFontSize>(new DesignFontSize { Value = 24 }));
        editor.FontSizeText = "24.0";
        Assert.False(editor.IsDirty);
        Assert.Equal("24.0", editor.FontSizeText);
        editor.FontSizeText = "25";
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void Logo_modes_capture_complete_atomic_values_and_the_picker_uses_registered_display_names()
    {
        var logos = new LogoRegistry();
        var editor = new GalleryFieldEditorViewModel(
            new(new NodeCapabilityTarget { NodeId = "camera-logo" }, Rule("graphic.source")),
            new GalleryValue<LogoSourceSpec>(new AutoLogoSource()), _ => Task.CompletedTask, _ => Task.CompletedTask,
            Localization(), logos);
        Assert.False(editor.IsDirty);
        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "none");
        Assert.IsType<NoLogoSource>(Assert.IsType<GalleryValue<LogoSourceSpec>>(editor.Capture().Value).Value);
        editor.SelectedMode = editor.ModeOptions.Single(option => option.Value == "registered");
        Assert.Throws<InvalidOperationException>(() => editor.Capture());
        var nikon = editor.AssetOptions.Single(option => option.Value == "brand.nikon.symbol");
        Assert.DoesNotContain("brand.", nikon.Label, StringComparison.Ordinal);
        editor.SelectedAsset = nikon;
        var registered =
            Assert.IsType<RegisteredLogoSource>(Assert.IsType<GalleryValue<LogoSourceSpec>>(editor.Capture().Value)
                .Value);
        Assert.Equal("brand.nikon.symbol", registered.AssetId);
        editor.AssetId = "missing.logo";
        Assert.True(editor.IsDirty);
        Assert.Throws<InvalidOperationException>(() => editor.Capture());
        Assert.Equal("missing.logo", editor.AssetId);
    }

    [Fact]
    public void Logo_picker_offers_automatic_for_the_photo_brand_none_and_every_logo_as_one_step_choices()
    {
        var logos = new LogoRegistry();
        var editor = new GalleryFieldEditorViewModel(
            new(new NodeCapabilityTarget { NodeId = "camera-logo" }, Rule("graphic.source")),
            new GalleryValue<LogoSourceSpec>(new AutoLogoSource()), _ => Task.CompletedTask, _ => Task.CompletedTask,
            Localization(), logos) { CameraMake = "SONY" };
        Assert.True(editor.IsLogoPicker);
        Assert.False(editor.ShowModeSelector);
        Assert.False(editor.ShowAssetSelector);
        var options = editor.LogoOptions;
        Assert.Equal(["auto", "none"], options.Take(2).Select(option => option.Mode));
        Assert.Equal(editor.AssetOptions.Select(option => option.Value),
            options.Skip(2).Select(option => option.AssetId));
        Assert.Equal("Sony", options[0].Detail);
        Assert.Equal("Automatic · Sony", options[0].Description);
        Assert.NotNull(options[0].Thumbnail);
        Assert.Null(options[1].Thumbnail);
        Assert.All(options.Skip(2), option => Assert.NotNull(option.Thumbnail));
        Assert.Same(options[0], editor.SelectedLogo);

        // The first level groups each brand: one tile per brand, several logos behind a brand tile.
        var tiles = editor.LogoTiles;
        Assert.Equal(
            logos.Resources.Where(resource => resource.IsAvailable).Select(resource => resource.BrandId).Distinct()
                .Count() + 2, tiles.Count);
        var sony = tiles.Single(tile => tile.BrandId == "brand.sony");
        Assert.True(sony.HasChildren);
        Assert.Equal("Sony", sony.Label);
        Assert.Equal("5", sony.ChildCount);
        Assert.Same(sony.Children[0].Thumbnail, sony.Thumbnail);
        Assert.All(sony.Children, child => Assert.Contains(child, options));
        Assert.Same(options.Single(option => option.AssetId == "brand.canon.wordmark"),
            tiles.Single(tile => tile.BrandId == "brand.canon"));
        editor.BrowsedBrand = sony;
        Assert.Same(sony.Children, editor.VisibleLogoTiles);
        editor.BrowsedBrand = tiles.Single(tile => tile.BrandId == "brand.canon");
        Assert.Same(sony, editor.BrowsedBrand);
        editor.SelectedLogo = sony.Children.Single(child => child.AssetId == "brand.sony.g-master");
        Assert.True(sony.IsSelected);
        Assert.False(tiles[0].IsSelected);
        editor.BrowsedBrand = null;
        Assert.Same(tiles, editor.VisibleLogoTiles);
        editor.SelectedLogo = options[0];
        Assert.False(sony.IsSelected);
        Assert.Equal("Wordmark", options.Single(option => option.AssetId == "brand.hasselblad.wordmark").TileCaption);
        Assert.Equal("Canon", options.Single(option => option.AssetId == "brand.canon.wordmark").TileCaption);
        Assert.NotNull(options.Single(option => option.AssetId == "brand.fujifilm.wordmark").Thumbnail!.DarkPath);
        Assert.Null(options.Single(option => option.AssetId == "brand.canon.wordmark").Thumbnail!.DarkPath);

        // A registered tile sets mode and asset together, so the value is complete immediately.
        var revision = editor.InputRevision;
        editor.SelectedLogo = options.Single(option => option.AssetId == "brand.canon.wordmark");
        Assert.Equal(revision + 1, editor.InputRevision);
        Assert.Equal("brand.canon.wordmark",
            Assert.IsType<RegisteredLogoSource>(Assert.IsType<GalleryValue<LogoSourceSpec>>(editor.Capture().Value)
                .Value).AssetId);
        Assert.Equal("brand.canon.wordmark", editor.SelectedLogo!.AssetId);
        Assert.Equal(["brand.canon.wordmark"], options.Where(option => option.IsSelected).Select(option => option.AssetId));
        editor.SelectedLogo = options[1];
        Assert.IsType<NoLogoSource>(Assert.IsType<GalleryValue<LogoSourceSpec>>(editor.Capture().Value).Value);
        editor.SelectedLogo = options[0];
        Assert.False(editor.IsDirty);

        // Automatic follows the photo; without a recognised make it previews the fallback brand.
        editor.CameraMake = "Canon";
        Assert.Equal("Canon", editor.LogoOptions[0].Detail);
        editor.CameraMake = "Unknown maker";
        Assert.Null(logos.TryResolveAssetIdByMake("Unknown maker"));
    }

    [Fact]
    public void Every_bundled_logo_reads_as_a_vector_thumbnail()
    {
        var logos = new LogoRegistry();
        Assert.NotEmpty(logos.Resources);
        foreach (var resource in logos.Resources.Where(resource => resource.IsAvailable))
        {
            var source = GalleryFieldEditorViewModel.Thumbnail(resource);
            Assert.NotNull(source);
            var image = LogoVectorImage.Load(source.Path);
            Assert.True(image is { Shapes.Count: > 0 }, resource.Id);
            Assert.Equal(resource.ColorVariant is not { IsAvailable: true }, source.IsMonochrome);
        }
    }

    [Fact]
    public void Svg_transform_lists_apply_right_to_left()
    {
        var matrix = LogoVectorImage.Transform("translate(10,0) scale(2)");
        Assert.Equal(new Avalonia.Point(12, 0), new Avalonia.Point(1, 0).Transform(matrix));
        var point = new Avalonia.Point(10, 5).Transform(LogoVectorImage.Transform("rotate(90 5 5)"));
        Assert.Equal(5, point.X, 6);
        Assert.Equal(10, point.Y, 6);
    }

    [Fact]
    public async Task Apply_and_reset_commands_capture_the_editor_and_readonly_fields_cannot_mutate_their_buffers()
    {
        GalleryFieldEditorViewModel? applied = null;
        GalleryFieldEditorViewModel? reset = null;
        var content = new DesignTextContent { Segments = [new LiteralSegment { Value = "Original" }] };
        var editor = new GalleryFieldEditorViewModel(
            new(new NodeCapabilityTarget { NodeId = "caption" }, Rule("text.content")),
            new GalleryValue<DesignTextContent>(content), field =>
            {
                applied = field;
                return Task.CompletedTask;
            },
            field =>
            {
                reset = field;
                return Task.CompletedTask;
            }, Localization());
        Assert.False(editor.ApplyCommand.CanExecute(null));
        editor.LiteralText = "Edited";
        Assert.True(editor.ApplyCommand.CanExecute(null));
        await editor.ApplyCommand.ExecuteAsync(null);
        await editor.ResetCommand.ExecuteAsync(null);
        Assert.Same(editor, applied);
        Assert.Same(editor, reset);

        var readonlyEditor = Editor(Rule("text.content") with { Mode = CapabilityMode.Readonly },
            new GalleryValue<DesignTextContent>(content));
        readonlyEditor.LiteralText   = "Ignored";
        readonlyEditor.MetadataField = "lens.model";
        Assert.False(readonlyEditor.IsEditable);
        Assert.Equal("Original", readonlyEditor.LiteralText);
        Assert.True(readonlyEditor.IsLiteralText);
        Assert.False(readonlyEditor.IsDirty);
        Assert.False(readonlyEditor.ApplyCommand.CanExecute(null));
        Assert.False(readonlyEditor.ResetCommand.CanExecute(null));
        Assert.Throws<InvalidOperationException>(() => readonlyEditor.Capture());
    }

    [Fact]
    public void Generic_simple_fields_keep_false_zero_and_empty_values_as_edits()
    {
        var boolean = Editor("node.enabled", new GalleryValue<bool>(true));
        boolean.BooleanValue = false;
        Assert.True(boolean.IsDirty);
        Assert.False(Assert.IsType<GalleryValue<bool>>(boolean.Capture().Value).Value);
        var number = Editor("stack.gap", new GalleryValue<double>(10));
        number.NumberText = "0";
        Assert.True(number.IsDirty);
        Assert.Equal(0, Assert.IsType<GalleryValue<double>>(number.Capture().Value).Value);
        Assert.False(number.HasModeOptions);
        var text = Editor("formatting.locale", new GalleryValue<string>("invariant"));
        text.StringValue = "";
        Assert.True(text.IsDirty);
        Assert.Equal("", Assert.IsType<GalleryValue<string>>(text.Capture().Value).Value);
    }

    private static GalleryFieldEditorViewModel Editor(string property, GalleryOverrideValue current) =>
        Editor(Rule(property), current);

    private static GalleryFieldEditorViewModel Editor(CapabilityRule rule, GalleryOverrideValue current) => new(
        new GalleryEditableField(rule.Target, rule), current, _ => Task.CompletedTask, _ => Task.CompletedTask,
        Localization());

    private static CapabilityRule Rule(string property) => new()
    {
        Target   = new NodeCapabilityTarget { NodeId = "camera-model" },
        Property = property,
        Mode     = CapabilityMode.Editable,
    };

    [Fact]
    public void Logo_field_respects_auto_preference_text_fallback_and_preserves_template_auto_settings()
    {
        var logos = new LogoRegistry();
        var autoSpec = new AutoLogoSource
        {
            Prefer   = LogoPreference.Wordmark,
            Fallback = AutoLogoFallback.Text,
        };
        var editor = new GalleryFieldEditorViewModel(
            new GalleryEditableField(new NodeCapabilityTarget { NodeId = "card-logo" }, Rule("graphic.source")),
            new GalleryValue<LogoSourceSpec>(autoSpec), _ => Task.CompletedTask, _ => Task.CompletedTask,
            Localization(), logos: logos);

        // 未知厂商且 Fallback=Text 时预览显示 "Auto · MAMIYA"（大写）
        editor.CameraMake = "Mamiya";
        Assert.True(editor.LogoOptions[0].IsSelected);
        Assert.Equal("MAMIYA", editor.LogoOptions[0].Detail);

        // 已知品牌且有文字版时，Auto 选择文字版；且在图库切换手动后重新选中 Auto，仍保留原 template 的 Prefer/Fallback
        editor.CameraMake = "SONY";
        Assert.Contains("Sony", editor.LogoOptions[0].Detail);
        Assert.Same(logos.GetBrandCover("brand.sony", LogoPreference.Wordmark),
            logos.TryGet("brand.sony.wordmark"));

        var manualCanon = editor.LogoOptions.Single(option => option.AssetId == "brand.canon.wordmark");
        editor.SelectedLogo = manualCanon;
        Assert.False(editor.LogoOptions[0].IsSelected);

        editor.SelectedLogo = editor.LogoOptions[0];
        var captured = Assert.IsType<AutoLogoSource>(
            Assert.IsType<GalleryValue<LogoSourceSpec>>(editor.Capture().Value).Value);
        Assert.Equal(LogoPreference.Wordmark, captured.Prefer);
        Assert.Equal(AutoLogoFallback.Text, captured.Fallback);
    }

    private static ILocalizationService Localization() => new LocalizationService("en-US", preferencePath: null);
}
