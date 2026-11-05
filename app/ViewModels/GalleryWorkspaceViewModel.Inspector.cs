using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private int _selectedInspectorTabIndex;

    public IReadOnlyList<GalleryObjectCardViewModel> ObjectCards { get; private set; } = [];
    public int SelectedInspectorTabIndex { get => _selectedInspectorTabIndex; set => SetProperty(ref _selectedInspectorTabIndex, value); }

    private void RefreshObjectCards() {
        var previous = ObjectCards.ToDictionary(card => card.Target, card => card.IsExpanded);
        var previousBlocks = ObjectCards.SelectMany(card => card.Blocks.Select(block => (Key: (card.Target, block.Kind), block.IsExpanded)))
            .ToDictionary(item => item.Key, item => item.IsExpanded);
        foreach (var card in ObjectCards) card.Dispose();
        var allFields = Fields.ToArray();
        var outputContext = CaptureInspectorOutputContext();
        var instance = ActiveInstance;
        var photo = Session.SelectedImage;
        ObjectCards = allFields.GroupBy(field => field.Field.Target).Select(group => {
            var fields = group.ToArray();
            bool CanResetAppearance() => CanEditInstanceFields && !IsFlushingEdits && ReferenceEquals(Session.SelectedImage, photo)
                && ReferenceEquals(ActiveInstance, instance) && fields.All(Fields.Contains);
            return new GalleryObjectCardViewModel(fields, allFields, instance?.Snapshot.Definition, _fieldFonts, _localization, outputContext,
                resetAppearance: selected => CanResetAppearance() ? ResetFieldsAsync(selected) : Task.CompletedTask,
                canResetAppearance: CanResetAppearance);
        }).ToArray();
        var firstCommon = ObjectCards.FirstOrDefault(card => card.HasTextContent) ?? ObjectCards.FirstOrDefault();
        foreach (var card in ObjectCards) {
            card.IsExpanded = previous.TryGetValue(card.Target, out var expanded) ? expanded : ReferenceEquals(card, firstCommon);
            foreach (var block in card.Blocks) {
                if (previousBlocks.TryGetValue((card.Target, block.Kind), out var blockExpanded)) block.IsExpanded = blockExpanded;
            }
        }
        OnPropertyChanged(nameof(ObjectCards));
    }

    private ContainerOutputContext? CaptureInspectorOutputContext() {
        if (Session.SelectedImage is not { } photo) return null;
        try { return new(photo.NormalizedPixelSize, photo.NormalizedPixelSize, CapturePpi()); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private void DisposeInspectorCards() {
        foreach (var card in ObjectCards) card.Dispose();
        ObjectCards = [];
    }
}
