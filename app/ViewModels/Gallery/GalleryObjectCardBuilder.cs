using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// Groups a template's Gallery fields into object cards exactly as Gallery shows them: a brand group's logos
/// are one card, the objects inside a card container become its rows, and cards follow the drawing order,
/// grouped by frame edge or overlay. Gallery and Studio's Gallery view share it.
/// </summary>
internal static class GalleryObjectCardBuilder
{
    internal delegate GalleryObjectCardViewModel CardFactory(IReadOnlyList<GalleryFieldEditorViewModel> fields,
        CapabilityTarget target, IReadOnlyList<GalleryObjectCardViewModel>? rows = null);

    internal static IReadOnlyList<GalleryObjectCardGroupViewModel> Build(
        IReadOnlyList<GalleryFieldEditorViewModel> fields,
        TemplateDefinition? definition, CardFactory card)
    {
        var order = NodeOrder(definition);

        int Order(CapabilityTarget target) =>
            target is NodeCapabilityTarget node && order.TryGetValue(node.NodeId, out var index) ? index : int.MaxValue;

        var objectFields = fields.Where(field =>
            !(field.Field.Target is TemplateCapabilityTarget
              && TemplateCapabilityCatalog.IsFrameAppearanceProperty(field.Field.Rule.Property))).ToArray();
        var objects = objectFields.GroupBy(field => GalleryLogoGroup.CardTarget(definition, field.Field.Target)).ToArray();
        var cards = objects.GroupBy(group => GalleryCompositeCard.CardTarget(definition, group.Key)).Select(group =>
        {
            var own  = group.FirstOrDefault(item => item.Key == group.Key)?.ToArray() ?? [];
            var rows = group.Where(item => item.Key != group.Key).OrderBy(item => Order(item.Key)).ToArray();
            if (rows.Length == 0)
            {
                return card(own, group.Key);
            }

            if (rows.Length == 1 && own.Length == 0)
            {
                return card(rows[0].ToArray(), rows[0].Key);
            }

            return card(own, group.Key, rows.Select(row => card(row.ToArray(), row.Key)).ToArray());
        }).ToArray();
        // Cards follow the template's own order (as drawn), not the order fields were exposed in.
        cards = [.. cards.OrderBy(item => Order(item.Target))];
        var groups = cards.GroupBy(item => item.Region).ToArray();
        return
        [
            .. groups.Select(group =>
                new GalleryObjectCardGroupViewModel(group.Key, group.ToArray(), groups.Length > 1))
        ];
    }

    private static Dictionary<string, int> NodeOrder(TemplateDefinition? definition)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);

        void Visit(DesignNode node)
        {
            order.TryAdd(node.NodeId, order.Count);
            if (node is ContainerNode container)
            {
                foreach (var child in container.Children)
                {
                    Visit(child.Node);
                }
            }
        }

        foreach (var bar in definition?.InfoBars ?? [])
        {
            Visit(bar.Root);
        }

        return order;
    }
}
