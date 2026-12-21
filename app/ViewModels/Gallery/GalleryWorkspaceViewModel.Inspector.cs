using System.ComponentModel;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private int _selectedInspectorTabIndex;

    private bool _collapsingOtherCards;

    public IReadOnlyList<GalleryObjectCardViewModel> ObjectCards
    {
        get;
        private set;
    } = [];

    /// <summary>Cards grouped by frame edge or overlay, in template order; titles show only when there are several groups.</summary>
    public IReadOnlyList<GalleryObjectCardGroupViewModel> ObjectCardGroups
    {
        get;
        private set;
    } = [];

    public int SelectedInspectorTabIndex
    {
        get => _selectedInspectorTabIndex;
        set => SetProperty(ref _selectedInspectorTabIndex, value);
    }

    private void RefreshObjectCards()
    {
        var previous = ObjectCards.ToDictionary(card => card.Target, card => card.IsExpanded);
        var previousSplit = ObjectCards.Where(card => card.IsComposite)
            .ToDictionary(card => card.Target, card => card.IsSplit);
        var previousRows = ObjectCards.SelectMany(card => card.Rows)
            .ToDictionary(row => row.Target, row => row.IsExpanded);
        var previousBlocks = ObjectCards.SelectMany(card => card.Rows.Prepend(card))
            .SelectMany(card => card.Blocks.Select(block => (Key: (card.Target, block.Kind), block.IsExpanded)))
            .ToDictionary(item => item.Key, item => item.IsExpanded);
        DisposeCards();
        var allFields     = Fields.ToArray();
        var outputContext = CaptureInspectorOutputContext();
        var instance      = ActiveInstance;
        var photo         = Session.SelectedImage;
        var metadata = photo is null
            ? null
            : Session.CaptureMetadataOverride(photo)?.ApplyTo(photo.Metadata) ?? photo.Metadata;
        var definition = instance?.Snapshot.Definition;

        GalleryObjectCardViewModel Card(IReadOnlyList<GalleryFieldEditorViewModel> fields, CapabilityTarget target,
            IReadOnlyList<GalleryObjectCardViewModel>? rows = null)
        {
            var resettable = rows is null ? fields : [.. fields, .. rows.SelectMany(row => row.CardFields)];

            bool CanResetAppearance() => CanEditInstanceFields && !IsFlushingEdits &&
                                         ReferenceEquals(Session.SelectedImage, photo)
                                         && ReferenceEquals(ActiveInstance, instance) &&
                                         resettable.All(Fields.Contains);

            return new GalleryObjectCardViewModel(fields, allFields, definition, _fieldFonts, _localization,
                outputContext,
                resetAppearance: selected => CanResetAppearance() ? ResetFieldsAsync(selected) : Task.CompletedTask,
                canResetAppearance: CanResetAppearance, metadata: metadata, target: target, rows: rows);
        }

        ObjectCardGroups = GalleryObjectCardBuilder.Build(allFields, definition, Card);
        ObjectCards      = ObjectCardGroups.SelectMany(group => group.Cards).ToArray();
        var firstCommon = ObjectCards.FirstOrDefault(card => card.HasTextContent) ?? ObjectCards.FirstOrDefault();
        // One card is open at a time: keep the one that was open, otherwise open the first text object.
        var open = ObjectCards.FirstOrDefault(card => previous.TryGetValue(card.Target, out var expanded) && expanded)
                   ?? (previous.Count == 0 || !ObjectCards.Any(card => previous.ContainsKey(card.Target))
                       ? firstCommon
                       : null);
        foreach (var card in ObjectCards)
        {
            card.IsExpanded = ReferenceEquals(card, open);
            if (previousSplit.TryGetValue(card.Target, out var split))
            {
                card.IsSplit = split;
            }

            foreach (var row in card.Rows)
            {
                if (previousRows.TryGetValue(row.Target, out var rowExpanded) && rowExpanded)
                {
                    row.IsExpanded = true;
                }
            }

            card.PropertyChanged += OnObjectCardChanged;
            foreach (var block in card.Rows.Prepend(card)
                         .SelectMany(item => item.Blocks.Select(block => (item.Target, block))))
            {
                if (previousBlocks.TryGetValue((block.Target, block.block.Kind), out var blockExpanded))
                {
                    block.block.IsExpanded = blockExpanded;
                }
            }
        }

        OnPropertyChanged(nameof(ObjectCards));
        OnPropertyChanged(nameof(ObjectCardGroups));
    }

    private void OnObjectCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_collapsingOtherCards || e.PropertyName != nameof(GalleryObjectCardViewModel.IsExpanded)
                                  || sender is not GalleryObjectCardViewModel { IsExpanded: true } opened)
        {
            return;
        }

        _collapsingOtherCards = true;
        try
        {
            foreach (var card in ObjectCards)
            {
                if (!ReferenceEquals(card, opened))
                {
                    card.IsExpanded = false;
                }
            }
        }
        finally
        {
            _collapsingOtherCards = false;
        }
    }

    private void DisposeCards()
    {
        foreach (var card in ObjectCards)
        {
            card.PropertyChanged -= OnObjectCardChanged;
            card.Dispose();
        }
    }

    private ContainerOutputContext? CaptureInspectorOutputContext()
    {
        if (Session.SelectedImage is not { } photo)
        {
            return null;
        }

        try
        {
            var sourceCrop  = photo.Crop.Region.IsFullFrame ? (Models.Rendering.NormalizedCropRect?)null : photo.Crop.Region;
            var croppedSize = photo.CroppedPixelSize;
            return new(photo.NormalizedPixelSize, croppedSize, CapturePpi(), sourceCrop);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void DisposeInspectorCards()
    {
        DisposeCards();
        ObjectCards      = [];
        ObjectCardGroups = [];
    }
}
