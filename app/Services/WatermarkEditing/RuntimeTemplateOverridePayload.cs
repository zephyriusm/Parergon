using Parergon.App.Models.Templates;

namespace Parergon.App.Services.WatermarkEditing;

// Explicit false, zero, and empty strings are payloads; only null inherits.
internal static class RuntimeTemplateOverridePayload {
    public static bool HasInfoBar(InfoBarRuntimeOverride? entry) {
        return entry is not null
            && (entry.DefaultSeparatorOverride is not null
                || entry.LogoScalePercent is not null
                || entry.Items.Any(HasItem)
                || entry.Leaves.Any(HasLeaf));
    }

    public static bool HasItem(InfoBarItemRuntimeOverride? entry) {
        return entry is not null
            && (entry.Active is not null
                || entry.FontId is not null
                || entry.Italic is not null
                || entry.Bold is not null
                || entry.FontSizePt is not null
                || entry.Color is not null
                || entry.LogoHeightLogical is not null
                || entry.AssetId is not null
                || entry.ConnectorText is not null
                || entry.ContentMode is not null
                || entry.SeparatorOverride is not null
                || entry.ContentOverride is not null);
    }

    public static bool HasLeaf(InfoBarLeafRuntimeOverride? entry) {
        return entry is not null
            && (entry.FontId is not null
                || entry.Italic is not null
                || entry.Bold is not null
                || entry.FontSizePt is not null
                || entry.Color is not null
                || entry.ContentMode is not null
                || entry.SeparatorOverride is not null
                || entry.ContentOverride is not null);
    }
}
