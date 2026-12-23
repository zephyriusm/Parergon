using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>An object beside the selected one that can join it in a new card.</summary>
public sealed class StudioCardSiblingOption(string nodeId, string name, bool isChecked, bool canJoin) : ViewModelBase
{
    private bool _isChecked = isChecked;

    public string NodeId
    {
        get;
    } = nodeId;

    public string Name
    {
        get;
    } = name;

    /// <summary>A card beside the selected object cannot go inside another card.</summary>
    public bool CanJoin
    {
        get;
    } = canJoin;

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}

/// <summary>One card of the info bar as Gallery will show it, with the names of its rows.</summary>
public sealed record StudioCardPreviewItem(string NodeId, string Name, IReadOnlyList<string> Rows, bool IsSelected)
{
    public bool   HasRows  => Rows.Count != 0;
    public string RowsText => string.Join("\n", Rows.Select(row => "· " + row));
}

/// <summary>
/// Gallery cards in Studio: combine the selected object and chosen siblings into one card, split a
/// card again, and preview the cards the info bar will show in Gallery.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private IReadOnlyList<StudioCardSiblingOption> _cardSiblings = [];
    private IReadOnlyList<StudioCardPreviewItem>   _cardPreview  = [];
    private ContainerNode?                         _selectedCard;

    public RelayCommand CombineAsCardCommand
    {
        get;
        private set;
    } = null!;

    public RelayCommand SplitCardCommand
    {
        get;
        private set;
    } = null!;

    public RelayCommand DissolveCardCommand
    {
        get;
        private set;
    } = null!;

    public RelayCommand<StudioCardPreviewItem> SelectCardCommand
    {
        get;
        private set;
    } = null!;

    /// <summary>The selected object and its siblings; the checked ones are combined.</summary>
    public IReadOnlyList<StudioCardSiblingOption> CardSiblings => _cardSiblings;

    public bool HasCardSiblings => _cardSiblings.Count > 1;
    public IReadOnlyList<StudioCardPreviewItem> CardPreview => _cardPreview;
    public bool HasCardPreview => _cardPreview.Count != 0;
    public bool IsInCard => _selectedCard is not null;
    public bool CanOfferCombine => _selectedCard is null && SelectedNode is { IsRoot: false } && !ParentInCard;

    public string CardMembershipText => _selectedCard is null
        ? ""
        : string.Format(_localization.Culture,
            Text("Studio_CardMembership", "In Gallery this object is part of the card “{0}”."),
            CardName(_selectedCard));

    private bool ParentInCard => SelectedNode?.ParentNodeId is { } parent && HasDraft
                                                                          && StudioStructureEditor.CardAncestor(
                                                                              _activeDraft!.WorkingDefinition,
                                                                              parent) is not null;

    private void InitializeCards()
    {
        CombineAsCardCommand = new RelayCommand(CombineAsCard,
            () => CanStructureEdit && CanOfferCombine && _cardSiblings.Any(option => option.IsChecked));
        SplitCardCommand    = new RelayCommand(() => SplitCard(false), () => CanStructureEdit && IsInCard);
        DissolveCardCommand = new RelayCommand(() => SplitCard(true), () => CanStructureEdit && CanDissolve);
        SelectCardCommand = new RelayCommand<StudioCardPreviewItem>(item =>
        {
            if (item is not null && Flatten(RootNodes).FirstOrDefault(node => node.NodeId == item.NodeId) is { } node)
            {
                SelectedNode = node;
            }
        });
    }

    /// <summary>A card in a Grid cell can be dissolved only into that one cell.</summary>
    private bool CanDissolve =>
        _selectedCard is { } card && Flatten(RootNodes).FirstOrDefault(node => node.NodeId == card.NodeId) is
                                      { IsRoot: false } item
                                  && (Flatten(RootNodes).First(node => node.NodeId == item.ParentNodeId).Node is
                                      ContainerNode { Layout: StackLayout } || card.Children.Length == 1);

    private void RefreshCards(StudioNodeViewModel? node)
    {
        foreach (var option in _cardSiblings)
        {
            option.PropertyChanged -= OnCardSiblingChanged;
        }

        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        _selectedCard = definition is null || node is null
            ? null
            : StudioStructureEditor.CardAncestor(definition, node.NodeId);
        var parent = node?.ParentNodeId is { } parentId
            ? Flatten(RootNodes).FirstOrDefault(item => item.NodeId == parentId)
            : null;
        _cardSiblings = parent is null || _selectedCard is not null
            ? []
            :
            [
                .. parent.Children.Select(child => new StudioCardSiblingOption(child.NodeId,
                    ObjectName(definition!, child.Node, _localization),
                    child.NodeId == node!.NodeId, child.Node is not ContainerNode { AsCard: true }))
            ];
        foreach (var option in _cardSiblings)
        {
            option.PropertyChanged += OnCardSiblingChanged;
        }

        _cardPreview = definition is null || node is null || !HasDraft
            ? []
            : BuildCardPreview(definition, node.InfoBarId, node.NodeId, _localization);
        foreach (var name in new[]
                 {
                     nameof(CardSiblings), nameof(HasCardSiblings), nameof(CardPreview), nameof(HasCardPreview),
                     nameof(IsInCard), nameof(CanOfferCombine), nameof(CardMembershipText)
                 })
        {
            OnPropertyChanged(name);
        }

        RefreshCardCommands();
    }

    private void OnCardSiblingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        CombineAsCardCommand.NotifyCanExecuteChanged();

    private void RefreshCardCommands()
    {
        if (CombineAsCardCommand is null)
        {
            return;
        }

        foreach (var command in new[] { CombineAsCardCommand, SplitCardCommand, DissolveCardCommand })
        {
            command.NotifyCanExecuteChanged();
        }
    }

    private void CombineAsCard()
    {
        var ids = _cardSiblings.Where(option => option.IsChecked).Select(option => option.NodeId).ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        RunStructureEdit(capture => _structureEditor.CombineAsCard(capture.Definition, ids));
    }

    private void SplitCard(bool dissolve)
    {
        if (_selectedCard is not { } card)
        {
            return;
        }

        RunStructureEdit(capture => _structureEditor.SplitCard(capture.Definition, card.NodeId, dissolve));
    }

    private string CardName(ContainerNode card) => _cardPreview.FirstOrDefault(item => item.NodeId == card.NodeId)?.Name
                                                   ?? card.DisplayName ?? Text("Studio_NodeCard", "Card");

    /// <summary>
    /// Studio 大纲与兄弟选择器中的对象名：复用 Gallery 语义分类，并对未显式命名的纯字面文本保留简短正文提示。
    /// </summary>
    internal static string ObjectName(TemplateDefinition definition, DesignNode node, ILocalizationService localization)
    {
        var logoGroup = GalleryLogoGroup.GroupOf(definition, node.NodeId)?.NodeId == node.NodeId;
        Func<string>? composite = node is ContainerNode { Children.Length: > 0 } container && !logoGroup
            ? () => GalleryCardNames.Composite(container.Children.Select(slot => (DesignNode?)slot.Node),
                container.Children.Select(slot => ObjectName(definition, slot.Node, localization)),
                localization, definition)
            : null;
        return GalleryCardNames.Of(node, null, logoGroup, composite, localization, includeLiteralHint: true)
               ?? localization.Get("Studio_Node" + node.GetType().Name.Replace("Node", "", StringComparison.Ordinal),
                   node.GetType().Name);
    }

    /// <summary>
    /// Groups the info bar's exposed objects the way Gallery does: a brand group is one object, the
    /// objects inside a card container are its rows, and cards follow the order they are drawn in.
    /// </summary>
    internal static IReadOnlyList<StudioCardPreviewItem> BuildCardPreview(TemplateDefinition definition,
        string infoBarId, string? selectedNodeId, ILocalizationService localization)
    {
        var bar = definition.FindBar(infoBarId);
        if (bar is null)
        {
            return [];
        }

        var order   = new Dictionary<string, int>(StringComparer.Ordinal);
        var subtree = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var nodes   = new Dictionary<string, DesignNode>(StringComparer.Ordinal);

        HashSet<string> Walk(DesignNode node)
        {
            order[node.NodeId] = order.Count;
            nodes[node.NodeId] = node;
            var ids = new HashSet<string>(StringComparer.Ordinal) { node.NodeId };
            if (node is ContainerNode container)
            {
                foreach (var child in container.Children)
                {
                    ids.UnionWith(Walk(child.Node));
                }
            }

            return subtree[node.NodeId] = ids;
        }

        Walk(bar.Root);
        var rules = TemplateCapabilityCatalog.Derive(definition).Rules.Where(rule =>
            rule.Mode != CapabilityMode.Hidden && rule.Target is NodeCapabilityTarget target
                                               && nodes.ContainsKey(target.NodeId)).ToArray();
        string Id(CapabilityTarget target) => ((NodeCapabilityTarget)target).NodeId;

        string? Group(IEnumerable<CapabilityRule> items) => items.Select(rule => rule.DisplayGroup)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        bool IsLogoGroup(string id) => GalleryLogoGroup.GroupOf(definition, id)?.NodeId == id;

        string Name(string id, IEnumerable<CapabilityRule> items) =>
            GalleryCardNames.Of(nodes[id], Group(items), IsLogoGroup(id), null, localization)
            ?? localization.Get("Gallery_TargetElement", "Element");

        var objects = rules
            .GroupBy(rule => Id(GalleryLogoGroup.CardTarget(definition, rule.Target)), StringComparer.Ordinal)
            .ToArray();
        var cards = objects
            .GroupBy(
                group => Id(
                    GalleryCompositeCard.CardTarget(definition, new NodeCapabilityTarget { NodeId = group.Key })),
                StringComparer.Ordinal)
            .Select(card =>
            {
                var own  = card.FirstOrDefault(group => group.Key == card.Key)?.ToArray() ?? [];
                var rows = card.Where(group => group.Key != card.Key).OrderBy(group => order[group.Key]).ToArray();
                if (rows.Length == 1 && own.Length == 0)
                {
                    return (Id: rows[0].Key, Name: Name(rows[0].Key, rows[0]), Rows: Array.Empty<string>());
                }

                if (rows.Length == 0)
                {
                    return (Id: card.Key, Name: Name(card.Key, own), Rows: Array.Empty<string>());
                }

                var rowNames = rows.Select(row => Name(row.Key, row)).ToArray();
                var name = GalleryCardNames.Of(nodes[card.Key], Group(own), false,
                    () => GalleryCardNames.Composite(rows.Select(row => (DesignNode?)nodes[row.Key]), rowNames,
                        localization, definition), localization)!;
                return (Id: card.Key, Name: name, Rows: rowNames);
            })
            .OrderBy(card => order[card.Id]).ToArray();
        // The selected object's card: the deepest card whose object holds it.
        var selected = selectedNodeId is null
            ? null
            : cards.Where(card => subtree[card.Id].Contains(selectedNodeId))
                .OrderByDescending(card => order[card.Id]).Select(card => card.Id).FirstOrDefault();
        return [.. cards.Select(card => new StudioCardPreviewItem(card.Id, card.Name, card.Rows, card.Id == selected))];
    }
}
