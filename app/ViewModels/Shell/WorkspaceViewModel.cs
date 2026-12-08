using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Shell;

public enum ApplicationWorkspace
{
    Gallery,
    Studio
}

/// <summary>Coordinates navigation and exit without sharing editor state between workspaces.</summary>
public sealed class WorkspaceViewModel : ViewModelBase, IDisposable
{
    private          ApplicationWorkspace    _activeWorkspace;
    private          bool                    _isCloseConfirmationOpen;
    private          bool                    _discardChangesConfirmed;
    private          bool                    _disposed;
    private          bool                    _galleryLibraryDirty;
    private readonly CancellationTokenSource          _lifetime = new();
    private readonly ILocalizationService             _localization;
    private readonly IThemeService?                   _theme;
    private readonly ApplicationConfigurationService? _configuration;
    private readonly IDiagnosticReporter              _diagnostics;
    private readonly ApplicationLogService?           _logService;

    public WorkspaceViewModel(GalleryWorkspaceViewModel gallery, StudioWorkspaceViewModel studio,
        ILocalizationService? localization = null, IThemeService? theme = null,
        ApplicationConfigurationService? configuration = null,
        IDiagnosticReporter? diagnostics = null,
        ApplicationLogService? logService = null)
    {
        Gallery            = gallery ?? throw new ArgumentNullException(nameof(gallery));
        Studio             = studio ?? throw new ArgumentNullException(nameof(studio));
        _localization      = localization ?? LocalizationService.English;
        _configuration     = configuration;
        _diagnostics       = diagnostics ?? AppDiagnosticReporter.Shared;
        _logService        = logService;
        ShowGalleryCommand = new RelayCommand(() => Activate(ApplicationWorkspace.Gallery), () => CanSwitchWorkspace);
        ShowStudioCommand  = new RelayCommand(() => Activate(ApplicationWorkspace.Studio), () => CanSwitchWorkspace);
        OpenSelectedTemplateInStudioCommand = new RelayCommand<StudioLibraryEntryViewModel?>(
            OpenSelectedTemplateInStudio,
            CanOpenSelectedTemplateInStudio);
        Gallery.LibraryEditInStudioCommand = OpenSelectedTemplateInStudioCommand;
        CancelCloseCommand                 = new RelayCommand(CancelClose);
        DiscardAndCloseCommand             = new RelayCommand(DiscardAndClose);
        ApplyStudioDraftToGalleryCommand = new AsyncRelayCommand(async token =>
            {
                await ApplyStudioDraftToGalleryAsync(token);
            },
            () => CanApplyStudioDraftToGallery);
        Studio.ApplyToGalleryCommand = ApplyStudioDraftToGalleryCommand;
        SaveAndApplyStudioToGalleryCommand = new AsyncRelayCommand(async token =>
            {
                await SaveAndApplyStudioToGalleryAsync(token);
            },
            () => CanSaveAndApplyStudioToGallery);
        Studio.SaveAndApplyToGalleryCommand = SaveAndApplyStudioToGalleryCommand;
        Gallery.PropertyChanged += OnGalleryPropertyChanged;
        Gallery.Session.PropertyChanged += OnGallerySessionPropertyChanged;
        Gallery.StudioDraftRequested += OnStudioDraftRequested;
        Studio.PropertyChanged += OnStudioPropertyChanged;
        Studio.LibraryEntries.CollectionChanged += OnStudioLibraryChanged;
        Gallery.RefreshLibraryCommand.CanExecuteChanged += OnGalleryRefreshCanExecuteChanged;
        _localization.CultureChanged += OnCultureChanged;
        _theme = theme;
        ChangeThemeCommand = new RelayCommand<ApplicationTheme>(value => _theme?.SetTheme(value));
        if (_theme is not null)
        {
            _theme.ThemeChanged += OnThemeChanged;
        }

        if (_configuration is not null)
        {
            _configuration.Changed += OnConfigurationChanged;
        }
    }

    public event Action? CloseRequested;

    public GalleryWorkspaceViewModel Gallery
    {
        get;
    }

    public StudioWorkspaceViewModel Studio
    {
        get;
    }

    public ApplicationWorkspace ActiveWorkspace => _activeWorkspace;
    public bool                 IsGalleryActive => _activeWorkspace == ApplicationWorkspace.Gallery;
    public bool                 IsStudioActive  => _activeWorkspace == ApplicationWorkspace.Studio;
    public bool                 IsDeveloperMode => _configuration?.Configuration.Global.DeveloperMode == true;

    internal ApplicationConfigurationService? ConfigurationService => _configuration;
    internal IDiagnosticReporter              Diagnostics          => _diagnostics;
    internal ApplicationLogService?           LogService           => _logService;

    public string CurrentDocumentTitle => IsGalleryActive
        ? Gallery.Session.SelectedImage?.DisplayName ?? ""
        : Studio.HasDraft
            ? (Studio.HasUnsavedChanges ? $"● {Studio.DraftDisplayName}" : Studio.DraftDisplayName)
            : "";

    public string HeaderTitle
    {
        get
        {
            var appTitle = Gallery.Session.ApplicationTitle;
            var docTitle = CurrentDocumentTitle;
            return string.IsNullOrEmpty(docTitle) ? appTitle : $"{docTitle} — {appTitle}";
        }
    }

    public bool IsCloseConfirmationOpen => _isCloseConfirmationOpen;
    public bool IsModalOverlayOpen      => IsCloseConfirmationOpen || Gallery.IsExportDialogOpen || Gallery.IsImportErrorDialogOpen;

    public bool CanSwitchWorkspace =>
        !_disposed && !IsCloseConfirmationOpen && !Studio.IsModalOpen && !Gallery.IsExportDialogOpen
        && !Gallery.IsImportErrorDialogOpen;

    public string CloseConfirmationMessage => Gallery.HasClosePendingInputs
        ? Studio.HasUnsavedChanges
            ? _localization.Get("Workspace_ExitBothMessage",
                "Gallery has unapplied input and the Studio draft has unsaved changes. Discard them and close Parergon?")
            : _localization.Get("Workspace_ExitGalleryMessage",
                "Gallery has unapplied input. Discard it and close Parergon?")
        : _localization.Get("Workspace_ExitMessage",
            "The Studio draft has unsaved changes. Discard them and close Parergon?");

    public bool IsDarkTheme  => (_theme?.Theme ?? Services.Appearance.ThemeService.DefaultTheme) == ApplicationTheme.Dark;
    public bool IsLightTheme => !IsDarkTheme;
    public IThemeService? ThemeService => _theme;

    public RelayCommand<ApplicationTheme> ChangeThemeCommand
    {
        get;
    }

    public RelayCommand ShowGalleryCommand
    {
        get;
    }

    public RelayCommand ShowStudioCommand
    {
        get;
    }

    public RelayCommand<StudioLibraryEntryViewModel?> OpenSelectedTemplateInStudioCommand
    {
        get;
    }

    public RelayCommand CancelCloseCommand
    {
        get;
    }

    public RelayCommand DiscardAndCloseCommand
    {
        get;
    }

    public AsyncRelayCommand ApplyStudioDraftToGalleryCommand
    {
        get;
    }

    public AsyncRelayCommand SaveAndApplyStudioToGalleryCommand
    {
        get;
    }

    public bool CanApplyStudioDraftToGallery => CanSwitchWorkspace && Studio.HasDraft && !Studio.IsBusy
                                                && !Studio.IsSaving && Gallery.CanApplyDraft;

    public bool CanSaveAndApplyStudioToGallery => CanApplyStudioDraftToGallery;

    public async Task<bool> SaveAndApplyStudioToGalleryAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSaveAndApplyStudioToGallery)
        {
            return false;
        }

        var draft             = Studio.ActiveDraft!;
        var appliedToGallery  = false;
        Studio.ReportGalleryApplyFailure("");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var initiated = await Studio.SaveBeforeApplyAsync(async (document, token) =>
        {
            appliedToGallery = await Gallery.ApplyPublishedTemplateAsync(document, token);
            if (_disposed)
            {
                return;
            }

            if (appliedToGallery)
            {
                if (ReferenceEquals(Studio.ActiveDraft, draft) && CanSwitchWorkspace && !Studio.HasPendingInputs)
                {
                    SetActiveWorkspace(ApplicationWorkspace.Gallery);
                }
            }
            else if (Gallery.HasError && ReferenceEquals(Studio.ActiveDraft, draft) && !Studio.HasError)
            {
                Studio.ReportGalleryApplyFailure(Gallery.Error, Gallery.WorkspaceDiagnostic?.Exception);
            }
        }, cancellation.Token);
        return initiated && appliedToGallery;
    }

    public async Task<bool> ApplyStudioDraftToGalleryAsync(CancellationToken cancellationToken = default)
    {
        if (!CanApplyStudioDraftToGallery || !Studio.TryApplyInputs())
        {
            return false;
        }

        var draft             = Studio.ActiveDraft!;
        var editRevision      = draft.EditRevision;
        var bindingGeneration = draft.BindingGeneration;
        Studio.ReportGalleryApplyFailure("");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var       applied      = await Gallery.ApplyDraftAsync(draft, cancellation.Token);
        if (_disposed)
        {
            return applied;
        }

        // Applying a captured draft must not navigate away from a subsequently opened draft.
        if (applied)
        {
            if (ReferenceEquals(Studio.ActiveDraft, draft) && CanSwitchWorkspace && draft.EditRevision == editRevision
                && draft.BindingGeneration == bindingGeneration && !Studio.HasPendingInputs)
            {
                SetActiveWorkspace(ApplicationWorkspace.Gallery);
            }
        }
        else if (Gallery.HasError && ReferenceEquals(Studio.ActiveDraft, draft) && !Studio.HasError)
        {
            Studio.ReportGalleryApplyFailure(Gallery.Error, Gallery.WorkspaceDiagnostic?.Exception);
        }

        return applied;
    }

    public bool RequestClose()
    {
        if (Studio.IsSaving || Studio.IsBusy)
        {
            Studio.ReportCloseBlocked();
            SetActiveWorkspace(ApplicationWorkspace.Studio);
            return false;
        }

        if (Studio.IsModalOpen)
        {
            SetActiveWorkspace(ApplicationWorkspace.Studio);
            return false;
        }

        if (Gallery.IsExportDialogOpen)
        {
            SetActiveWorkspace(ApplicationWorkspace.Gallery);
            return false;
        }

        if (Gallery.IsImportErrorDialogOpen)
        {
            Gallery.Session.DismissImportErrorDialog();
        }

        if (Gallery.IsBusy || Gallery.IsFlushingEdits || Gallery.Session.IsExporting)
        {
            Gallery.ReportCloseBlocked();
            SetActiveWorkspace(ApplicationWorkspace.Gallery);
            return false;
        }

        if (!_discardChangesConfirmed && (Studio.HasUnsavedChanges || Gallery.HasClosePendingInputs))
        {
            SetCloseConfirmation(true);
            return false;
        }

        return true;
    }

    private void Activate(ApplicationWorkspace workspace)
    {
        if (!CanSwitchWorkspace)
        {
            return;
        }

        SetActiveWorkspace(workspace);
    }

    private bool CanOpenSelectedTemplateInStudio(StudioLibraryEntryViewModel? entry) => CanSwitchWorkspace
        && !Studio.IsBusy && !Studio.IsSaving && !Gallery.IsBusy
        && (entry ?? Gallery.SelectedTemplate) is { } selected && Gallery.LibraryEntries.Contains(selected);

    private void OpenSelectedTemplateInStudio(StudioLibraryEntryViewModel? entry)
    {
        if (!CanOpenSelectedTemplateInStudio(entry))
        {
            return;
        }

        var selected = entry ?? Gallery.SelectedTemplate!;
        // Built-in templates open as the user's own copy; the Gallery photo becomes the Studio sample.
        var draft    = Studio.CreateLibraryDraft(selected.Document);
        var photo    = Gallery.CurrentPhotoContext();
        if (Studio.RequestOpenDraft(draft, photo?.Path, photo?.Metadata, photo?.Ppi))
        {
            SetActiveWorkspace(ApplicationWorkspace.Studio);
        }
    }

    internal void CompleteClose()
    {
        Gallery.CompleteClose();
        Studio.ActiveDraft?.Close();
    }

    private void SetActiveWorkspace(ApplicationWorkspace workspace)
    {
        if (_activeWorkspace == workspace)
        {
            return;
        }

        _activeWorkspace = workspace;
        OnPropertyChanged(nameof(ActiveWorkspace));
        OnPropertyChanged(nameof(IsGalleryActive));
        OnPropertyChanged(nameof(IsStudioActive));
        RefreshHeaderTitle();
        RefreshGalleryLibraryIfNeeded();
    }

    private void CancelClose()
    {
        _discardChangesConfirmed = false;
        SetCloseConfirmation(false);
    }

    private void DiscardAndClose()
    {
        if (!IsCloseConfirmationOpen)
        {
            return;
        }

        _discardChangesConfirmed = true;
        SetCloseConfirmation(false);
        try
        {
            CloseRequested?.Invoke();
        }
        finally
        {
            // Another window guard can reject the attempt. Inputs remain until Closed.
            _discardChangesConfirmed = false;
        }
    }

    private void SetCloseConfirmation(bool value)
    {
        OnPropertyChanged(nameof(CloseConfirmationMessage));
        SetProperty(ref _isCloseConfirmationOpen, value, nameof(IsCloseConfirmationOpen));
        OnPropertyChanged(nameof(IsModalOverlayOpen));
        RefreshNavigation();
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CloseConfirmationMessage));
        RefreshHeaderTitle();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
    }

    private void OnConfigurationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsDeveloperMode));
    }

    private void OnStudioPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StudioWorkspaceViewModel.HasUnsavedChanges))
        {
            OnPropertyChanged(nameof(CloseConfirmationMessage));
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.HasDraft)
            or nameof(StudioWorkspaceViewModel.DraftDisplayName)
            or nameof(StudioWorkspaceViewModel.HasUnsavedChanges))
        {
            RefreshHeaderTitle();
        }

        if (e.PropertyName == nameof(StudioWorkspaceViewModel.IsModalOpen))
        {
            RefreshNavigation();
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.HasDraft) or nameof(StudioWorkspaceViewModel.IsBusy)
            or nameof(StudioWorkspaceViewModel.IsSaving) or nameof(StudioWorkspaceViewModel.HasPendingInputs))
        {
            RefreshApplyDraft();
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.IsBusy) or nameof(StudioWorkspaceViewModel.IsSaving))
        {
            RefreshGalleryLibraryIfNeeded();
        }

        if (e.PropertyName is nameof(StudioWorkspaceViewModel.IsBusy) or nameof(StudioWorkspaceViewModel.IsSaving))
        {
            OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnGalleryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GalleryWorkspaceViewModel.IsExportDialogOpen)
            or nameof(GalleryWorkspaceViewModel.IsImportErrorDialogOpen))
        {
            OnPropertyChanged(nameof(IsModalOverlayOpen));
            RefreshNavigation();
        }

        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.HasClosePendingInputs))
        {
            OnPropertyChanged(nameof(CloseConfirmationMessage));
        }

        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.CanApplyDraft))
        {
            RefreshApplyDraft();
        }

        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.IsBusy))
        {
            RefreshGalleryLibraryIfNeeded();
        }

        if (e.PropertyName is nameof(GalleryWorkspaceViewModel.SelectedTemplate)
            or nameof(GalleryWorkspaceViewModel.IsBusy))
        {
            OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnGallerySessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GalleryPhotoSessionViewModel.SelectedImage)
            or nameof(GalleryPhotoSessionViewModel.ApplicationTitle))
        {
            RefreshHeaderTitle();
        }
    }

    private void RefreshHeaderTitle()
    {
        OnPropertyChanged(nameof(CurrentDocumentTitle));
        OnPropertyChanged(nameof(HeaderTitle));
    }

    private void OnStudioLibraryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        _galleryLibraryDirty = true;
        RefreshGalleryLibraryIfNeeded();
    }

    private void OnGalleryRefreshCanExecuteChanged(object? sender, EventArgs e) => RefreshGalleryLibraryIfNeeded();

    private void RefreshGalleryLibraryIfNeeded()
    {
        if (!_galleryLibraryDirty || _disposed || !IsGalleryActive || Studio.IsBusy || Studio.IsSaving
            || Gallery.IsBusy || !Gallery.RefreshLibraryCommand.CanExecute(null))
        {
            return;
        }

        _galleryLibraryDirty = false;
        Gallery.RefreshLibraryCommand.Execute(null);
    }

    private void RefreshApplyDraft()
    {
        OnPropertyChanged(nameof(CanApplyStudioDraftToGallery));
        OnPropertyChanged(nameof(CanSaveAndApplyStudioToGallery));
        ApplyStudioDraftToGalleryCommand.NotifyCanExecuteChanged();
        SaveAndApplyStudioToGalleryCommand.NotifyCanExecuteChanged();
    }

    private void OnStudioDraftRequested(StudioDraft draft, string? samplePath, ImageMetadataOverride? metadataOverride,
        double? outputPpi)
    {
        SetActiveWorkspace(ApplicationWorkspace.Studio);
        if (IsCloseConfirmationOpen)
        {
            draft.Close();
            return;
        }

        Studio.RequestOpenDraft(draft, samplePath, metadataOverride, outputPpi);
    }

    private void RefreshNavigation()
    {
        OnPropertyChanged(nameof(CanSwitchWorkspace));
        ShowGalleryCommand.NotifyCanExecuteChanged();
        ShowStudioCommand.NotifyCanExecuteChanged();
        OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
        RefreshApplyDraft();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (ReferenceEquals(Gallery.LibraryEditInStudioCommand, OpenSelectedTemplateInStudioCommand))
        {
            Gallery.LibraryEditInStudioCommand = null;
        }

        Gallery.StudioDraftRequested                    -= OnStudioDraftRequested;
        Gallery.Session.PropertyChanged                 -= OnGallerySessionPropertyChanged;
        Gallery.PropertyChanged                         -= OnGalleryPropertyChanged;
        Studio.PropertyChanged                          -= OnStudioPropertyChanged;
        Studio.LibraryEntries.CollectionChanged         -= OnStudioLibraryChanged;
        Gallery.RefreshLibraryCommand.CanExecuteChanged -= OnGalleryRefreshCanExecuteChanged;
        _localization.CultureChanged                    -= OnCultureChanged;
        if (_theme is not null)
        {
            _theme.ThemeChanged -= OnThemeChanged;
        }

        if (_configuration is not null)
        {
            _configuration.Changed -= OnConfigurationChanged;
        }

        if (ReferenceEquals(Studio.ApplyToGalleryCommand, ApplyStudioDraftToGalleryCommand))
        {
            Studio.ApplyToGalleryCommand = null;
        }

        if (ReferenceEquals(Studio.SaveAndApplyToGalleryCommand, SaveAndApplyStudioToGalleryCommand))
        {
            Studio.SaveAndApplyToGalleryCommand = null;
        }

        _lifetime.Cancel();
        _lifetime.Dispose();
        RefreshNavigation();
    }
}
