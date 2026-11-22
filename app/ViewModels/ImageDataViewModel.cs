using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// Owns the Inspector-only state for the currently selected image. Loading
/// and failure states intentionally replace the rows so stale metadata is
/// never shown for a newly selected source.
/// </summary>
public sealed class ImageDataViewModel : ViewModelBase
{
    private readonly ILocalizationService           _localizationService;
    private          Action<ImageMetadataOverride>? _applyOverride;
    private          ImageMetadata?                 _metadata;
    private          ImageDataEditDraftViewModel?   _draft;
    private          bool                           _isEditing;
    private          string                         _clipboardText = string.Empty;
    private          string                         _fileName      = string.Empty;
    private          string                         _placeholder;
    private          PlaceholderState               _placeholderState = PlaceholderState.NoSelection;

    public ImageDataViewModel(
        ILocalizationService? localizationService = null,
        Action<ImageMetadataOverride>? applyOverride = null)
    {
        _localizationService = localizationService ?? LocalizationService.English;
        _applyOverride       = applyOverride;
        _placeholder         = GetPlaceholder();
        BeginEditCommand     = new RelayCommand(BeginEdit, () => CanEdit && !IsEditing);
        CompleteEditCommand  = new RelayCommand(CompleteEdit, () => CanEdit && IsEditing);
        CancelEditCommand    = new RelayCommand(CancelEdit, () => IsEditing);
    }

    public ObservableCollection<ImageDataField> Fields
    {
        get;
    } = [];

    public ObservableCollection<ImageDataField> ReadOnlyFields
    {
        get;
    } = [];

    public IRelayCommand BeginEditCommand
    {
        get;
    }

    public IRelayCommand CompleteEditCommand
    {
        get;
    }

    public IRelayCommand CancelEditCommand
    {
        get;
    }

    public ImageDataEditDraftViewModel? Draft
    {
        get => _draft;
        private set => SetProperty(ref _draft, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        private set
        {
            if (SetProperty(ref _isEditing, value))
            {
                NotifyEditorStateChanged();
            }
        }
    }

    public bool IsViewing => HasFields && !IsEditing;
    public bool CanEdit   => HasFields && _metadata is not null && _applyOverride is not null;

    public string ClipboardText
    {
        get => _clipboardText;
        private set
        {
            if (SetProperty(ref _clipboardText, value))
            {
                OnPropertyChanged(nameof(CanCopy));
            }
        }
    }

    public string FileName
    {
        get => _fileName;
        private set
        {
            if (SetProperty(ref _fileName, value))
            {
                OnPropertyChanged(nameof(HasFileName));
            }
        }
    }

    public string Placeholder
    {
        get => _placeholder;
        private set => SetProperty(ref _placeholder, value);
    }

    public bool CanCopy => HasFields && !string.IsNullOrEmpty(ClipboardText);

    public bool HasFields => Fields.Count > 0;

    public bool HasFileName => !string.IsNullOrEmpty(FileName);

    public bool IsPlaceholderVisible => !HasFields;

    public void Clear()
    {
        SetState(string.Empty, PlaceholderState.NoSelection, null);
    }

    public void BeginLoading(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        SetState(fileName, PlaceholderState.Loading, null);
    }

    public void SetUnavailable(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        SetState(fileName, PlaceholderState.Unavailable, null);
    }

    public void SetPresentation(ImageDataPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        if (presentation.FileName != FileName)
        {
            CancelEdit();
            _metadata = null;
        }

        SetState(presentation.FileName, PlaceholderState.None, presentation);
    }

    public void SetImage(ImageDataPresentation presentation, ImageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(metadata);
        CancelEdit();
        SetState(presentation.FileName, PlaceholderState.None, presentation);
        _metadata = metadata;
        NotifyEditorStateChanged();
    }

    public void ConfigureContext(ImageMetadata? metadata, Action<ImageMetadataOverride>? applyOverride)
    {
        if (metadata is null)
        {
            CancelEdit();
        }

        _metadata      = metadata;
        _applyOverride = applyOverride;
        NotifyEditorStateChanged();
    }

    public void RefreshLocalization()
    {
        Placeholder = GetPlaceholder();
        Draft?.RefreshLocalization();
    }

    private void BeginEdit()
    {
        if (!CanEdit || IsEditing)
        {
            return;
        }

        Draft     = new ImageDataEditDraftViewModel(_metadata!, _localizationService);
        IsEditing = true;
    }

    private void CompleteEdit()
    {
        if (!CanEdit || !IsEditing || Draft is null || !Draft.TryCreateOverride(out var patch))
        {
            return;
        }

        CancelEdit();
        if (!patch.IsEmpty)
        {
            _metadata = patch.ApplyTo(_metadata!);
            _applyOverride!(patch);
        }
    }

    private void CancelEdit()
    {
        IsEditing = false;
        Draft     = null;
    }

    private void NotifyEditorStateChanged()
    {
        OnPropertyChanged(nameof(IsViewing));
        OnPropertyChanged(nameof(CanEdit));
        BeginEditCommand.NotifyCanExecuteChanged();
        CompleteEditCommand.NotifyCanExecuteChanged();
        CancelEditCommand.NotifyCanExecuteChanged();
    }

    private void SetState(
        string fileName,
        PlaceholderState placeholderState,
        ImageDataPresentation? presentation)
    {
        if (presentation is null)
        {
            CancelEdit();
            _metadata = null;
        }

        Fields.Clear();
        ReadOnlyFields.Clear();
        if (presentation is not null)
        {
            for (var index = 0; index < presentation.Fields.Count; index++)
            {
                var field = presentation.Fields[index];
                Fields.Add(field);
                if (index < 2 || index == 6)
                {
                    ReadOnlyFields.Add(field);
                }
            }
        }

        _placeholderState = placeholderState;
        FileName          = fileName;
        Placeholder       = GetPlaceholder();
        ClipboardText     = presentation?.ClipboardText ?? string.Empty;
        OnPropertyChanged(nameof(HasFields));
        OnPropertyChanged(nameof(IsPlaceholderVisible));
        OnPropertyChanged(nameof(CanCopy));
        NotifyEditorStateChanged();
    }

    private string GetPlaceholder()
    {
        return _placeholderState switch
        {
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

    private enum PlaceholderState
    {
        None,
        NoSelection,
        Loading,
        Unavailable,
    }
}
