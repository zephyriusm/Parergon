using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentSizedTemplateContractTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly WatermarkTemplateValidator _validator = new();

    [Fact]
    public void Impression_layout_and_standard_styles_round_trip_through_effective_template_and_saved_child() {
        var loaded = LoadPreset();
        var restored = _serializer.Deserialize(_serializer.Serialize(loaded.Template));
        var effective = new EffectiveTemplateBuilder(_validator).Build(restored);
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "My impression", loaded.Template.Id,
            restored, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var saved = storage.Deserialize(storage.Serialize(document));

        Assert.Empty(_validator.Validate(restored));
        Assert.Equal(7, restored.FormatVersion);
        Assert.Equal(_serializer.Serialize(restored), _serializer.Serialize(saved.BaseTemplateSnapshot));
        Assert.Equal(document.PresetRevision, saved.PresetRevision);
        Assert.Equal(VisualReference.LongEdge, effective.Canvas.VisualReference);
        Assert.Equal(12m, effective.Canvas.PhotoCornerRadiusLogical);
        Assert.Equal(1.05m, effective.Canvas.MinimumAspectRatio);
        Assert.Equal(FrameSizing.Content, effective.Frame.Left.Sizing);
        Assert.Equal("left-info", effective.Frame.Left.InfoBarId);
        var bar = Assert.Single(effective.InfoBars);
        Assert.Equal(InfoBarLayoutKind.LabelValue, bar.Layout!.Type);
        Assert.Equal("primary-logo", bar.Layout.HeaderItemId);
        Assert.Equal(40m, bar.ItemGapLogical);
        Assert.Equal(40m, bar.RowGapLogical);
        Assert.True(bar.AutoForeground);
        Assert.False(Assert.IsType<LogoInfoBarItem>(restored.InfoBars[0].Items[0]).TintWithForeground);
        Assert.True(Assert.IsType<EffectiveLogoInfoBarItem>(bar.Items[0]).AutoForeground);
        Assert.All(restored.InfoBars[0].Items.OfType<TextInfoBarItem>(), item => Assert.Null(item.Font.Color));
        Assert.DoesNotContain("fixedLayout", _serializer.Serialize(restored), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("photoCornerRadiusLogical", -1)]
    [InlineData("photoCornerRadiusLogical", 501)]
    [InlineData("minimumAspectRatio", 0)]
    [InlineData("minimumAspectRatio", 11)]
    public void Canvas_constraints_outside_the_supported_range_are_rejected(string property, int value) {
        var root = LoadPresetNode();
        root["canvas"]![property] = value;

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == $"$.canvas.{property}");
    }

    [Theory]
    [InlineData("fixed-side", "$.infoBars[0].layout")]
    [InlineData("top-content", "$.frame.top.sizing")]
    [InlineData("missing-header", "$.infoBars[0].layout.headerItemId")]
    [InlineData("negative-padding", "$.infoBars[0].layout")]
    [InlineData("negative-header-gap", "$.infoBars[0].layout")]
    [InlineData("row-span", "$.infoBars[0].items[1].rowSpan")]
    [InlineData("center-column", "$.infoBars[0].items[1].column")]
    [InlineData("unsupported-content", "$.infoBars[0].items[1]")]
    public void Unsupported_label_value_structure_is_rejected(string change, string expectedPath) {
        var root = LoadPresetNode();
        var items = root["infoBars"]![0]!["items"]!.AsArray();
        var layout = root["infoBars"]![0]!["layout"]!;
        switch (change) {
            case "fixed-side": root["frame"]!["left"]!["sizing"] = "fixed"; break;
            case "top-content":
                root["frame"]!["top"] = root["frame"]!["left"]!.DeepClone();
                root["frame"]!["left"] = JsonNode.Parse("""{"type":"none"}""");
                break;
            case "missing-header": layout["headerItemId"] = "missing"; break;
            case "negative-padding": layout["paddingLogical"] = -1; break;
            case "negative-header-gap": layout["headerGapLogical"] = -1; break;
            case "row-span": items[1]!["rowSpan"] = 2; break;
            case "center-column": items[1]!["column"] = "center"; break;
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Multiple_items_in_one_label_value_cell_are_rejected(int itemIndex) {
        var root = LoadPresetNode();
        var items = root["infoBars"]![0]!["items"]!.AsArray();
        var duplicate = items[itemIndex]!.DeepClone();
        duplicate["id"] = "duplicate-item";
        duplicate["order"] = 10;
        items.Add(duplicate);

        var errors = _validator.Validate(_serializer.Deserialize(root.ToJsonString()));

        Assert.Contains(errors, error => error.Path == $"$.infoBars[0].items[{items.Count - 1}]");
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

    [Theory]
    [InlineData("aperture-value")]
    [InlineData("shutter-value")]
    [InlineData("iso-value")]
    public void Each_parameter_exposes_independent_standard_style_edits_that_survive_storage(string itemId) {
        var loaded = LoadPreset();
        var capabilities = loaded.Capabilities.Where(capability => capability.Target?.ItemId == itemId).ToArray();
        Assert.Single(capabilities, capability => capability.PropertyKey is TypographyFontKey);
        var sizeCapability = Assert.Single(capabilities, capability => capability.PropertyKey is TypographyFontSizeKey);
        Assert.Equal(6m, sizeCapability.Minimum);
        Assert.Equal(72m, sizeCapability.Maximum);
        Assert.Single(capabilities, capability => capability.PropertyKey is TextColorKey);
        var target = sizeCapability.Target!;
        var identity = new WatermarkPropertyTarget(target.InfoBarId, target.ItemId);
        var builder = new EffectiveTemplateBuilder(_validator);
        var edits = new WatermarkPropertyEditService(new WatermarkOverrideReducer(), builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
        var current = new RuntimeTemplateOverrides();
        long revision = 0;
        PropertyEditCommand[] commands = [
            new(new TypographyFontKey(), new FontIdValue("font.italianno.regular", bold: true, italic: true), identity),
            new(new TypographyFontSizeKey(), new FontSizePtValue(48), identity),
            new(new TextColorKey(), new ColorValue(ArgbColor.Parse("#FF123456")), identity),
        ];
        foreach (var command in commands) {
            var edit = edits.Apply(loaded.Template, current, loaded.Capabilities, revision, command);
            Assert.Equal(PropertyEditStatus.Committed, edit.Status);
            current = edit.CandidateOverrides!;
            revision = edit.Revision!.Value;
        }
        var storage = new UserTemplateSerializer();
        var document = storage.Create(Guid.NewGuid().ToString("N"), "Edited impression", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, builder.DefaultsSnapshot,
            current, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
        var saved = storage.Deserialize(storage.Serialize(document));
        var effective = builder.Build(saved.BaseTemplateSnapshot, saved.SavedOverrides, saved.DefaultsSnapshot);
        var text = effective.InfoBars[0].Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == itemId);

        Assert.Equal("font.italianno.regular", text.Font.FontId);
        Assert.Equal(48m, text.Font.FontSizePt);
        Assert.Equal(ArgbColor.Parse("#FF123456"), text.Font.Color);
        Assert.True(text.Font.Bold);
        Assert.True(text.Font.Italic);
    }

    private TemplateLoadResult LoadPreset() => new TemplateLoader(_serializer, _validator).LoadWithCapabilities(PresetPath());

    private static JsonNode LoadPresetNode() => JsonNode.Parse(File.ReadAllText(PresetPath()))!;

    private static string PresetPath() => Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "impression_frame", "template.json");
}
