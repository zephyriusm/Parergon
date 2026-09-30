using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class SourceSizeTemplateContractTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly WatermarkTemplateValidator _validator = new();

    [Fact]
    public void Impression_preset_preserves_source_size_settings_in_effective_template_and_saved_child() {
        var loaded = new TemplateLoader(_serializer, _validator).LoadWithCapabilities(PresetPath());
        var restored = _serializer.Deserialize(_serializer.Serialize(loaded.Template));
        var effective = new EffectiveTemplateBuilder(_validator).Build(restored);
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "My impression", loaded.Template.Id,
            restored, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var saved = storage.Deserialize(storage.Serialize(document));

        Assert.Empty(_validator.Validate(restored));
        Assert.Equal(6, restored.FormatVersion);
        Assert.Equal(_serializer.Serialize(restored), _serializer.Serialize(saved.BaseTemplateSnapshot));
        Assert.Equal(document.PresetRevision, saved.PresetRevision);
        Assert.Equal(5m, effective.Canvas.FixedLayout!.SourceSize!.BorderPercent);
        Assert.Equal(70m, Assert.IsType<LogoInfoBarItem>(restored.InfoBars[0].Items[0]).LogoHeightLogical);
        Assert.All(restored.InfoBars[0].Items.OfType<IconInfoBarItem>(), icon => Assert.Equal(80m, icon.HeightLogical));
        Assert.Equal(2m, restored.Canvas.FixedLayout!.InfoLayout!.LogoGapMultiplier);
        Assert.Equal(50m, restored.Canvas.FixedLayout.InfoLayout.LogoCenterXPercent);
        Assert.Equal(50m, effective.Canvas.FixedLayout.InfoLayout!.LogoCenterXPercent);
    }

    [Fact]
    public void Empty_source_size_options_use_the_documented_defaults() {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!["sourceSize"] = new JsonObject();

        var restored = _serializer.Deserialize(root.ToJsonString());
        var settings = restored.Canvas.FixedLayout!.SourceSize!;

        Assert.Empty(_validator.Validate(restored));
        Assert.Equal(5m, settings.BorderPercent);
        Assert.Equal(6m, settings.LandscapeRightBorderPercent);
        Assert.Equal(11m, settings.PortraitRightBorderPercent);
        Assert.Equal(6m, settings.InfoPaddingPercent);
        Assert.Equal(40m, settings.MinimumInfoWidthPercent);
        Assert.Equal(8m, settings.RowPitchPercent);
        Assert.Equal(6m, settings.ItemGapPercent);
        Assert.Equal(3m, settings.MaxDesignWidthToPhotoHeight);
        Assert.Equal(1.05m, settings.MinimumLandscapeRatio);
    }

    [Fact]
    public void Legacy_fixed_canvas_child_keeps_its_baseline_hash_without_source_size() {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!.AsObject().Remove("sourceSize");
        root["canvas"]!["fixedLayout"]!["infoLayout"]!.AsObject().Remove("logoCenterXPercent");
        var template = _serializer.Deserialize(root.ToJsonString());
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Existing impression", template.Id,
            template, ResolvedCapabilitySet.Empty, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var legacyOptions = LegacySnapshotOptions();
        var baseline = JsonSerializer.Serialize(new {
            document.BaseTemplateSnapshot, document.CapabilitiesSnapshot, document.DefaultsSnapshot,
        }, legacyOptions);
        var oldHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(baseline)));
        var oldDocument = JsonSerializer.Serialize(document with { PresetRevision = oldHash }, legacyOptions);

        var restored = storage.Deserialize(oldDocument);

        Assert.Equal(oldHash, document.PresetRevision);
        Assert.Equal(oldHash, restored.PresetRevision);
        Assert.Null(restored.BaseTemplateSnapshot.Canvas.FixedLayout!.SourceSize);
        Assert.DoesNotContain("sourceSize", storage.Serialize(restored), StringComparison.Ordinal);
        Assert.DoesNotContain("sourceSize", _serializer.Serialize(template), StringComparison.Ordinal);
        Assert.Null(restored.BaseTemplateSnapshot.Canvas.FixedLayout.InfoLayout!.LogoCenterXPercent);
        Assert.DoesNotContain("logoCenterXPercent", storage.Serialize(restored), StringComparison.Ordinal);
        Assert.DoesNotContain("logoCenterXPercent", _serializer.Serialize(template), StringComparison.Ordinal);
    }

    [Fact]
    public void Existing_source_size_child_keeps_its_baseline_hash_without_a_logo_anchor() {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!["infoLayout"]!.AsObject().Remove("logoCenterXPercent");
        var template = _serializer.Deserialize(root.ToJsonString());
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Existing source-size impression", template.Id,
            template, ResolvedCapabilitySet.Empty, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var legacyOptions = LegacySnapshotOptions(includeSourceSize: true);
        var baseline = JsonSerializer.Serialize(new {
            document.BaseTemplateSnapshot, document.CapabilitiesSnapshot, document.DefaultsSnapshot,
        }, legacyOptions);
        var oldHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(baseline)));
        var oldDocument = JsonSerializer.Serialize(document with { PresetRevision = oldHash }, legacyOptions);

        var restored = storage.Deserialize(oldDocument);

        Assert.Equal(oldHash, document.PresetRevision);
        Assert.Equal(oldHash, restored.PresetRevision);
        Assert.NotNull(restored.BaseTemplateSnapshot.Canvas.FixedLayout!.SourceSize);
        Assert.Null(restored.BaseTemplateSnapshot.Canvas.FixedLayout.InfoLayout!.LogoCenterXPercent);
        Assert.DoesNotContain("logoCenterXPercent", storage.Serialize(restored), StringComparison.Ordinal);
        Assert.DoesNotContain("logoCenterXPercent", _serializer.Serialize(template), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(101)]
    public void Logo_center_anchor_must_be_strictly_inside_the_information_region(int centerPercent) {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!["infoLayout"]!["logoCenterXPercent"] = centerPercent;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == "$.canvas.fixedLayout.infoLayout.logoCenterXPercent");
    }

    [Theory]
    [InlineData("borderPercent", -1)]
    [InlineData("borderPercent", 26)]
    [InlineData("landscapeRightBorderPercent", -1)]
    [InlineData("landscapeRightBorderPercent", 51)]
    [InlineData("portraitRightBorderPercent", -1)]
    [InlineData("portraitRightBorderPercent", 51)]
    [InlineData("infoPaddingPercent", -1)]
    [InlineData("infoPaddingPercent", 51)]
    [InlineData("minimumInfoWidthPercent", 0)]
    [InlineData("minimumInfoWidthPercent", 201)]
    [InlineData("rowPitchPercent", 0)]
    [InlineData("rowPitchPercent", 51)]
    [InlineData("itemGapPercent", -1)]
    [InlineData("itemGapPercent", 101)]
    [InlineData("maxDesignWidthToPhotoHeight", 0)]
    [InlineData("maxDesignWidthToPhotoHeight", 11)]
    [InlineData("minimumLandscapeRatio", 1)]
    [InlineData("minimumLandscapeRatio", 4)]
    public void Validator_rejects_options_outside_supported_ranges(string property, int value) {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!["sourceSize"]![property] = value;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == $"$.canvas.fixedLayout.sourceSize.{property}");
    }

    [Fact]
    public void Oversized_source_size_option_is_reported_without_arithmetic_overflow() {
        var root = LoadPresetNode();
        root["canvas"]!["fixedLayout"]!["sourceSize"]!["borderPercent"] = decimal.MaxValue;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == "$.canvas.fixedLayout.sourceSize.borderPercent");
    }

    [Theory]
    [InlineData("missing-positioning", "$.canvas.fixedLayout.infoLayout")]
    [InlineData("row-span", "$.infoBars[0].items[1].rowSpan")]
    [InlineData("logo-in-parameters", "$.infoBars[0].items[0].row")]
    [InlineData("icon-before-parameters", "$.infoBars[0].items[1].row")]
    [InlineData("unsupported-content", "$.infoBars[0].items[1]")]
    public void Validator_rejects_unsupported_source_size_structure(string change, string expectedPath) {
        var root = LoadPresetNode();
        var items = root["infoBars"]![0]!["items"]!.AsArray();
        switch (change) {
            case "missing-positioning": root["canvas"]!["fixedLayout"]!.AsObject().Remove("infoLayout"); break;
            case "row-span": items[1]!["rowSpan"] = 2; break;
            case "logo-in-parameters": items[0]!["row"] = 1; break;
            case "icon-before-parameters": items[1]!["row"] = 0; break;
            case "unsupported-content":
                items[1] = JsonNode.Parse("""
                    {"type":"divider","id":"divider","order":0,"row":1,"column":"left",
                     "visualScale":0.7,"thicknessScale":0.1,"color":"#FFFFFFFF"}
                    """);
                break;
        }

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == expectedPath);
    }

    [Fact]
    public void Multiple_values_or_icons_in_one_source_size_row_are_rejected() {
        foreach (var itemIndex in new[] { 1, 2 }) {
            var root = LoadPresetNode();
            var items = root["infoBars"]![0]!["items"]!.AsArray();
            var duplicate = items[itemIndex]!.DeepClone();
            duplicate["id"] = "duplicate-item";
            duplicate["order"] = 10;
            items.Add(duplicate);

            var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

            Assert.Contains(errors, error => error.Path == $"$.infoBars[0].items[{items.Count - 1}].row");
        }
    }

    [Fact]
    public void Optional_hidden_items_and_multiline_values_remain_valid() {
        var root = LoadPresetNode();
        var items = root["infoBars"]![0]!["items"]!.AsArray();
        items[0]!["optional"] = true;
        items[0]!["active"] = false;
        items[2]!["optional"] = true;
        items[2]!["active"] = false;
        items[4]!["content"] = JsonSerializer.SerializeToNode(new TextContent {
            Segments = [new LiteralText { Value = "1/125\nCustom exposure" }],
        }, TemplateJsonSerializer.Options);

        var template = _serializer.Deserialize(root.ToJsonString());

        Assert.Empty(_validator.Validate(template));
        _ = new EffectiveTemplateBuilder(_validator).Build(template);
    }

    private static JsonSerializerOptions LegacySnapshotOptions(bool includeSourceSize = false) {
        // Model the serialized shape before source-size layout existed so a
        // missing WhenWritingNull annotation cannot silently rewrite hashes.
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(typeInfo => {
            if (typeInfo.Type == typeof(FixedCanvasLayout) && !includeSourceSize) {
                var sourceSize = typeInfo.Properties.Single(property => property.Name == "sourceSize");
                typeInfo.Properties.Remove(sourceSize);
            }
            if (typeInfo.Type == typeof(FixedInfoLayout)) {
                var logoAnchor = typeInfo.Properties.Single(property => property.Name == "logoCenterXPercent");
                typeInfo.Properties.Remove(logoAnchor);
            }
        });
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) {
            WriteIndented = true, TypeInfoResolver = resolver,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new UserTemplateIntensityConverter());
        options.Converters.Add(new UserTemplateLogoSourceConverter());
        options.Converters.Add(new UserTemplateLogoSlotConverter());
        return options;
    }

    private static JsonNode LoadPresetNode() => JsonNode.Parse(File.ReadAllText(PresetPath()))!;

    private static string PresetPath() => Path.Combine(AppContext.BaseDirectory, "templates", "impression_frame", "template.json");
}
