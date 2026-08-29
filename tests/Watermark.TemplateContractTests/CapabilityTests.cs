using System.Text.Json;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Templates;
using Watermark.App.Services.Templates.Capabilities;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class CapabilityTests {
    [Fact]
    public void Loader_reads_a_valid_document_into_strongly_typed_definitions() {
        var directory = CreateTemporaryDirectory();
        try {
            File.WriteAllText(
                Path.Combine(directory, "capabilities.json"),
                """
                {
                  "formatVersion": 1,
                  "properties": [
                    {
                      "key": "infoBar.position",
                      "mode": "fixed",
                      "allowedValues": ["top", "left"]
                    },
                    { "key": "logo.2.source", "mode": "editable" }
                  ]
                }
                """);

            var result = new CapabilityLoader().Load(directory);

            Assert.Equal(CapabilityLoadStatus.Success, result.Status);
            Assert.Equal(2, result.Definitions.Count);
            Assert.IsType<InfoBarPositionKey>(result.Definitions[0].PropertyKey);
            Assert.Equal(
                [CanvasSide.Top, CanvasSide.Left],
                result.Definitions[0].AllowedValues);
            var logoKey = Assert.IsType<LogoSourceKey>(result.Definitions[1].PropertyKey);
            Assert.Equal(2, logoKey.Slot);
            Assert.Equal(CapabilityMode.Editable, result.Definitions[1].Mode);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Loader_reads_percentage_capability_metadata() {
        var directory = CreateTemporaryDirectory();
        try {
            File.WriteAllText(
                Path.Combine(directory, "capabilities.json"),
                """
                {
                  "formatVersion": 1,
                  "properties": [
                    {
                      "key": "sidebar.width",
                      "mode": "editable",
                      "minimum": 12,
                      "maximum": 35,
                      "step": 0.5
                    }
                  ]
                }
                """);

            var result = new CapabilityLoader().Load(directory);

            var definition = Assert.Single(result.Definitions);
            Assert.IsType<SidebarWidthKey>(definition.PropertyKey);
            Assert.Null(definition.TargetInfoBarId);
            Assert.Equal(12m, definition.Minimum);
            Assert.Equal(35m, definition.Maximum);
            Assert.Equal(0.5m, definition.Step);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Loader_returns_file_missing_without_treating_the_template_as_invalid() {
        var directory = CreateTemporaryDirectory();
        try {
            var result = new CapabilityLoader().Load(directory);

            Assert.Equal(CapabilityLoadStatus.FileMissing, result.Status);
            Assert.Empty(result.Definitions);
            Assert.Empty(result.Errors);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Loader_distinguishes_invalid_json_and_version_errors() {
        var directory = CreateTemporaryDirectory();
        try {
            var capabilityPath = Path.Combine(directory, "capabilities.json");
            File.WriteAllText(capabilityPath, "{ invalid json");
            var invalidJson = new CapabilityLoader().Load(directory);
            Assert.Equal(CapabilityLoadStatus.InvalidJson, invalidJson.Status);

            File.WriteAllText(capabilityPath, "{ \"properties\": [] }");
            var missingVersion = new CapabilityLoader().Load(directory);
            Assert.Equal(CapabilityLoadStatus.UnsupportedFormatVersion, missingVersion.Status);

            File.WriteAllText(capabilityPath, "{ \"formatVersion\": 2, \"properties\": [] }");
            var unsupportedVersion = new CapabilityLoader().Load(directory);
            Assert.Equal(CapabilityLoadStatus.UnsupportedFormatVersion, unsupportedVersion.Status);
            Assert.Contains("Only version 1", unsupportedVersion.Errors[0].Message, StringComparison.Ordinal);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Loader_rejects_unknown_mode_unknown_key_and_duplicate_key() {
        var directory = CreateTemporaryDirectory();
        try {
            File.WriteAllText(
                Path.Combine(directory, "capabilities.json"),
                """
                {
                  "formatVersion": 1,
                  "properties": [
                    { "key": "infoBar.position", "mode": "fixed" },
                    { "key": "logo.3.magicScale", "mode": "hidden" },
                    { "key": "infoBar.position", "mode": "fixed" },
                    { "key": "infoBar.size", "mode": "Editable" }
                  ]
                }
                """);

            var result = new CapabilityLoader().Load(directory);

            Assert.Equal(CapabilityLoadStatus.ValidationFailed, result.Status);
            Assert.Contains(result.Errors, error => error.Message.Contains("Invalid capability mode", StringComparison.Ordinal));
            Assert.Contains(result.Errors, error => error.Message.Contains("Unknown capability property key", StringComparison.Ordinal));
            Assert.Contains(result.Errors, error => error.Message.Contains("Duplicate capability property key", StringComparison.Ordinal));
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Property_key_parser_supports_known_keys_and_logo_slots() {
        var parser = new CapabilityPropertyKeyParser();

        Assert.IsType<InfoBarPositionKey>(parser.Parse("infoBar.position"));
        Assert.IsType<InfoBarSizeKey>(parser.Parse("infoBar.size"));
        Assert.IsType<SidebarWidthKey>(parser.Parse("sidebar.width"));
        Assert.Equal(CanvasSide.Top, Assert.IsType<FramePercentKey>(parser.Parse("frame.top.percent")).Side);
        Assert.Null(Assert.IsType<FrameColorKey>(parser.Parse("frame.color")).Side);
        Assert.IsType<TypographyFontKey>(parser.Parse("typography.font"));
        Assert.IsType<TypographyFontSizeKey>(parser.Parse("typography.fontSize"));
        Assert.IsType<TextColorKey>(parser.Parse("color.text"));
        Assert.Equal(1, Assert.IsType<LogoSourceKey>(parser.Parse("logo.1.source")).Slot);
        Assert.Equal(2, Assert.IsType<LogoSourceKey>(parser.Parse("logo.2.source")).Slot);
    }

    [Fact]
    public void Property_key_parser_rejects_unknown_keys_and_invalid_logo_slots() {
        var parser = new CapabilityPropertyKeyParser();

        var unknown = Assert.Throws<CapabilityPropertyKeyParseException>(
            () => parser.Parse("logo.3.magicScale"));
        Assert.Contains("Unknown capability property key", unknown.Message, StringComparison.Ordinal);

        var invalidSlot = Assert.Throws<CapabilityPropertyKeyParseException>(
            () => parser.Parse("logo.0.source"));
        Assert.Contains("Invalid logo slot", invalidSlot.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("hidden", CapabilityMode.Hidden)]
    [InlineData("fixed", CapabilityMode.Fixed)]
    [InlineData("editable", CapabilityMode.Editable)]
    public void Mode_parser_accepts_only_the_lowercase_protocol_values(
        string rawMode,
        CapabilityMode expectedMode) {
        Assert.Equal(expectedMode, new CapabilityModeParser().Parse(rawMode));
    }

    [Fact]
    public void Mode_parser_rejects_non_protocol_values() {
        var exception = Assert.Throws<CapabilityModeParseException>(
            () => new CapabilityModeParser().Parse("Editable"));

        Assert.Contains("hidden, fixed, and editable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_resolves_an_existing_editable_logo_target() {
        var template = LoadClassicCameraTemplate();
        var capabilities = new CapabilityResolver().Resolve(
            template,
            [Definition(new LogoSourceKey(1), CapabilityMode.Editable)]);

        var capability = Assert.Single(capabilities);
        Assert.Equal(CapabilityMode.Editable, capability.Mode);
        Assert.Equal(CapabilityTargetKind.InfoBarItem, capability.Target!.Kind);
        Assert.Equal("bottom-info", capability.Target.InfoBarId);
        Assert.Equal("primary-logo", capability.Target.ItemId);
        Assert.Equal(CapabilityItemKind.Logo, capability.Target.ItemKind);
        Assert.Equal(LogoSlot.Logo1, capability.Target.LogoSlot);
        Assert.Equal(LogoSource.Registered("brand.nikon"), capability.Target.DefaultLogoSource);
    }

    [Fact]
    public void Resolver_rejects_auto_for_logo_two() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [new CapabilityDefinition {
                    PropertyKey = new LogoSourceKey(2),
                    Mode = CapabilityMode.Editable,
                    AllowAuto = true,
                    AllowNone = true,
                }]));

        Assert.Contains("does not support Auto", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_a_none_default_when_none_is_not_allowed() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [new CapabilityDefinition {
                    PropertyKey = new LogoSourceKey(2),
                    Mode = CapabilityMode.Editable,
                    AllowAuto = false,
                    AllowNone = false,
                }]));

        Assert.Contains("must allow None", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_requires_each_declared_logo_slot_to_exist() {
        var template = LoadClassicCameraTemplate();
        template.InfoBars[0].Items.RemoveAll(static item => item.Id == "secondary-logo");

        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                template,
                [Definition(new LogoSourceKey(2), CapabilityMode.Editable)]));

        Assert.Contains("Logo slot 2", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_allows_a_hidden_property_without_an_existing_target() {
        var capabilities = new CapabilityResolver().Resolve(
            LoadTemplate("minimal"),
            [Definition(new LogoSourceKey(1), CapabilityMode.Hidden)]);

        var capability = Assert.Single(capabilities);
        Assert.Equal(CapabilityMode.Hidden, capability.Mode);
        Assert.Null(capability.Target);
    }

    [Fact]
    public void Resolver_requires_a_target_for_fixed_and_editable_properties() {
        var template = LoadClassicCameraTemplate();

        var fixedException = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                template,
                [Definition(new LogoSourceKey(3), CapabilityMode.Fixed)]));
        Assert.Contains("Logo slot 3", fixedException.Message, StringComparison.Ordinal);

        var editableException = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                template,
                [Definition(new LogoSourceKey(3), CapabilityMode.Editable)]));
        Assert.Contains("Logo slot 3", editableException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_resolves_editable_background_blur_with_a_normalized_range() {
        var capability = Assert.Single(new CapabilityResolver().Resolve(
            LoadClassicCameraTemplate(),
            [Definition(
                new BackgroundBlurKey(),
                CapabilityMode.Editable,
                minimum: 0m,
                maximum: 100m,
                step: 1m)]));

        Assert.Equal(CapabilityTargetKind.Background, capability.Target!.Kind);
        Assert.Equal(0m, capability.Minimum);
        Assert.Equal(100m, capability.Maximum);
        Assert.Equal(1m, capability.Step);
    }

    [Fact]
    public void Resolver_resolves_editable_info_bar_position_with_all_default_values() {
        var capabilities = new CapabilityResolver().Resolve(
            LoadClassicCameraTemplate(),
            [Definition(new InfoBarPositionKey(), CapabilityMode.Editable)]);

        var capability = Assert.Single(capabilities);
        Assert.Equal(CapabilityMode.Editable, capability.Mode);
        Assert.Equal(CanvasSide.Bottom, capability.Target!.Side);
        Assert.Equal(
            [CanvasSide.Top, CanvasSide.Right, CanvasSide.Bottom, CanvasSide.Left],
            capability.AllowedValues);
    }

    [Fact]
    public void Resolver_resolves_editable_info_bar_size_with_default_and_range() {
        var capabilities = new CapabilityResolver().Resolve(
            LoadClassicCameraTemplate(),
            [Definition(
                new InfoBarSizeKey(),
                CapabilityMode.Editable,
                minimum: 5m,
                maximum: 30m,
                step: 1m)]);

        var capability = Assert.Single(capabilities);
        Assert.Equal(CanvasSide.Bottom, capability.Target!.Side);
        Assert.Equal("bottom-info", capability.Target.InfoBarId);
        Assert.Equal(10m, capability.Target.DefaultPercent);
        Assert.Equal(5m, capability.Minimum);
        Assert.Equal(30m, capability.Maximum);
        Assert.Equal(1m, capability.Step);
    }

    [Fact]
    public void Resolver_rejects_info_bar_size_when_template_has_no_frame_info_bar() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadTemplate("minimal"),
                [Definition(
                    new InfoBarSizeKey(),
                    CapabilityMode.Editable,
                    minimum: 5m,
                    maximum: 30m,
                    step: 1m)]));

        Assert.Contains("does not contain an InfoBar placement", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_resolves_sidebar_width_as_the_uniform_frame_border_group() {
        var capabilities = new CapabilityResolver().Resolve(
            LoadClassicCameraTemplate(),
            [Definition(
                new SidebarWidthKey(),
                CapabilityMode.Editable,
                minimum: 0m,
                maximum: 10m,
                step: 1m)]);

        var capability = Assert.Single(capabilities);
        Assert.Equal(CapabilityTargetKind.FrameBorderGroup, capability.Target!.Kind);
        Assert.Null(capability.Target.Side);
        Assert.Null(capability.Target.InfoBarId);
        Assert.Equal(2m, capability.Target.DefaultPercent);
        Assert.Equal(0m, capability.Minimum);
        Assert.Equal(10m, capability.Maximum);
    }

    [Fact]
    public void Resolver_rejects_sidebar_width_when_it_names_an_info_bar_target() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [Definition(
                    new SidebarWidthKey(),
                    CapabilityMode.Editable,
                    targetInfoBarId: "bottom-info",
                    minimum: 0m,
                    maximum: 10m,
                    step: 1m)]));

        Assert.Contains("does not support targetInfoBarId", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_sidebar_width_when_the_template_has_no_border() {
        var template = LoadClassicCameraTemplate();
        template = new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = template.Id,
            Name = template.Name,
            Description = template.Description,
            Tags = template.Tags,
            Canvas = template.Canvas,
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.None },
                Right = template.Frame.Bottom,
                Bottom = new FrameSideSpec { Type = FrameSideType.None },
                Left = new FrameSideSpec { Type = FrameSideType.None },
            },
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
            Overlays = template.Overlays,
        };
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                template,
                [Definition(
                    new SidebarWidthKey(),
                    CapabilityMode.Editable,
                    minimum: 0m,
                    maximum: 10m,
                    step: 1m)]));

        Assert.Contains("does not contain a frame border side", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_a_percentage_range_with_invalid_bounds_or_step() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [Definition(
                    new InfoBarSizeKey(),
                    CapabilityMode.Editable,
                    minimum: 30m,
                    maximum: 10m,
                    step: 0m)]));

        Assert.Contains("must be less than maximum", exception.Message, StringComparison.Ordinal);
        Assert.Contains("step must be greater than zero", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_a_percentage_range_outside_engine_safe_range() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [Definition(
                    new InfoBarSizeKey(),
                    CapabilityMode.Editable,
                    minimum: 1m,
                    maximum: 41m,
                    step: 1m)]));

        Assert.Contains("application safe range", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_a_template_default_outside_the_declared_percentage_range() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [Definition(
                    new InfoBarSizeKey(),
                    CapabilityMode.Editable,
                    minimum: 11m,
                    maximum: 30m,
                    step: 1m)]));

        Assert.Contains("Template default percentage 10% is outside", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_allows_fixed_properties_without_runtime_override_support() {
        var capabilities = new CapabilityResolver().Resolve(
            LoadClassicCameraTemplate(),
            [Definition(new InfoBarPositionKey(), CapabilityMode.Fixed)]);

        Assert.Equal(CapabilityMode.Fixed, Assert.Single(capabilities).Mode);
    }

    [Fact]
    public void Resolver_rejects_duplicate_parsed_properties() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [
                    Definition(new LogoSourceKey(1), CapabilityMode.Fixed),
                    Definition(new LogoSourceKey(1), CapabilityMode.Hidden),
                ]));

        Assert.Contains("Duplicate capability property key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_rejects_a_logo_capability_when_the_template_has_no_logo_item_target() {
        var template = LoadClassicCameraTemplate();
        template.InfoBars[0].Items.RemoveAll(static item => item is LogoInfoBarItem);

        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                template,
                [Definition(new LogoSourceKey(1), CapabilityMode.Editable)]));

        Assert.Contains("Logo slot 1", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_uses_stable_logo_item_ids_when_items_are_reordered() {
        var template = LoadClassicCameraTemplate();
        template.InfoBars[0].Items.Reverse();

        var capabilities = new CapabilityResolver().Resolve(
            template,
            [
                Definition(new LogoSourceKey(1), CapabilityMode.Editable, allowAuto: true, allowNone: true),
                Definition(new LogoSourceKey(2), CapabilityMode.Editable, allowAuto: false, allowNone: true),
            ]);

        Assert.Equal("primary-logo", capabilities[0].Target!.ItemId);
        Assert.Equal("secondary-logo", capabilities[1].Target!.ItemId);
    }

    [Fact]
    public void Template_loader_returns_empty_capabilities_when_the_sidecar_is_missing() {
        var loader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());

        var directory = CreateTemporaryDirectory();
        try {
            var templatePath = Path.Combine(directory, "template.json");
            File.Copy(GetTemplatePath("minimal"), templatePath);

            var result = loader.LoadWithCapabilities(templatePath);

            Assert.Equal("minimal", result.Template.Id);
            Assert.Empty(result.Capabilities);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Template_loader_loads_the_classic_camera_sidecar_without_changing_template_v5() {
        var loader = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator());

        var result = loader.LoadWithCapabilities(GetTemplatePath("classic_camera"));

        Assert.Equal(5, result.Template.FormatVersion);
        Assert.Equal(24, result.Capabilities.Count);
        var capability = Assert.Single(result.Capabilities,
            capability => capability.PropertyKey is InfoBarPositionKey);
        Assert.Equal(CapabilityMode.Editable, capability.Mode);
        Assert.Equal(
            [CanvasSide.Top, CanvasSide.Right, CanvasSide.Bottom, CanvasSide.Left],
            capability.AllowedValues);

        var logo1 = Assert.Single(result.Capabilities,
            capability => capability.PropertyKey is LogoSourceKey { Slot: 1 });
        Assert.True(logo1.AllowAuto);
        Assert.True(logo1.AllowNone);

        var logo2 = Assert.Single(result.Capabilities,
            capability => capability.PropertyKey is LogoSourceKey { Slot: 2 });
        Assert.False(logo2.AllowAuto);
        Assert.True(logo2.AllowNone);

        var size = Assert.Single(result.Capabilities,
            capability => capability.PropertyKey is InfoBarSizeKey);
        Assert.Equal(CanvasSide.Bottom, size.Target!.Side);
        Assert.Equal("bottom-info", size.Target.InfoBarId);
        Assert.Equal(10m, size.Target.DefaultPercent);
        Assert.Equal(0m, size.Minimum);
        Assert.Equal(30m, size.Maximum);
        Assert.Equal(1m, size.Step);

        var contentCapabilities = result.Capabilities
            .Where(capability => capability.PropertyKey is ContentSourceKey)
            .ToArray();
        Assert.Equal(4, contentCapabilities.Length);
        var shootingParams = Assert.Single(contentCapabilities, capability =>
            capability.Target?.LeafId == "shooting-params");
        Assert.Equal("shooting-metadata", shootingParams.Target!.CombinationItemId);
        Assert.Equal(
            [
                "camera.model",
                "lens.model",
                "exposure.focalLength",
                "exposure.focalLength35mm",
                "exposure.aperture",
                "exposure.shutterSpeed",
                "exposure.iso",
                "exposure.compensation",
                "capture.dateTimeOriginal",
                "exposure.mode",
                "exposure.meteringMode",
                "color.whiteBalance",
            ],
            shootingParams.AllowedMetadataFields);
        Assert.True(shootingParams.AllowMetadataField);
        Assert.True(shootingParams.AllowLiteralText);
        Assert.True(shootingParams.AllowPreset);
        Assert.True(shootingParams.AllowCustomTemplate);
        Assert.False(shootingParams.AllowDisable);

        Assert.All(contentCapabilities, contentCapability => {
            Assert.Equal(shootingParams.AllowedMetadataFields, contentCapability.AllowedMetadataFields);
            Assert.True(contentCapability.AllowMetadataField);
            Assert.True(contentCapability.AllowLiteralText);
            Assert.True(contentCapability.AllowPreset);
            Assert.True(contentCapability.AllowCustomTemplate);
            Assert.False(contentCapability.AllowDisable);
        });

        var sidebar = Assert.Single(result.Capabilities,
            capability => capability.PropertyKey is SidebarWidthKey);
        Assert.Equal(CapabilityTargetKind.FrameBorderGroup, sidebar.Target!.Kind);
        Assert.Equal(2m, sidebar.Target.DefaultPercent);
        Assert.Equal(0m, sidebar.Minimum);
        Assert.Equal(10m, sidebar.Maximum);
        Assert.Equal(1m, sidebar.Step);
    }

    [Theory]
    [InlineData("""["top", "top"]""", "Duplicate InfoBar position")]
    [InlineData("""["top", "center"]""", "Unknown InfoBar position: center")]
    [InlineData("""[]""", "requires at least one allowed value")]
    public void Loader_rejects_invalid_info_bar_position_allowed_values(
        string allowedValues,
        string expectedMessage) {
        var directory = CreateTemporaryDirectory();
        try {
            var json = "{\"formatVersion\":1,\"properties\":[{\"key\":\"infoBar.position\","
                + "\"mode\":\"editable\",\"allowedValues\":" + allowedValues + "}]}";
            File.WriteAllText(Path.Combine(directory, "capabilities.json"), json);

            var result = new CapabilityLoader().Load(directory);

            Assert.Equal(CapabilityLoadStatus.ValidationFailed, result.Status);
            Assert.Contains(result.Errors, error => error.Message.Contains(expectedMessage, StringComparison.Ordinal));
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    [Fact]
    public void Resolver_rejects_a_current_info_bar_position_outside_allowed_values() {
        var exception = Assert.Throws<CapabilityResolutionException>(
            () => new CapabilityResolver().Resolve(
                LoadClassicCameraTemplate(),
                [Definition(
                    new InfoBarPositionKey(),
                    CapabilityMode.Editable,
                    [CanvasSide.Top, CanvasSide.Left])]));

        Assert.Contains("not included in allowedValues", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Template_loader_reports_template_capability_path_and_property_on_configuration_error() {
        var directory = CreateTemporaryDirectory();
        try {
            var templatePath = Path.Combine(directory, "template.json");
            var capabilityPath = Path.Combine(directory, "capabilities.json");
            File.Copy(GetTemplatePath("minimal"), templatePath);
            File.WriteAllText(
                capabilityPath,
                """
                {
                  "formatVersion": 1,
                  "properties": [
                    { "key": "logo.3.magicScale", "mode": "editable" }
                  ]
                }
                """);

            var loader = new TemplateLoader(
                new TemplateJsonSerializer(),
                new WatermarkTemplateValidator());
            var exception = Assert.Throws<TemplateLoadException>(
                () => loader.LoadWithCapabilities(templatePath));

            Assert.Contains("Template 'minimal'", exception.Message, StringComparison.Ordinal);
            Assert.Contains(capabilityPath, exception.Message, StringComparison.Ordinal);
            Assert.Contains("logo.3.magicScale", exception.Message, StringComparison.Ordinal);
        }
        finally {
            DeleteTemporaryDirectory(directory);
        }
    }

    private static CapabilityDefinition Definition(
        WatermarkPropertyKey propertyKey,
        CapabilityMode mode,
        IReadOnlyList<CanvasSide>? allowedValues = null,
        bool? allowAuto = null,
        bool? allowNone = null,
        string? targetInfoBarId = null,
        decimal? minimum = null,
        decimal? maximum = null,
        decimal? step = null) {
        return new CapabilityDefinition {
            PropertyKey = propertyKey,
            Mode = mode,
            AllowedValues = allowedValues,
            TargetInfoBarId = targetInfoBarId,
            Minimum = minimum,
            Maximum = maximum,
            Step = step,
            AllowAuto = allowAuto,
            AllowNone = allowNone,
        };
    }

    private static WatermarkTemplate MoveClassicInfoBarToRight() {
        var template = LoadClassicCameraTemplate();
        return new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = template.Id,
            Name = template.Name,
            Description = template.Description,
            Tags = template.Tags,
            Canvas = template.Canvas,
            Frame = new FrameDefinition {
                Top = template.Frame.Top,
                Right = template.Frame.Bottom,
                Bottom = template.Frame.Right,
                Left = template.Frame.Left,
            },
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
            Overlays = template.Overlays,
        };
    }

    private static WatermarkTemplate LoadClassicCameraTemplate() {
        return new TemplateJsonSerializer().Deserialize(
            File.ReadAllText(GetTemplatePath("classic_camera")));
    }

    private static WatermarkTemplate LoadTemplate(string templateDirectory) {
        return new TemplateJsonSerializer().Deserialize(
            File.ReadAllText(GetTemplatePath(templateDirectory)));
    }

    private static string GetTemplatePath(string templateDirectory) {
        return Path.Combine(AppContext.BaseDirectory, "templates", templateDirectory, "template.json");
    }

    private static string CreateTemporaryDirectory() {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "Watermark Capability Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteTemporaryDirectory(string directory) {
        if (Directory.Exists(directory)) {
            Directory.Delete(directory, recursive: true);
        }
    }
}
