using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Shared;

public enum ImageDataEditMode
{
    None,
    Single,
    Batch
}

/// <summary>
/// Owns the Inspector state for the currently selected image and optional Gallery batch EXIF editing.
/// Loading and failure states intentionally replace the rows so stale metadata is never shown for a
/// newly selected source, while an active batch draft stays intact across photo navigation.
/// </summary>
public sealed class ImageDataViewModel : ViewModelBase
{
    private readonly ILocalizationService           _localizationService;
    private readonly bool                           _allowBatchEdit;
    private          Action<ImageMetadataOverride>? _applyOverride;
    private          Action<ImageMetadataOverride>? _applyBatchOverride;
    private          Action?                        _resetSingleOverride;
    private          Action?                        _resetBatchOverride;
    private          ImageMetadata?                 _metadata;
    private          ImageMetadata?                 _originalMetadata;
    private          ImageDataEditDraftViewModel?   _draft;
    private          ImageDataEditMode              _editMode     = ImageDataEditMode.None;
    private          string                         _clipboardText = string.Empty;
    private          string                         _fileName      = string.Empty;
    private          string                         _placeholder;
    private          PlaceholderState               _placeholderState = PlaceholderState.NoSelection;
    private          bool                           _isReadOnlyLocked;
    private          string                         _readOnlyNotice = string.Empty;
    private          bool                           _hasCurrentOverride;
    private          bool                           _hasSelectedOverrides;
    private          int                            _totalPhotoCount;
    private          int                            _selectedPhotoCount;
    private          bool                           _isGeneralSectionExpanded = true;
    private          bool                           _isGearSectionExpanded;
    private          bool                           _isShootingSectionExpanded;

    public ImageDataViewModel(
        ILocalizationService? localizationService = null,
        Action<ImageMetadataOverride>? applyOverride = null,
        Action<ImageMetadataOverride>? applyBatchOverride = null,
        Action? resetSingleOverride = null,
        Action? resetBatchOverride = null,
        bool allowBatchEdit = false)
    {
        _localizationService = localizationService ?? LocalizationService.English;
        _applyOverride       = applyOverride;
        _applyBatchOverride  = applyBatchOverride;
        _resetSingleOverride = resetSingleOverride;
        _resetBatchOverride  = resetBatchOverride;
        _allowBatchEdit      = allowBatchEdit;
        _placeholder         = GetPlaceholder();
        BeginEditCommand     = new RelayCommand(BeginEdit, () => CanEdit && !IsEditing);
        BeginBatchEditCommand = new RelayCommand(BeginBatchEdit, () => CanBatchEdit);
        CompleteEditCommand  = new RelayCommand(CompleteEdit, CanCompleteEdit);
        CancelEditCommand    = new RelayCommand(CancelEdit, () => IsEditing);
        ResetCurrentCommand  = new RelayCommand(ResetCurrent, () => CanResetCurrent);
        ResetBatchCommand    = new RelayCommand(ResetBatch, () => CanResetBatch);
        RestoreDraftToOriginalCommand = new RelayCommand(RestoreDraftToOriginal, () => CanRestoreDraftToOriginal);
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

    public IRelayCommand BeginBatchEditCommand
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

    public IRelayCommand ResetCurrentCommand
    {
        get;
    }

    public IRelayCommand ResetBatchCommand
    {
        get;
    }

    public IRelayCommand RestoreDraftToOriginalCommand
    {
        get;
    }

    public bool CanRestoreDraftToOriginal => IsSingleEditing && Draft is { HasAnyDirty: true };

    public ImageDataEditDraftViewModel? Draft
    {
        get => _draft;
        private set
        {
            if (ReferenceEquals(_draft, value))
            {
                return;
            }

            if (_draft is not null)
            {
                _draft.PropertyChanged -= OnDraftPropertyChanged;
            }

            _draft = value;
            if (_draft is not null)
            {
                _draft.PropertyChanged += OnDraftPropertyChanged;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(ConfirmButtonLabel));
            CompleteEditCommand.NotifyCanExecuteChanged();
        }
    }

    public ImageDataEditMode EditMode
    {
        get => _editMode;
        private set
        {
            if (SetProperty(ref _editMode, value))
            {
                OnPropertyChanged(nameof(IsEditing));
                OnPropertyChanged(nameof(IsSingleEditing));
                OnPropertyChanged(nameof(IsBatchEditing));
                NotifyEditorStateChanged();
            }
        }
    }

    public bool AllowBatchEdit => _allowBatchEdit;
    public bool IsEditing      => _editMode != ImageDataEditMode.None;
    public bool IsSingleEditing => _editMode == ImageDataEditMode.Single;
    public bool IsBatchEditing  => _editMode == ImageDataEditMode.Batch;
    public bool IsViewing      => HasFields && !IsEditing;
    public bool CanEdit        => HasFields && _metadata is not null && _applyOverride is not null && !IsReadOnlyLocked;
    public bool CanBatchEdit   => AllowBatchEdit && !IsEditing && HasAnyPhotos && _applyBatchOverride is not null;

    public bool IsReadOnlyLocked
    {
        get => _isReadOnlyLocked;
        private set
        {
            if (SetProperty(ref _isReadOnlyLocked, value))
            {
                OnPropertyChanged(nameof(HasReadOnlyNotice));
                NotifyEditorStateChanged();
            }
        }
    }

    public string ReadOnlyNotice
    {
        get => _readOnlyNotice;
        private set
        {
            if (SetProperty(ref _readOnlyNotice, value))
            {
                OnPropertyChanged(nameof(HasReadOnlyNotice));
            }
        }
    }

    public bool HasReadOnlyNotice => IsReadOnlyLocked && !string.IsNullOrWhiteSpace(ReadOnlyNotice);

    public bool HasCurrentOverride
    {
        get => _hasCurrentOverride;
        private set
        {
            if (SetProperty(ref _hasCurrentOverride, value))
            {
                NotifyEditorStateChanged();
            }
        }
    }

    public bool HasSelectedOverrides
    {
        get => _hasSelectedOverrides;
        private set
        {
            if (SetProperty(ref _hasSelectedOverrides, value))
            {
                NotifyEditorStateChanged();
            }
        }
    }

    public int TotalPhotoCount
    {
        get => _totalPhotoCount;
        private set
        {
            if (SetProperty(ref _totalPhotoCount, value))
            {
                OnPropertyChanged(nameof(HasAnyPhotos));
                NotifyEditorStateChanged();
            }
        }
    }

    public bool HasAnyPhotos => TotalPhotoCount > 0;

    public int SelectedPhotoCount
    {
        get => _selectedPhotoCount;
        private set
        {
            if (SetProperty(ref _selectedPhotoCount, value))
            {
                OnPropertyChanged(nameof(EditHeaderTitle));
                OnPropertyChanged(nameof(BatchSelectedBadgeText));
                OnPropertyChanged(nameof(ConfirmButtonLabel));
                NotifyEditorStateChanged();
            }
        }
    }

    public bool CanResetCurrent => !IsReadOnlyLocked && !IsBatchEditing && HasCurrentOverride && _resetSingleOverride is not null;
    public bool CanResetBatch   => IsBatchEditing && SelectedPhotoCount >= 1 && HasSelectedOverrides && _resetBatchOverride is not null;

    /// <summary>会话期内记住三个手风琴分组的展开状态，默认仅展开通用分组。</summary>
    public bool IsGeneralSectionExpanded
    {
        get => _isGeneralSectionExpanded;
        set => SetProperty(ref _isGeneralSectionExpanded, value);
    }

    public bool IsGearSectionExpanded
    {
        get => _isGearSectionExpanded;
        set => SetProperty(ref _isGearSectionExpanded, value);
    }

    public bool IsShootingSectionExpanded
    {
        get => _isShootingSectionExpanded;
        set => SetProperty(ref _isShootingSectionExpanded, value);
    }

    public string EditHeaderTitle => IsBatchEditing
        ? string.Format(
            _localizationService.Culture,
            _localizationService.Get("ImageData_BatchEditingTitleFormat", "Batch Edit · {0} selected"),
            SelectedPhotoCount)
        : _localizationService.Get("ImageData_Editing", "Editing");

    public string BatchSelectedBadgeText => string.Format(
        _localizationService.Culture,
        _localizationService.Get("ImageData_BatchSelectedBadgeFormat", "{0} selected"),
        SelectedPhotoCount);

    public string EditHeaderSubtitle => IsBatchEditing
        ? _localizationService.Get("ImageData_BatchSessionHint", "Only filled or cleared fields apply")
        : _localizationService.Get("ImageData_SessionOnly", "Export & frame only; original file unchanged");

    public string ConfirmButtonLabel
    {
        get
        {
            if (!IsBatchEditing)
            {
                return _localizationService.Get("ImageData_Done", "Done");
            }

            if (SelectedPhotoCount > 0 && Draft is { PendingBatchChangeCount: > 0 } draft)
            {
                return string.Format(
                    _localizationService.Culture,
                    _localizationService.Get("ImageData_BatchApplyFormat", "Apply {0} to {1}"),
                    draft.PendingBatchChangeCount,
                    SelectedPhotoCount);
            }

            return _localizationService.Get("ImageData_BatchApply", "Apply");
        }
    }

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

    public bool IsPlaceholderVisible => !HasFields && !IsBatchEditing;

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
            if (IsSingleEditing)
            {
                CancelEdit();
            }

            _metadata         = null;
            _originalMetadata = null;
        }

        SetState(presentation.FileName, PlaceholderState.None, presentation);
    }

    public void SetImage(
        ImageDataPresentation presentation,
        ImageMetadata metadata,
        ImageMetadata? originalMetadata = null)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(metadata);
        if (IsSingleEditing)
        {
            CancelEdit();
        }

        SetState(presentation.FileName, PlaceholderState.None, presentation);
        _metadata         = metadata;
        _originalMetadata = originalMetadata ?? metadata;
        NotifyEditorStateChanged();
    }

    public void ConfigureContext(ImageMetadata? metadata, Action<ImageMetadataOverride>? applyOverride)
    {
        if (metadata is null && IsSingleEditing)
        {
            CancelEdit();
        }

        _metadata         = metadata;
        _originalMetadata = metadata;
        _applyOverride    = applyOverride;
        NotifyEditorStateChanged();
    }

    public void ConfigureReadOnlyLock(bool isLocked, string? notice = null)
    {
        if (isLocked && IsSingleEditing)
        {
            CancelEdit();
        }

        ReadOnlyNotice   = notice ?? string.Empty;
        IsReadOnlyLocked = isLocked;
    }

    public void SetCurrentOverrideState(bool hasOverride) => HasCurrentOverride = hasOverride;

    public void UpdateBatchSelection(int totalPhotoCount, int selectedPhotoCount, bool hasSelectedOverrides)
    {
        TotalPhotoCount      = Math.Max(0, totalPhotoCount);
        SelectedPhotoCount   = Math.Max(0, selectedPhotoCount);
        HasSelectedOverrides = hasSelectedOverrides;
        if (TotalPhotoCount == 0 && IsBatchEditing)
        {
            CancelEdit();
        }
    }

    public void RefreshLocalization()
    {
        Placeholder = GetPlaceholder();
        Draft?.RefreshLocalization();
        OnPropertyChanged(nameof(EditHeaderTitle));
        OnPropertyChanged(nameof(BatchSelectedBadgeText));
        OnPropertyChanged(nameof(EditHeaderSubtitle));
        OnPropertyChanged(nameof(ConfirmButtonLabel));
    }

    private void BeginEdit()
    {
        if (!CanEdit || IsEditing)
        {
            return;
        }

        Draft = new ImageDataEditDraftViewModel(
            _metadata!,
            _localizationService,
            isBatchMode: false,
            originalSource: _originalMetadata);
        EditMode = ImageDataEditMode.Single;
    }

    private void BeginBatchEdit()
    {
        if (!CanBatchEdit)
        {
            return;
        }

        Draft    = new ImageDataEditDraftViewModel(null, _localizationService, isBatchMode: true);
        EditMode = ImageDataEditMode.Batch;
    }

    private bool CanCompleteEdit() => IsBatchEditing
        ? SelectedPhotoCount >= 1 && Draft is { HasPendingBatchChanges: true } && _applyBatchOverride is not null
        : CanEdit && IsSingleEditing;

    private void CompleteEdit()
    {
        if (!CanCompleteEdit() || Draft is null)
        {
            return;
        }

        if (!Draft.TryCreateOverride(out var patch))
        {
            // 若校验错误位于已折叠的手风琴分组内，自动展开以便用户定位修正
            if (Draft.HasGeneralErrors)
            {
                IsGeneralSectionExpanded = true;
            }

            if (Draft.HasShootingErrors)
            {
                IsShootingSectionExpanded = true;
            }

            return;
        }

        if (IsBatchEditing)
        {
            CancelEdit();
            if (!patch.IsEmpty)
            {
                _applyBatchOverride!(patch);
            }

            return;
        }

        if (!Draft.HasAnyDirty)
        {
            CancelEdit();
            if (HasCurrentOverride && _resetSingleOverride is not null)
            {
                _resetSingleOverride();
            }

            return;
        }

        CancelEdit();
        if (!patch.IsEmpty)
        {
            _metadata = patch.ApplyTo(_metadata!);
            _applyOverride!(patch);
        }
    }

    private void RestoreDraftToOriginal()
    {
        if (!CanRestoreDraftToOriginal || Draft is null)
        {
            return;
        }

        Draft.RestoreToOriginal();
    }

    private void CancelEdit()
    {
        EditMode = ImageDataEditMode.None;
        Draft    = null;
    }

    private void ResetCurrent()
    {
        if (!CanResetCurrent)
        {
            return;
        }

        if (IsSingleEditing)
        {
            CancelEdit();
        }

        _resetSingleOverride!();
    }

    private void ResetBatch()
    {
        if (!CanResetBatch)
        {
            return;
        }

        CancelEdit();
        _resetBatchOverride!();
    }

    private void OnDraftPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ImageDataEditDraftViewModel.PendingBatchChangeCount)
            or nameof(ImageDataEditDraftViewModel.HasPendingBatchChanges))
        {
            OnPropertyChanged(nameof(ConfirmButtonLabel));
            CompleteEditCommand.NotifyCanExecuteChanged();
        }
        else if (e.PropertyName is nameof(ImageDataEditDraftViewModel.HasAnyDirty)
                 or nameof(ImageDataEditDraftViewModel.DirtyFieldCount))
        {
            OnPropertyChanged(nameof(CanRestoreDraftToOriginal));
            RestoreDraftToOriginalCommand.NotifyCanExecuteChanged();
        }
    }

    private void NotifyEditorStateChanged()
    {
        OnPropertyChanged(nameof(IsViewing));
        OnPropertyChanged(nameof(IsPlaceholderVisible));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanBatchEdit));
        OnPropertyChanged(nameof(CanResetCurrent));
        OnPropertyChanged(nameof(CanResetBatch));
        OnPropertyChanged(nameof(CanRestoreDraftToOriginal));
        OnPropertyChanged(nameof(EditHeaderTitle));
        OnPropertyChanged(nameof(BatchSelectedBadgeText));
        OnPropertyChanged(nameof(EditHeaderSubtitle));
        OnPropertyChanged(nameof(ConfirmButtonLabel));
        BeginEditCommand.NotifyCanExecuteChanged();
        BeginBatchEditCommand.NotifyCanExecuteChanged();
        CompleteEditCommand.NotifyCanExecuteChanged();
        CancelEditCommand.NotifyCanExecuteChanged();
        ResetCurrentCommand.NotifyCanExecuteChanged();
        ResetBatchCommand.NotifyCanExecuteChanged();
        RestoreDraftToOriginalCommand.NotifyCanExecuteChanged();
    }

    private void SetState(
        string fileName,
        PlaceholderState placeholderState,
        ImageDataPresentation? presentation)
    {
        if (presentation is null)
        {
            if (IsSingleEditing)
            {
                CancelEdit();
            }

            _metadata         = null;
            _originalMetadata = null;
        }

        Fields.Clear();
        ReadOnlyFields.Clear();
        if (presentation is not null)
        {
            foreach (var field in presentation.Fields)
            {
                Fields.Add(field);
                if (field.IsReadOnly)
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
