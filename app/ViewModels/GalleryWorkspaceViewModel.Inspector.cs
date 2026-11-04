using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private bool _isWatermarkSectionExpanded = true;
    private bool _isOutputSectionExpanded = true;
    private bool _isTextSectionExpanded = true;
    private bool _isFontSectionExpanded = true;
    private bool _isAdvancedSectionExpanded;
    private int _selectedInspectorTabIndex;

    public IReadOnlyList<GalleryObjectCardViewModel> ObjectCards { get; private set; } = [];
    public int SelectedInspectorTabIndex { get => _selectedInspectorTabIndex; set => SetProperty(ref _selectedInspectorTabIndex, value); }

    public IReadOnlyList<GalleryFieldEditorViewModel> WatermarkFields { get; private set; } = [];
    public IReadOnlyList<GalleryFieldEditorViewModel> TextFields { get; private set; } = [];
    public IReadOnlyList<GalleryFieldEditorViewModel> FontFields { get; private set; } = [];
    public IReadOnlyList<GalleryFieldEditorViewModel> AdvancedFields { get; private set; } = [];
    public bool HasWatermarkFields => WatermarkFields.Count != 0;
    public bool HasTextFields => TextFields.Count != 0;
    public bool HasFontFields => FontFields.Count != 0;
    public bool HasAdvancedFields => AdvancedFields.Count != 0;

    public bool IsWatermarkSectionExpanded {
        get => _isWatermarkSectionExpanded;
        set => SetProperty(ref _isWatermarkSectionExpanded, value);
    }

    public bool IsOutputSectionExpanded {
        get => _isOutputSectionExpanded;
        set => SetProperty(ref _isOutputSectionExpanded, value);
    }

    public bool IsTextSectionExpanded {
        get => _isTextSectionExpanded;
        set => SetProperty(ref _isTextSectionExpanded, value);
    }

    public bool IsFontSectionExpanded {
        get => _isFontSectionExpanded;
        set => SetProperty(ref _isFontSectionExpanded, value);
    }

    public bool IsAdvancedSectionExpanded {
        get => _isAdvancedSectionExpanded;
        set => SetProperty(ref _isAdvancedSectionExpanded, value);
    }

    private void RefreshInspectorGroups() {
        var previous = ObjectCards.ToDictionary(card => card.Target, card => card.IsExpanded);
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
        var firstCommon = ObjectCards.FirstOrDefault(card => card.ContentFields.Any(field => field.IsTextContent)) ?? ObjectCards.FirstOrDefault();
        foreach (var card in ObjectCards) card.IsExpanded = previous.TryGetValue(card.Target, out var expanded) ? expanded : ReferenceEquals(card, firstCommon);
        OnPropertyChanged(nameof(ObjectCards));
        // Project the cached editors themselves so grouping never resets pending input.
        WatermarkFields = Fields.Where(field => InspectorGroup(field) == "watermark").ToArray();
        TextFields = Fields.Where(field => InspectorGroup(field) == "text").ToArray();
        FontFields = Fields.Where(field => InspectorGroup(field) == "font").ToArray();
        AdvancedFields = Fields.Where(field => InspectorGroup(field) == "advanced").ToArray();
        foreach (var name in new[] {
            nameof(WatermarkFields), nameof(TextFields), nameof(FontFields), nameof(AdvancedFields),
            nameof(HasWatermarkFields), nameof(HasTextFields), nameof(HasFontFields), nameof(HasAdvancedFields),
        }) OnPropertyChanged(name);
    }

    private ContainerOutputContext? CaptureInspectorOutputContext() {
        if (Session.SelectedImage is not { } photo) return null;
        try { return new(photo.NormalizedPixelSize, photo.NormalizedPixelSize, CapturePpi()); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static string InspectorGroup(GalleryFieldEditorViewModel field) => field.Field.Rule.Property switch {
        "node.enabled" or "graphic.source" or "graphic.assetId" or "formatting.cameraModelSymbols" => "watermark",
        "text.content" or "formatting.locale" => "text",
        var property when property.StartsWith("text.font", StringComparison.Ordinal)
            || property is "text.lineHeight" or "text.foreground" => "font",
        _ => "advanced",
    };

    private void DisposeInspectorCards() {
        foreach (var card in ObjectCards) card.Dispose();
        ObjectCards = [];
    }
}
