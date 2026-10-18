using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates.Capabilities;

/// <summary>
/// Maps the public Logo slots to the template's stable item identities.
/// Layout order is deliberately not part of this mapping.
/// </summary>
public static class LogoSlotResolver {
    public const string Logo1ItemId = "primary-logo";
    public const string Logo2ItemId = "secondary-logo";

    public static bool TryResolve(
        WatermarkTemplate template,
        LogoSlot slot,
        out LogoSlotTarget? target) {
        ArgumentNullException.ThrowIfNull(template);

        target = null;
        if (!slot.IsSupported) {
            return false;
        }

        var itemId = GetCanonicalItemId(slot);
        var logoItems = template.InfoBars
            .SelectMany(infoBar => infoBar.Items
                .OfType<LogoInfoBarItem>()
                .Select(item => new LogoSlotTarget(
                    slot,
                    infoBar.Id,
                    item.Id,
                    item)))
            .ToArray();
        var matches = logoItems
            .Where(item => string.Equals(item.ItemId, itemId, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1) {
            // Templates created before the canonical primary/secondary IDs
            // may still have stable item IDs such as "brand" and "partner".
            // When no canonical ID is present at all, use the stable
            // InfoBarId/ItemId identity ordering as a deterministic fallback;
            // never use JSON array order or layout order.
            var hasCanonicalIdentity = logoItems.Any(item =>
                string.Equals(item.ItemId, Logo1ItemId, StringComparison.Ordinal)
                || string.Equals(item.ItemId, Logo2ItemId, StringComparison.Ordinal));
            if (hasCanonicalIdentity) {
                return false;
            }

            var stableItems = logoItems
                .OrderBy(item => item.InfoBarId, StringComparer.Ordinal)
                .ThenBy(item => item.ItemId, StringComparer.Ordinal)
                .ToArray();
            var fallbackIndex = slot.Value - 1;
            if (fallbackIndex < 0 || fallbackIndex >= stableItems.Length) {
                return false;
            }

            target = stableItems[fallbackIndex] with { Slot = slot };
            return true;
        }

        target = matches[0];
        return true;
    }

    public static string GetCanonicalItemId(LogoSlot slot) {
        return slot.Value switch {
            1 => Logo1ItemId,
            2 => Logo2ItemId,
            _ => throw new ArgumentOutOfRangeException(nameof(slot), slot.Value, "Unsupported Logo slot."),
        };
    }

    public static LogoSource GetDefaultSource(
        LogoSlot slot,
        LogoInfoBarItem? item = null,
        bool? activeOverride = null) {
        if (!slot.IsSupported) {
            throw new ArgumentOutOfRangeException(nameof(slot), slot.Value, "Unsupported Logo slot.");
        }
        if (!(activeOverride ?? item?.Active ?? true)) {
            return LogoSource.None;
        }

        return slot.Value switch {
            1 => LogoSource.Auto,
            2 => LogoSource.FromTemplate(true, item?.AssetId),
            _ => throw new ArgumentOutOfRangeException(nameof(slot), slot.Value, "Unsupported Logo slot."),
        };
    }
}

public sealed record LogoSlotTarget(
    LogoSlot Slot,
    string InfoBarId,
    string ItemId,
    LogoInfoBarItem Item);
