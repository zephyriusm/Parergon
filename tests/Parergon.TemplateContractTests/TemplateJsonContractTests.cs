using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateJsonContractTests
{
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly WatermarkTemplateValidator _validator = new();

    [Theory]
    [InlineData("minimal", 5)]
    [InlineData("classic_camera", 7)]
    public void Template_json_deserializes_and_passes_domain_validation(string templateDirectory, int expectedVersion)
    {
        var template = DeserializeTemplate(templateDirectory);

        Assert.Equal(expectedVersion, template.FormatVersion);
        Assert.Equal(VisualReference.LongEdge, template.Canvas.VisualReference);
        Assert.Empty(_validator.Validate(template));
    }

    [Fact]
    public void Missing_background_uses_white_and_blur_fifty_when_resolved()
    {
        var root = LoadRoot("minimal");
        root.Remove("background");

        var template = _serializer.Deserialize(root.ToJsonString());
        Assert.Null(template.Background);
        Assert.Empty(_validator.Validate(template));

        var effective = new EffectiveTemplateBuilder(_validator).Build(template);
        Assert.Equal(BackgroundMode.White, effective.Background.Mode);
        Assert.Equal(NormalizedIntensity.FromPercent(50m), effective.Background.Blur);
    }

    [Fact]
    public void Background_round_trips_logical_mode_and_blur_values()
    {
        var root = LoadRoot("minimal");
        root["background"] = new JsonObject {
            ["mode"] = "blurry",
            ["blur"] = 75,
        };

        var template = _serializer.Deserialize(root.ToJsonString());
        Assert.Equal(BackgroundMode.Blurry, template.Background!.Mode);
        Assert.Equal(75, template.Background.Blur);
        Assert.Empty(_validator.Validate(template));

        var serialized = JsonNode.Parse(_serializer.Serialize(template))!.AsObject();
        var background = serialized["background"]!.AsObject();
        Assert.Equal("blurry", background["mode"]!.GetValue<string>());
        Assert.Equal(75, background["blur"]!.GetValue<int>());
    }

    [Fact]
    public void Classic_camera_uses_right_combination_and_default_single_logo()
    {
        var template = DeserializeTemplate("classic_camera");
        var infoBar = Assert.Single(template.InfoBars);
        var lensModel = Assert.IsType<TextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "lens-model"));
        var cameraModel = Assert.IsType<TextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "camera-model"));
        var combination = Assert.IsType<CombinationInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "shooting-metadata"));
        var divider = Assert.IsType<DividerInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "metadata-divider"));
        var primary = Assert.IsType<LogoInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "primary-logo"));
        var connector = Assert.IsType<ConnectorInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "logo-connector"));
        var secondary = Assert.IsType<LogoInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "secondary-logo"));

        Assert.Equal(FrameSideType.InfoBar, template.Frame.Bottom.Type);
        Assert.Equal(infoBar.Id, template.Frame.Bottom.InfoBarId);
        Assert.Equal(12m, infoBar.ItemGapLogical);
        Assert.Equal(InfoBarColumn.Left, lensModel.Column);
        Assert.Equal(0u, lensModel.Row);
        Assert.Equal("lens.model", Assert.IsType<MetadataField>(lensModel.Content.Segments.Single()).Source);
        Assert.Equal(InfoBarColumn.Left, cameraModel.Column);
        Assert.Equal(1u, cameraModel.Row);
        Assert.Equal("camera.model", Assert.IsType<MetadataField>(cameraModel.Content.Segments.Single()).Source);
        Assert.Equal(CombinationDirection.Vertical, combination.Direction);
        Assert.Equal(CombinationHorizontalAlignment.Start, combination.HorizontalAlignment);
        Assert.Equal(2m, combination.RowGapLogical);
        Assert.Equal(2u, combination.RowSpan);
        Assert.Equal(100u, combination.Order);
        Assert.Equal(200u, divider.Order);
        Assert.Equal(300u, primary.Order);
        Assert.Equal(400u, connector.Order);
        Assert.Equal(500u, secondary.Order);
        Assert.Collection(
            combination.Items,
            item => Assert.Equal("shooting-params", item.Id),
            item => Assert.Equal("shoot-time", item.Id));
        Assert.Equal(InfoBarColumn.Right, primary.Column);
        Assert.Equal("brand.nikon", primary.AssetId);
        Assert.Null(primary.LogoHeightLogical);
        Assert.Equal(0m, infoBar.LogoScalePercent);
        Assert.Equal(.70m, divider.VisualScale);
        Assert.Equal(.0126m, divider.ThicknessScale);
        Assert.Equal("×", connector.Symbol);
        Assert.True(connector.Optional);
        Assert.False(connector.Active);
        Assert.True(secondary.Optional);
        Assert.False(secondary.Active);
        Assert.Null(secondary.AssetId);
    }

    [Fact]
    public void Serializer_round_trips_the_classic_camera_template_as_v7_without_legacy_logo_asset_shape()
    {
        var template = DeserializeTemplate("classic_camera");

        var serialized = _serializer.Serialize(template);
        var restored = _serializer.Deserialize(serialized);
        var primary = Assert.IsType<LogoInfoBarItem>(
            restored.InfoBars.Single().Items.Single(item => item.Id == "primary-logo"));
        var root = JsonNode.Parse(serialized)!.AsObject();
        var primaryJson = FindItem(root, "primary-logo");

        Assert.Equal(7, restored.FormatVersion);
        Assert.True(Assert.Single(restored.InfoBars).AutoForeground);
        Assert.Equal("brand.nikon", primary.AssetId);
        Assert.True(primaryJson.ContainsKey("assetId"));
        Assert.False(primaryJson.ContainsKey("asset"));
        Assert.False(primaryJson.ContainsKey("intrinsicSize"));
        Assert.False(primaryJson.ContainsKey("logoHeightLogical"));
        Assert.Empty(_validator.Validate(restored));
    }

    [Fact]
    public void Serializer_rejects_unknown_properties_and_legacy_logo_asset_payload()
    {
        var unknownRoot = LoadRoot("minimal");
        unknownRoot["unsupportedProperty"] = true;

        Assert.Throws<JsonException>(() => _serializer.Deserialize(unknownRoot.ToJsonString()));

        var legacyRoot = LoadRoot("classic_camera");
        var primary = FindItem(legacyRoot, "primary-logo");
        primary["asset"] = new JsonObject {
            ["id"] = "brand.nikon",
            ["kind"] = "logo",
            ["intrinsicSize"] = new JsonObject {
                ["widthPx"] = 2500,
                ["heightPx"] = 1250,
            },
        };

        Assert.Throws<JsonException>(() => _serializer.Deserialize(legacyRoot.ToJsonString()));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    public void Serializer_rejects_old_template_versions_as_explicit_manual_migration_required(int version)
    {
        var root = LoadRoot("minimal");
        root["formatVersion"] = version;

        var exception = Assert.Throws<TemplateSchemaVersionMismatchException>(
            () => _serializer.Deserialize(root.ToJsonString()));

        Assert.Contains("schema/version mismatch", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Only version 5, 6 or 7", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Serializer_requires_explicit_outer_grid_placement_fields()
    {
        var root = LoadRoot("classic_camera");
        FindItem(root, "shooting-metadata").Remove("order");

        Assert.Throws<JsonException>(() => _serializer.Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Validator_requires_asset_id_for_active_secondary_but_not_auto_primary()
    {
        var root = LoadRoot("classic_camera");
        FindItem(root, "primary-logo").Remove("assetId");
        Assert.Empty(_validator.Validate(_serializer.Deserialize(root.ToJsonString())));
        FindItem(root, "secondary-logo")["active"] = true;
        var invalid = _serializer.Deserialize(root.ToJsonString());
        var error = Assert.Single(_validator.Validate(invalid));
        Assert.Equal("$.infoBars[0].items[6].assetId", error.Path);

        var valid = DeserializeTemplate("classic_camera");
        Assert.Empty(_validator.Validate(valid));
    }

    [Fact]
    public void Validator_rejects_inactive_required_items_and_duplicate_right_order()
    {
        var inactiveRoot = LoadRoot("classic_camera");
        FindItem(inactiveRoot, "primary-logo")["active"] = false;
        var inactive = _serializer.Deserialize(inactiveRoot.ToJsonString());
        var inactiveError = Assert.Single(_validator.Validate(inactive));
        Assert.Equal("$.infoBars[0].items[4].active", inactiveError.Path);

        var duplicateRoot = LoadRoot("classic_camera");
        FindItem(duplicateRoot, "metadata-divider")["order"] = 100;
        var duplicate = _serializer.Deserialize(duplicateRoot.ToJsonString());
        var duplicateError = Assert.Single(_validator.Validate(duplicate));
        Assert.Equal("$.infoBars[0].items[3].order", duplicateError.Path);
    }

    [Fact]
    public void Validator_rejects_invalid_combination_gap_and_legacy_font_fields()
    {
        var gapRoot = LoadRoot("classic_camera");
        FindItem(gapRoot, "shooting-metadata")["rowGapLogical"] = -1;
        var invalidGap = _serializer.Deserialize(gapRoot.ToJsonString());
        var gapError = Assert.Single(_validator.Validate(invalidGap));
        Assert.Equal("$.infoBars[0].items[2].rowGapLogical", gapError.Path);

        var fontRoot = LoadRoot("classic_camera");
        var combination = FindItem(fontRoot, "shooting-metadata");
        var font = combination["items"]![0]!["font"]!.AsObject();
        font["family"] = "Roboto";
        font["weight"] = 700;

        Assert.Throws<JsonException>(() => _serializer.Deserialize(fontRoot.ToJsonString()));
    }

    private WatermarkTemplate DeserializeTemplate(string templateDirectory)
    {
        return _serializer.Deserialize(File.ReadAllText(GetTemplatePath(templateDirectory)));
    }

    private static JsonObject LoadRoot(string templateDirectory)
    {
        return JsonNode.Parse(File.ReadAllText(GetTemplatePath(templateDirectory)))!.AsObject();
    }

    private static JsonObject FindItem(JsonObject root, string id)
    {
        return root["infoBars"]![0]!["items"]!
            .AsArray()
            .Select(node => node!.AsObject())
            .Single(item => string.Equals(item["id"]!.GetValue<string>(), id, StringComparison.Ordinal));
    }

    private static string GetTemplatePath(string templateDirectory)
    {
        return Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateDirectory, "template.json");
    }
}
