using System.ComponentModel;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private int _selectedInspectorTabIndex;

    private bool _collapsingOtherCards;

    public IReadOnlyList<GalleryObjectCardViewModel> ObjectCards { get; private set; } = [];
    /// <summary>Cards grouped by frame edge or overlay, in template order; titles show only when there are several groups.</summary>
    public IReadOnlyList<GalleryObjectCardGroupViewModel> ObjectCardGroups { get; private set; } = [];
    public int SelectedInspectorTabIndex { get => _selectedInspectorTabIndex; set => SetProperty(ref _selectedInspectorTabIndex, value); }

    private static Dictionary<string, int> NodeOrder(Models.Templates.Documents.TemplateDefinition? definition) {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        void Visit(Models.Templates.Documents.DesignNode node) {
            order.TryAdd(node.NodeId, order.Count);
            if (node is Models.Templates.Documents.ContainerNode container) foreach (var child in container.Children) Visit(child.Node);
        }
        foreach (var bar in definition?.InfoBars ?? []) Visit(bar.Root);
        return order;
    }

    private void RefreshObjectCards() {
        var previous = ObjectCards.ToDictionary(card => card.Target, card => card.IsExpanded);
        var previousBlocks = ObjectCards.SelectMany(card => card.Blocks.Select(block => (Key: (card.Target, block.Kind), block.IsExpanded)))
            .ToDictionary(item => item.Key, item => item.IsExpanded);
        DisposeCards();
        var allFields = Fields.ToArray();
        var outputContext = CaptureInspectorOutputContext();
        var instance = ActiveInstance;
        var photo = Session.SelectedImage;
        var metadata = photo is null ? null : Session.CaptureMetadataOverride(photo)?.ApplyTo(photo.Metadata) ?? photo.Metadata;
        var definition = instance?.Snapshot.Definition;
        // A brand group's logos and separator are edited together on the group's card.
        var cards = allFields.GroupBy(field => GalleryLogoGroup.CardTarget(definition, field.Field.Target)).Select(group => {
            var fields = group.ToArray();
            bool CanResetAppearance() => CanEditInstanceFields && !IsFlushingEdits && ReferenceEquals(Session.SelectedImage, photo)
                && ReferenceEquals(ActiveInstance, instance) && fields.All(Fields.Contains);
            return new GalleryObjectCardViewModel(fields, allFields, instance?.Snapshot.Definition, _fieldFonts, _localization, outputContext,
                resetAppearance: selected => CanResetAppearance() ? ResetFieldsAsync(selected) : Task.CompletedTask,
                canResetAppearance: CanResetAppearance, metadata: metadata, target: group.Key);
        }).ToArray();
        // Cards follow the template's own order (as drawn), not the order fields were exposed in.
        var order = NodeOrder(definition);
        cards = cards.OrderBy(card => card.Target is Models.Templates.Documents.NodeCapabilityTarget node && order.TryGetValue(node.NodeId, out var index) ? index : int.MaxValue).ToArray();
        var groups = cards.GroupBy(card => card.Region).ToArray();
        ObjectCardGroups = groups.Select(group => new GalleryObjectCardGroupViewModel(group.Key, group.ToArray(), groups.Length > 1)).ToArray();
        ObjectCards = ObjectCardGroups.SelectMany(group => group.Cards).ToArray();
        var firstCommon = ObjectCards.FirstOrDefault(card => card.HasTextContent) ?? ObjectCards.FirstOrDefault();
        // One card is open at a time: keep the one that was open, otherwise open the first text object.
        var open = ObjectCards.FirstOrDefault(card => previous.TryGetValue(card.Target, out var expanded) && expanded)
            ?? (previous.Count == 0 || !ObjectCards.Any(card => previous.ContainsKey(card.Target)) ? firstCommon : null);
        foreach (var card in ObjectCards) {
            card.IsExpanded = ReferenceEquals(card, open);
            card.PropertyChanged += OnObjectCardChanged;
            foreach (var block in card.Blocks) {
                if (previousBlocks.TryGetValue((card.Target, block.Kind), out var blockExpanded)) block.IsExpanded = blockExpanded;
            }
        }
        OnPropertyChanged(nameof(ObjectCards));
        OnPropertyChanged(nameof(ObjectCardGroups));
    }

    private void OnObjectCardChanged(object? sender, PropertyChangedEventArgs e) {
        if (_collapsingOtherCards || e.PropertyName != nameof(GalleryObjectCardViewModel.IsExpanded)
            || sender is not GalleryObjectCardViewModel { IsExpanded: true } opened) return;
        _collapsingOtherCards = true;
        try { foreach (var card in ObjectCards) if (!ReferenceEquals(card, opened)) card.IsExpanded = false; }
        finally { _collapsingOtherCards = false; }
    }

    private void DisposeCards() {
        foreach (var card in ObjectCards) {
            card.PropertyChanged -= OnObjectCardChanged;
            card.Dispose();
        }
    }

    private ContainerOutputContext? CaptureInspectorOutputContext() {
        if (Session.SelectedImage is not { } photo) return null;
        try { return new(photo.NormalizedPixelSize, photo.NormalizedPixelSize, CapturePpi()); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private void DisposeInspectorCards() {
        DisposeCards();
        ObjectCards = [];
        ObjectCardGroups = [];
    }
}
