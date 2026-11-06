namespace Parergon.App.ViewModels;

public sealed partial class GalleryFieldEditorViewModel {
    private const string MetadataContentOptionPrefix = "metadata:";
    private IReadOnlyList<GalleryFieldOption>? _contentOptions;
    private bool _settingContentOption;

    public bool ShowModeSelector => HasModeOptions && !IsTextContent && !IsLogoPicker;
    public bool ShowAssetSelector => IsRegisteredGraphic && !IsLogoPicker;

    private Func<string, string?>? _metadataPreview;

    /// <summary>Resolves a metadata field on the previewed photo, so content choices show their actual value.</summary>
    internal Func<string, string?>? MetadataPreview {
        get => _metadataPreview;
        set {
            _metadataPreview = value;
            _contentOptions = null;
            OnPropertyChanged(nameof(ContentOptions));
            OnPropertyChanged(nameof(SelectedContentOption));
        }
    }

    public IReadOnlyList<GalleryFieldOption> ContentOptions => !IsTextContent ? [] : _contentOptions ??= [
        .. ModeOptions.Where(option => option.Value == "original"),
        .. MetadataOptions.Select(option => new GalleryFieldOption(MetadataContentOptionPrefix + option.Value, option.Label,
            _metadataPreview?.Invoke(option.Value))),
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
