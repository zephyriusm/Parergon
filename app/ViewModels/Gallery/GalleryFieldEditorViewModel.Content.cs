namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryFieldEditorViewModel
{
    public bool ShowModeSelector  => HasModeOptions && !IsTextContent && !IsLogoPicker;
    public bool ShowAssetSelector => IsRegisteredGraphic && !IsLogoPicker;

    private Func<string, string?>? _metadataPreview;
    private bool                   _showsFieldExamples;

    public bool ShowsFieldExamples
    {
        get => _showsFieldExamples;
        internal set
        {
            if (!SetProperty(ref _showsFieldExamples, value))
            {
                return;
            }

            _chipFieldOptions = null;
            OnPropertyChanged(nameof(ChipFieldOptions));
            OnPropertyChanged(nameof(CustomTextExample));
        }
    }

    public string? CustomTextExample => ShowsFieldExamples
        ? Text("Gallery_FieldExampleCustomText", "My photography")
        : null;

    /// <summary>Resolves a metadata field on the previewed photo, so field choices show their actual value.</summary>
    internal Func<string, string?>? MetadataPreview
    {
        get => _metadataPreview;
        set
        {
            _metadataPreview = value;
            RefreshChipPreviews();
        }
    }
}
