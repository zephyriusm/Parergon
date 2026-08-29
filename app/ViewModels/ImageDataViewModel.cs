using System.Collections.ObjectModel;
using Watermark.App.Models.Images;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

/// <summary>
/// Owns the Inspector-only state for the currently selected image. Loading
/// and failure states intentionally replace the rows so stale metadata is
/// never shown for a newly selected source.
/// </summary>
public sealed class ImageDataViewModel : ViewModelBase {
    private readonly ILocalizationService _localizationService;
    private string _clipboardText = string.Empty;
    private string _fileName = string.Empty;
    private string _placeholder;
    private PlaceholderState _placeholderState = PlaceholderState.NoSelection;

    public ImageDataViewModel(ILocalizationService? localizationService = null) {
        _localizationService = localizationService ?? LocalizationService.English;
        _placeholder = GetPlaceholder();
    }

    public ObservableCollection<ImageDataField> Fields { get; } = [];

    public string ClipboardText {
        get => _clipboardText;
        private set {
            if (SetProperty(ref _clipboardText, value)) {
                OnPropertyChanged(nameof(CanCopy));
            }
        }
    }

    public string FileName {
        get => _fileName;
        private set {
            if (SetProperty(ref _fileName, value)) {
                OnPropertyChanged(nameof(HasFileName));
            }
        }
    }

    public string Placeholder {
        get => _placeholder;
        private set => SetProperty(ref _placeholder, value);
    }

    public bool CanCopy => HasFields && !string.IsNullOrEmpty(ClipboardText);

    public bool HasFields => Fields.Count > 0;

    public bool HasFileName => !string.IsNullOrEmpty(FileName);

    public bool IsPlaceholderVisible => !HasFields;

    public void Clear() {
        SetState(string.Empty, PlaceholderState.NoSelection, null);
    }

    public void BeginLoading(string fileName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        SetState(fileName, PlaceholderState.Loading, null);
    }

    public void SetUnavailable(string fileName) {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        SetState(fileName, PlaceholderState.Unavailable, null);
    }

    public void SetPresentation(ImageDataPresentation presentation) {
        ArgumentNullException.ThrowIfNull(presentation);
        SetState(presentation.FileName, PlaceholderState.None, presentation);
    }

    public void RefreshLocalization() {
        Placeholder = GetPlaceholder();
    }

    private void SetState(
        string fileName,
        PlaceholderState placeholderState,
        ImageDataPresentation? presentation) {
        Fields.Clear();
        if (presentation is not null) {
            foreach (var field in presentation.Fields) {
                Fields.Add(field);
            }
        }

        _placeholderState = placeholderState;
        FileName = fileName;
        Placeholder = GetPlaceholder();
        ClipboardText = presentation?.ClipboardText ?? string.Empty;
        OnPropertyChanged(nameof(HasFields));
        OnPropertyChanged(nameof(IsPlaceholderVisible));
        OnPropertyChanged(nameof(CanCopy));
    }

    private string GetPlaceholder() {
        return _placeholderState switch {
            PlaceholderState.NoSelection => _localizationService.Get(
                "ImageData_NoImageSelected",
                "No image selected"),
            PlaceholderState.Loading => _localizationService.Get(
                "ImageData_Loading",
                "Loading…"),
            PlaceholderState.Unavailable => _localizationService.Get(
                "ImageData_Unavailable",
                "Image data unavailable"),
            _ => string.Empty,
        };
    }

    private enum PlaceholderState {
        None,
        NoSelection,
        Loading,
        Unavailable,
    }
}
