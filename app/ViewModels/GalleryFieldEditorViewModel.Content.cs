namespace Parergon.App.ViewModels;

public sealed partial class GalleryFieldEditorViewModel {
    private const string MetadataContentOptionPrefix = "metadata:";
    private IReadOnlyList<GalleryFieldOption>? _contentOptions;
    private bool _settingContentOption;

    public bool ShowModeSelector => HasModeOptions && !IsTextContent;

    public IReadOnlyList<GalleryFieldOption> ContentOptions => !IsTextContent ? [] : _contentOptions ??= [
        .. ModeOptions.Where(option => option.Value == "original"),
        .. MetadataOptions.Select(option => new GalleryFieldOption(MetadataContentOptionPrefix + option.Value, option.Label)),
        .. ModeOptions.Where(option => option.Value == "literal"),
    ];

    public GalleryFieldOption? SelectedContentOption {
        get {
            var value = SelectedMode.Value == "metadata" ? MetadataContentOptionPrefix + MetadataField : SelectedMode.Value;
            return ContentOptions.FirstOrDefault(option => option.Value == value);
        }
        set {
            if (!IsEditable || !IsTextContent || value is null
                || ContentOptions.FirstOrDefault(option => option.Value == value.Value) is not { } option) return;
            _settingContentOption = true;
            try {
                if (option.Value.StartsWith(MetadataContentOptionPrefix, StringComparison.Ordinal)) {
                    MetadataField = option.Value[MetadataContentOptionPrefix.Length..];
                    SelectedMode = ModeOptions.First(mode => mode.Value == "metadata");
                } else {
                    SelectedMode = ModeOptions.First(mode => mode.Value == option.Value);
                }
            } finally {
                _settingContentOption = false;
                NotifyContentSelectionChanged();
            }
        }
    }

    private void NotifyContentSelectionChanged() {
        if (!_settingContentOption) OnPropertyChanged(nameof(SelectedContentOption));
    }
}
