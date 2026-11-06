namespace Parergon.App.ViewModels;

public sealed partial class GalleryFieldEditorViewModel {
    public bool ShowModeSelector => HasModeOptions && !IsTextContent && !IsLogoPicker;
    public bool ShowAssetSelector => IsRegisteredGraphic && !IsLogoPicker;

    private Func<string, string?>? _metadataPreview;

    /// <summary>Resolves a metadata field on the previewed photo, so field choices show their actual value.</summary>
    internal Func<string, string?>? MetadataPreview {
        get => _metadataPreview;
        set {
            _metadataPreview = value;
            RefreshChipPreviews();
        }
    }
}
