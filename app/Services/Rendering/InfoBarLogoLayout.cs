using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.Rendering;

public sealed partial class InfoBarPlanBuilder {
    private static IReadOnlyList<InfoBarGridItem> ResolveLogoOrder(
        WatermarkTemplate template, string infoBarId, InfoBarGridItem[] items) {
        if (!LogoSlotResolver.TryResolve(template, LogoSlot.Logo1, out var firstTarget)
            || !LogoSlotResolver.TryResolve(template, LogoSlot.Logo2, out var secondTarget)
            || firstTarget!.InfoBarId != infoBarId || secondTarget!.InfoBarId != infoBarId) {
            return Array.AsReadOnly(items);
        }
        var first = items.FirstOrDefault(item => item.Id == firstTarget.ItemId);
        var second = items.FirstOrDefault(item => item.Id == secondTarget.ItemId);
        if (first is null || second is null || first.Row != second.Row
            || first.RowSpan != second.RowSpan || first.Column != second.Column) {
            return Array.AsReadOnly(items);
        }

        // Right-anchored groups grow leftward. Assign the existing order values
        // in that direction so every group's visual order is Logo1, separator, Logo2.
        var ids = new[] { first.Id, "logo-connector", second.Id };
        var participants = items.Where(item => ids.Contains(item.Id)
            && item.Row == first.Row && item.RowSpan == first.RowSpan && item.Column == first.Column).ToArray();
        var orderedIds = first.Column == InfoBarColumn.Right ? ids.Reverse() : ids.AsEnumerable();
        var orders = orderedIds.Where(id => participants.Any(item => item.Id == id))
            .Zip(participants.Select(item => item.Order).Order(), (id, order) => (id, order))
            .ToDictionary(entry => entry.id, entry => entry.order, StringComparer.Ordinal);
        return Array.AsReadOnly(items.Select(item => orders.TryGetValue(item.Id, out var order)
            ? item with { Order = order } : item).ToArray());
    }
}
