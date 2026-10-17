using Parergon.App.Models.Templates;

namespace Parergon.App.Services.WatermarkEditing;

/// <summary>
/// Compares saved configuration semantics without rendering or serialization.
/// Entry order is irrelevant, but an explicit value remains distinct from
/// inheriting a template value, even if both currently render identically.
/// </summary>
public static class RuntimeTemplateOverridesComparer {
    public static bool AreEqual(
        RuntimeTemplateOverrides? left,
        RuntimeTemplateOverrides? right) {
        if (ReferenceEquals(left, right)) {
            return true;
        }

        return left?.InfoBarPosition?.InfoBarId == right?.InfoBarPosition?.InfoBarId
            && left?.LogoSizePercent == right?.LogoSizePercent
            && left?.PhotoCorners == right?.PhotoCorners
            && left?.OverlayPosition?.OverlayId == right?.OverlayPosition?.OverlayId
            && left?.OverlayPosition?.Anchor == right?.OverlayPosition?.Anchor
            && left?.InfoBarPosition?.Side == right?.InfoBarPosition?.Side
            && left?.InfoBarSize?.InfoBarId == right?.InfoBarSize?.InfoBarId
            && left?.InfoBarSize?.Percent == right?.InfoBarSize?.Percent
            && left?.SidebarWidth?.Percent == right?.SidebarWidth?.Percent
            && left?.BackgroundModeOverride == right?.BackgroundModeOverride
            && left?.BackgroundBlurOverride == right?.BackgroundBlurOverride
            && left?.BackgroundShadowOverride == right?.BackgroundShadowOverride
            && SidesEqual(left?.Frame?.Top, right?.Frame?.Top)
            && SidesEqual(left?.Frame?.Right, right?.Frame?.Right)
            && SidesEqual(left?.Frame?.Bottom, right?.Frame?.Bottom)
            && SidesEqual(left?.Frame?.Left, right?.Frame?.Left)
            && EntriesEqual(
                left?.InfoBars,
                right?.InfoBars,
                RuntimeTemplateOverridePayload.HasInfoBar,
                static entry => entry.InfoBarId,
                InfoBarsEqual)
            && EntriesEqual(
                left?.Logos,
                right?.Logos,
                static entry => entry is not null,
                static entry => (entry.Slot, entry.InfoBarId, entry.ItemId),
                static (first, second) => first.Source == second.Source);
    }

    private static bool SidesEqual(
        FrameSideRuntimeOverride? left,
        FrameSideRuntimeOverride? right) {
        return left?.Percent == right?.Percent && left?.Color == right?.Color;
    }

    private static bool InfoBarsEqual(
        InfoBarRuntimeOverride left,
        InfoBarRuntimeOverride right) {
        return left.DefaultSeparatorOverride == right.DefaultSeparatorOverride
            && left.LogoScalePercent == right.LogoScalePercent
            && EntriesEqual(
                left.Items,
                right.Items,
                RuntimeTemplateOverridePayload.HasItem,
                static entry => entry.ItemId,
                ItemsEqual)
            && EntriesEqual(
                left.Leaves,
                right.Leaves,
                RuntimeTemplateOverridePayload.HasLeaf,
                static entry => (entry.CombinationItemId, entry.LeafId),
                LeavesEqual);
    }

    private static bool ItemsEqual(
        InfoBarItemRuntimeOverride left,
        InfoBarItemRuntimeOverride right) {
        return left.Active == right.Active
            && left.FontId == right.FontId
            && left.Italic == right.Italic
            && left.Bold == right.Bold
            && left.FontSizePt == right.FontSizePt
            && left.Color == right.Color
            && left.LogoHeightLogical == right.LogoHeightLogical
            && left.AssetId == right.AssetId
            && left.ConnectorText == right.ConnectorText
            && left.ContentMode == right.ContentMode
            && left.SeparatorOverride == right.SeparatorOverride
            && TextContentUtilities.AreEqual(left.ContentOverride, right.ContentOverride);
    }

    private static bool LeavesEqual(
        InfoBarLeafRuntimeOverride left,
        InfoBarLeafRuntimeOverride right) {
        return left.FontId == right.FontId
            && left.Italic == right.Italic
            && left.Bold == right.Bold
            && left.FontSizePt == right.FontSizePt
            && left.Color == right.Color
            && left.ContentMode == right.ContentMode
            && left.SeparatorOverride == right.SeparatorOverride
            && TextContentUtilities.AreEqual(left.ContentOverride, right.ContentOverride);
    }

    private static bool EntriesEqual<TEntry, TKey>(
        IEnumerable<TEntry>? left,
        IEnumerable<TEntry>? right,
        Func<TEntry, bool> hasPayload,
        Func<TEntry, TKey> identity,
        Func<TEntry, TEntry, bool> equals)
        where TKey : notnull {
        var leftGroups = (left ?? []).Where(hasPayload).ToLookup(identity);
        var rightGroups = (right ?? []).Where(hasPayload).ToLookup(identity);
        if (leftGroups.Count != rightGroups.Count) {
            return false;
        }

        foreach (var group in leftGroups) {
            var rightGroup = rightGroups[group.Key];
            if (group.Count() == 1 && rightGroup.Count() == 1) {
                if (!equals(group.First(), rightGroup.First())) {
                    return false;
                }

                continue;
            }

            var unmatched = rightGroup.ToList();
            foreach (var entry in group) {
                var matchIndex = unmatched.FindIndex(candidate => equals(entry, candidate));
                if (matchIndex < 0) {
                    return false;
                }

                unmatched.RemoveAt(matchIndex);
            }

            if (unmatched.Count != 0) {
                return false;
            }
        }

        return true;
    }
}
