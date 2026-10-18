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
        // in that direction so every group's visual order matches the Inspector:
        // Logo2, separator, Logo1.
        var ids = new[] { second.Id, "logo-connector", first.Id };
        var group = items.Where(item => item.Row == first.Row
            && item.RowSpan == first.RowSpan && item.Column == first.Column)
            .OrderBy(item => item.Order).ToArray();
        var orderedIds = first.Column == InfoBarColumn.Right ? ids.Reverse() : ids.AsEnumerable();
        var block = orderedIds.Select(id => group.FirstOrDefault(item => item.Id == id))
            .OfType<InfoBarGridItem>();
        var start = Array.FindIndex(group, item => ids.Contains(item.Id));
        // Keep the logo block consecutive even when an older saved order puts
        // unrelated text between its members. Other items retain their order.
        var orders = group.Take(start).Concat(block)
            .Concat(group.Skip(start).Where(item => !ids.Contains(item.Id)))
            .Select((item, index) => (item.Id, Order: (uint)index))
            .ToDictionary(entry => entry.Id, entry => entry.Order, StringComparer.Ordinal);
        return Array.AsReadOnly(items.Select(item => orders.TryGetValue(item.Id, out var order)
            ? item with { Order = order } : item).ToArray());
    }
}
