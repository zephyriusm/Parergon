using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// Groups a template's Gallery fields into object cards exactly as Gallery shows them: a brand group's logos
/// are one card, the objects inside a card container become its rows, single-card overlays fold their anchor
/// into that card, multi-card overlays surface their shared anchor in the group header, and cards follow the
/// drawing order, grouped by frame edge or overlay. Gallery and Studio's Gallery view share it.
/// </summary>
internal static class GalleryObjectCardBuilder
{
    internal delegate GalleryObjectCardViewModel CardFactory(IReadOnlyList<GalleryFieldEditorViewModel> fields,
        CapabilityTarget target, IReadOnlyList<GalleryObjectCardViewModel>? rows = null);

    private sealed record CardDraft(
        CapabilityTarget Target,
        IReadOnlyList<GalleryFieldEditorViewModel> Own,
        IReadOnlyList<(CapabilityTarget Target, IReadOnlyList<GalleryFieldEditorViewModel> Fields)> Rows);

    internal static IReadOnlyList<GalleryObjectCardGroupViewModel> Build(
        IReadOnlyList<GalleryFieldEditorViewModel> fields,
        TemplateDefinition? definition, CardFactory card)
    {
        var order     = NodeOrder(definition);
        var barOrder  = BarOrder(definition);
        var nodeOwner = NodeOwner(definition);

        int Order(CapabilityTarget target) =>
            target is NodeCapabilityTarget node && order.TryGetValue(node.NodeId, out var index) ? index : int.MaxValue;

        string? OwnerBarId(CapabilityTarget target) => target switch
        {
            InfoBarCapabilityTarget bar when definition?.FindBar(bar.InfoBarId) is not null => bar.InfoBarId,
            NodeCapabilityTarget node when nodeOwner.TryGetValue(node.NodeId, out var id) => id,
            _ => null,
        };

        int CardBarOrder(CapabilityTarget target) =>
            OwnerBarId(target) is { } barId && barOrder.TryGetValue(barId, out var index) ? index : int.MaxValue;

        var objectFields = fields.Where(field =>
            !(field.Field.Target is TemplateCapabilityTarget
              && TemplateCapabilityCatalog.IsFrameAppearanceProperty(field.Field.Rule.Property))).ToArray();

        // 叠加层的 placement.anchor 先单独摘出，按该叠加层实际生成的内容卡片数量决定归属。
        var overlayAnchors = new Dictionary<string, GalleryFieldEditorViewModel>(StringComparer.Ordinal);
        var contentFields  = new List<GalleryFieldEditorViewModel>(objectFields.Length);
        foreach (var field in objectFields)
        {
            if (definition is not null
                && field.Field.Target is InfoBarCapabilityTarget infoBarTarget
                && field.Field.Rule.Property == "placement.anchor"
                && definition.FindBar(infoBarTarget.InfoBarId) is OverlayInfoBar
                && !overlayAnchors.ContainsKey(infoBarTarget.InfoBarId))
            {
                overlayAnchors[infoBarTarget.InfoBarId] = field;
            }
            else
            {
                contentFields.Add(field);
            }
        }

        var objects = contentFields
            .GroupBy(field => GalleryLogoGroup.CardTarget(definition, field.Field.Target))
            .ToArray();
        var drafts = objects
            .GroupBy(group => GalleryCompositeCard.CardTarget(definition, group.Key))
            .Select(group =>
            {
                var own  = group.FirstOrDefault(item => item.Key == group.Key)?.ToArray() ?? [];
                var rows = group.Where(item => item.Key != group.Key).OrderBy(item => Order(item.Key)).ToArray();
                if (rows.Length == 0)
                {
                    return new CardDraft(group.Key, own, []);
                }

                if (rows.Length == 1 && own.Length == 0)
                {
                    return new CardDraft(rows[0].Key, rows[0].ToArray(), []);
                }

                return new CardDraft(group.Key, own,
                    rows.Select(row => (row.Key, (IReadOnlyList<GalleryFieldEditorViewModel>)row.ToArray())).ToArray());
            }).ToList();

        // 统计每个叠加层拥有多少张内容卡片：
        // - 恰好 1 张：将 placement.anchor 直接并入该内容卡片，避免拆出孤立“放置区域”卡片；
        // - ≥ 2 张：作为整个叠加层分组的共享锚点，展示在分组头右侧；
        // - 0 张：兜底保留独立卡片，保证纯装饰叠加层的位置仍可调整。
        var groupAnchors = new Dictionary<string, GalleryFieldEditorViewModel>(StringComparer.Ordinal);
        foreach (var (barId, anchorField) in overlayAnchors)
        {
            var indices = new List<int>();
            for (var index = 0; index < drafts.Count; index++)
            {
                if (string.Equals(OwnerBarId(drafts[index].Target), barId, StringComparison.Ordinal))
                {
                    indices.Add(index);
                }
            }

            if (indices.Count == 1)
            {
                var draft = drafts[indices[0]];
                drafts[indices[0]] = draft with { Own = [.. draft.Own, anchorField] };
            }
            else if (indices.Count > 1)
            {
                groupAnchors[barId] = anchorField;
            }
            else
            {
                drafts.Add(new CardDraft(anchorField.Field.Target, [anchorField], []));
            }
        }

        // Cards follow the template's own order (as drawn), not the order fields were exposed in.
        var built = drafts
            .OrderBy(draft => CardBarOrder(draft.Target))
            .ThenBy(draft => Order(draft.Target))
            .Select(draft =>
            {
                var vm = draft.Rows.Count == 0
                    ? card(draft.Own, draft.Target)
                    : card(draft.Own, draft.Target,
                        draft.Rows.Select(row => card(row.Fields, row.Target)).ToArray());
                var barId = OwnerBarId(draft.Target);
                return (Card: vm, BarId: barId, GroupKey: barId is not null ? "bar:" + barId : "region:" + vm.Region);
            }).ToArray();

        var groups = built.GroupBy(item => item.GroupKey, StringComparer.Ordinal).ToArray();
        return
        [
            .. groups.Select(group =>
            {
                var first  = group.First();
                var anchor = first.BarId is not null && groupAnchors.TryGetValue(first.BarId, out var shared)
                    ? shared
                    : null;
                return new GalleryObjectCardGroupViewModel(
                    first.Card.Region,
                    group.Select(item => item.Card).ToArray(),
                    groups.Length > 1,
                    anchor);
            })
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

    private static Dictionary<string, int> BarOrder(TemplateDefinition? definition)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bar in definition?.InfoBars ?? [])
        {
            order.TryAdd(bar.Id, order.Count);
        }

        return order;
    }

    private static Dictionary<string, string> NodeOwner(TemplateDefinition? definition)
    {
        var owner = new Dictionary<string, string>(StringComparer.Ordinal);

        void Visit(DesignNode node, string barId)
        {
            owner.TryAdd(node.NodeId, barId);
            if (node is ContainerNode container)
            {
                foreach (var child in container.Children)
                {
                    Visit(child.Node, barId);
                }
            }
        }

        foreach (var bar in definition?.InfoBars ?? [])
        {
            Visit(bar.Root, bar.Id);
        }

        return owner;
    }
}
