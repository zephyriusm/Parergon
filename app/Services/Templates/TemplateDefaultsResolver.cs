using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Configuration;

namespace Parergon.App.Services.Templates;

/// <summary>Fills only inheritable optional template properties; structural nodes remain explicit.</summary>
internal static class TemplateDefaultsResolver {
    public static void Apply(JsonObject template, TemplateDefaults defaults) {
        if (template["background"] is JsonObject background) {
            SetMissing(background, "mode", defaults.Background.Mode);
            SetMissing(background, "blur", defaults.Background.Blur);
        }

        if (!template.ContainsKey("metadataDefaults")) {
            template["metadataDefaults"] = JsonSerializer.SerializeToNode(defaults.MetadataDefaults,
                TemplateJsonSerializer.Options);
        } else if (template["metadataDefaults"] is JsonObject metadata) {
            SetMissing(metadata, "onMissing", defaults.MetadataDefaults.OnMissing);
        }

        if (template["infoBars"] is not JsonArray bars) {
            return;
        }

        var supportsLogoScaling = template["formatVersion"]!.GetValue<int>() >= 7;
        foreach (var bar in bars.OfType<JsonObject>()) {
            if (defaults.InfoBar.BackgroundColor is not null) {
                SetMissing(bar, "backgroundColor", defaults.InfoBar.BackgroundColor);
            }
            if (defaults.InfoBar.DefaultFontId is not null) {
                SetMissing(bar, "defaultFontId", defaults.InfoBar.DefaultFontId);
            }
            SetMissing(bar, "itemGapLogical", defaults.InfoBar.ItemGapLogical);
            SetMissing(bar, "rowGapLogical", defaults.InfoBar.RowGapLogical);
            if (supportsLogoScaling && defaults.InfoBar.LogoBaseScale != 1m) {
                SetMissing(bar, "logoBaseScale", defaults.InfoBar.LogoBaseScale);
            }
            if (supportsLogoScaling && defaults.InfoBar.LogoScalePercent != 0m) {
                SetMissing(bar, "logoScalePercent", defaults.InfoBar.LogoScalePercent);
            }
            SetMissing(bar, "autoForeground", defaults.InfoBar.AutoForeground);
        }
    }

    private static void SetMissing<T>(JsonObject target, string property, T value) {
        if (!target.ContainsKey(property)) {
            target[property] = JsonSerializer.SerializeToNode(value, TemplateJsonSerializer.Options);
        }
    }
}
