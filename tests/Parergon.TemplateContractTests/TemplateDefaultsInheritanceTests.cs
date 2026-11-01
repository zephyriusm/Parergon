using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateDefaultsInheritanceTests {
    [Theory]
    [InlineData("minimal")]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    [InlineData("impression_frame")]
    [InlineData("overlay_frame")]
    public void Compact_templates_have_the_same_canonical_definition_as_the_original_explicit_defaults(string directory) {
        var compact = LoadRoot(directory);
        var explicitDefaults = (JsonObject)compact.DeepClone();
        var background = explicitDefaults["background"]!.AsObject();
        if (!background.ContainsKey("mode")) {
            background["mode"] = "white";
        }
        background["blur"] = 50;
        explicitDefaults["metadataDefaults"] = new JsonObject { ["onMissing"] = "hide" };
        // All remaining structure, IDs, fonts and non-default layout values stay untouched.
        var baseline = JsonSerializer.Deserialize<WatermarkTemplate>(explicitDefaults.ToJsonString(),
            TemplateJsonSerializer.Options)!;
        var serializer = new TemplateJsonSerializer(new ApplicationConfigurationService(null, null));
        var inherited = serializer.Deserialize(compact.ToJsonString());

        Assert.Equal(serializer.Serialize(baseline), serializer.Serialize(inherited));
        Assert.Empty(new WatermarkTemplateValidator().Validate(inherited));
    }

    [Fact]
    public void Partial_background_metadata_and_infobar_nodes_inherit_only_missing_optional_values() {
        var serializer = CreateConfiguredSerializer();
        var root = LoadRoot("classic_camera");
        root["background"] = new JsonObject { ["mode"] = "blurry" };
        root["metadataDefaults"] = new JsonObject();
        var bar = root["infoBars"]![0]!.AsObject();
        foreach (var property in new[] { "backgroundColor", "defaultFontId", "itemGapLogical",
                     "rowGapLogical", "logoBaseScale", "logoScalePercent", "autoForeground" }) {
            bar.Remove(property);
        }

        var template = serializer.Deserialize(root.ToJsonString());
        var inherited = Assert.Single(template.InfoBars);

        Assert.Equal(BackgroundMode.Blurry, template.Background!.Mode);
        Assert.Equal(73, template.Background.Blur);
        Assert.Equal(MissingMetadataBehavior.Fallback, template.MetadataDefaults.OnMissing);
        Assert.Equal(ArgbColor.Parse("#FF112233"), inherited.BackgroundColor);
        Assert.Equal("font.eb-garamond.regular", inherited.DefaultFontId);
        Assert.Equal(9m, inherited.ItemGapLogical);
        Assert.Equal(11m, inherited.RowGapLogical);
        Assert.Equal(1.25m, inherited.LogoBaseScale);
        Assert.Equal(12m, inherited.LogoScalePercent);
        Assert.True(inherited.AutoForeground);
    }

    [Fact]
    public void Configuration_does_not_introduce_version_seven_logo_fields_into_older_templates() {
        var root = LoadRoot("overlay_frame");
        root["metadataDefaults"] = new JsonObject { ["onMissing"] = "hide" };

        var template = CreateConfiguredSerializer().Deserialize(root.ToJsonString());
        var bar = Assert.Single(template.InfoBars);

        Assert.Null(bar.LogoBaseScale);
        Assert.Null(bar.LogoScalePercent);
        Assert.Empty(new WatermarkTemplateValidator().Validate(template));
    }

    [Fact]
    public void Explicit_zero_false_and_legal_null_values_override_application_defaults() {
        var root = LoadRoot("classic_camera");
        root["background"] = new JsonObject { ["mode"] = "white", ["blur"] = 0 };
        root["metadataDefaults"] = new JsonObject { ["onMissing"] = "hide" };
        var bar = root["infoBars"]![0]!.AsObject();
        bar["backgroundColor"] = null;
        bar["defaultFontId"] = null;
        bar["itemGapLogical"] = 0;
        bar["rowGapLogical"] = 0;
        bar["logoBaseScale"] = null;
        bar["logoScalePercent"] = 0;
        bar["autoForeground"] = false;

        var template = CreateConfiguredSerializer().Deserialize(root.ToJsonString());
        var explicitValues = Assert.Single(template.InfoBars);

        Assert.Equal(BackgroundMode.White, template.Background!.Mode);
        Assert.Equal(0, template.Background.Blur);
        Assert.Equal(MissingMetadataBehavior.Hide, template.MetadataDefaults.OnMissing);
        Assert.Null(explicitValues.BackgroundColor);
        Assert.Null(explicitValues.DefaultFontId);
        Assert.Equal(0m, explicitValues.ItemGapLogical);
        Assert.Equal(0m, explicitValues.RowGapLogical);
        Assert.Null(explicitValues.LogoBaseScale);
        Assert.Equal(0m, explicitValues.LogoScalePercent);
        Assert.False(explicitValues.AutoForeground);
    }

    [Fact]
    public void Nullable_background_and_border_values_remain_available_to_saved_defaults() {
        var root = LoadRoot("minimal");
        root.Remove("background");
        var top = root["frame"]!["top"]!.AsObject();
        top.Remove("percent");
        top.Remove("color");
        var serializer = CreateConfiguredSerializer();

        var template = serializer.Deserialize(root.ToJsonString());

        Assert.Null(template.Background);
        Assert.Null(template.Frame.Top.Percent);
        Assert.Null(template.Frame.Top.Color);
        root["background"] = null;
        top["percent"] = null;
        top["color"] = null;
        template = serializer.Deserialize(root.ToJsonString());
        Assert.Null(template.Background);
        Assert.Null(template.Frame.Top.Percent);
        Assert.Null(template.Frame.Top.Color);
    }

    [Theory]
    [InlineData("canvas")]
    [InlineData("frame")]
    [InlineData("top")]
    [InlineData("type")]
    public void Defaults_never_create_missing_required_template_structure(string missing) {
        var root = LoadRoot("minimal");
        if (missing == "top") {
            root["frame"]!.AsObject().Remove("top");
        } else if (missing == "type") {
            root["frame"]!["top"]!.AsObject().Remove("type");
        } else {
            root.Remove(missing);
        }

        Assert.Throws<JsonException>(() => CreateConfiguredSerializer().Deserialize(root.ToJsonString()));
    }

    [Fact]
    public void Static_snapshot_options_do_not_apply_current_configuration_defaults() {
        var root = LoadRoot("classic_camera");
        root["background"] = new JsonObject { ["mode"] = "blurry" };
        root["infoBars"]![0]!.AsObject().Remove("rowGapLogical");
        var configured = CreateConfiguredSerializer().Deserialize(root.ToJsonString());

        var snapshot = JsonSerializer.Deserialize<WatermarkTemplate>(root.ToJsonString(), TemplateJsonSerializer.Options)!;

        Assert.Equal(73, configured.Background!.Blur);
        Assert.Equal(11m, Assert.Single(configured.InfoBars).RowGapLogical);
        Assert.Equal(50, snapshot.Background!.Blur);
        Assert.Equal(0m, Assert.Single(snapshot.InfoBars).RowGapLogical);
    }

    private static TemplateJsonSerializer CreateConfiguredSerializer() {
        var directory = Path.Combine(Path.GetTempPath(), "ParergonTemplateDefaults", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var defaultsPath = Path.Combine(directory, "defaults.json");
        File.WriteAllText(defaultsPath, """
            {
              "schemaVersion": 1,
              "templateDefaults": {
                "borderPercent": 7,
                "borderColor": "#FF112233",
                "background": { "mode": "black", "blur": 73 },
                "metadataDefaults": { "onMissing": "fallback" },
                "infoBar": {
                  "backgroundColor": "#FF112233", "defaultFontId": "font.eb-garamond.regular",
                  "itemGapLogical": 9, "rowGapLogical": 11, "logoBaseScale": 1.25,
                  "logoScalePercent": 12, "autoForeground": true
                }
              }
            }
            """);
        var configuration = new ApplicationConfigurationService(defaultsPath, null);
        Assert.Empty(configuration.Warnings);
        return new TemplateJsonSerializer(configuration);
    }

    private static JsonObject LoadRoot(string directory) => JsonNode.Parse(File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "fixtures", "legacy_templates", directory, "template.json")))!.AsObject();
}
