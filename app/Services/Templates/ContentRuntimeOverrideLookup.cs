using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Finds unique content overrides without cloning or validating their payloads.
/// </summary>
internal static class ContentRuntimeOverrideLookup {
    public static InfoBarRuntimeOverride? FindInfoBar(
        RuntimeTemplateOverrides overrides,
        string infoBarId) {
        return overrides.InfoBars.SingleOrDefault(infoBar =>
            string.Equals(infoBar.InfoBarId, infoBarId, StringComparison.Ordinal));
    }

    public static ContentRuntimeOverride? FindSlot(
        InfoBarRuntimeOverride? infoBarOverride,
        WatermarkCapabilityTarget target) {
        if (infoBarOverride is null) {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(target.ItemId)) {
            var item = infoBarOverride.Items.SingleOrDefault(candidate =>
                string.Equals(candidate.ItemId, target.ItemId, StringComparison.Ordinal));
            return item is null
                ? null
                : new ContentRuntimeOverride(item.ContentOverride, item.ContentMode, item.SeparatorOverride);
        }

        var leaf = infoBarOverride.Leaves.SingleOrDefault(candidate =>
            string.Equals(candidate.CombinationItemId, target.CombinationItemId, StringComparison.Ordinal)
            && string.Equals(candidate.LeafId, target.LeafId, StringComparison.Ordinal));
        return leaf is null
            ? null
            : new ContentRuntimeOverride(leaf.ContentOverride, leaf.ContentMode, leaf.SeparatorOverride);
    }
}

internal readonly struct ContentRuntimeOverride(
    TextContent? contentOverride,
    ContentMode? contentMode,
    SeparatorOverride? separatorOverride) {
    public TextContent? ContentOverride { get; } = contentOverride;

    public ContentMode? ContentMode { get; } = contentMode;

    public SeparatorOverride? SeparatorOverride { get; } = separatorOverride;
}
