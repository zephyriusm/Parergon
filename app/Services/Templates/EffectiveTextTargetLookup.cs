using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Finds resolved text values without cloning or validating the effective model.
/// </summary>
internal static class EffectiveTextTargetLookup {
    public static EffectiveTextTarget? Find(
        EffectiveTemplate effectiveTemplate,
        WatermarkCapabilityTarget target) {
        var infoBar = effectiveTemplate.InfoBars.FirstOrDefault(infoBar =>
            string.Equals(infoBar.Id, target.InfoBarId, StringComparison.Ordinal));
        if (infoBar is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBar.Items
                .OfType<EffectiveTextInfoBarItem>()
                .FirstOrDefault(item => string.Equals(item.Id, target.ItemId, StringComparison.Ordinal));
            return item is null ? null : new EffectiveTextTarget(item.Content, item.IsActive, item.Font);
        }

        var combination = infoBar.Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .FirstOrDefault(item => string.Equals(item.Id, target.CombinationItemId, StringComparison.Ordinal));
        var leaf = combination?.Items.FirstOrDefault(item =>
            string.Equals(item.Id, target.LeafId, StringComparison.Ordinal));
        return leaf is null ? null : new EffectiveTextTarget(leaf.Content, true, leaf.Font);
    }
}

internal readonly struct EffectiveTextTarget(TextContent content, bool isActive, FontSpec font) {
    public TextContent Content { get; } = content;

    public bool IsActive { get; } = isActive;

    public FontSpec Font { get; } = font;
}
