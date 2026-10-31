namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private bool _isWatermarkSectionExpanded = true;
    private bool _isOutputSectionExpanded = true;
    private bool _isTextSectionExpanded = true;
    private bool _isFontSectionExpanded = true;
    private bool _isAdvancedSectionExpanded;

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

    private static string InspectorGroup(GalleryFieldEditorViewModel field) => field.Field.Rule.Property switch {
        "node.enabled" or "graphic.source" or "graphic.assetId" or "formatting.cameraModelSymbols" => "watermark",
        "text.content" or "formatting.locale" => "text",
        var property when property.StartsWith("text.font", StringComparison.Ordinal)
            || property is "text.lineHeight" or "text.foreground" => "font",
        _ => "advanced",
    };
}
