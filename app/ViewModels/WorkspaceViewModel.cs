using System.ComponentModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Studio;

namespace Parergon.App.ViewModels;

public enum ApplicationWorkspace { Gallery, Studio }

/// <summary>Coordinates navigation and exit without sharing editor state between workspaces.</summary>
public sealed class WorkspaceViewModel : ViewModelBase, IDisposable {
    private ApplicationWorkspace _activeWorkspace;
    private bool _isCloseConfirmationOpen;
    private bool _discardStudioConfirmed;
    private bool _disposed;
    private bool _galleryLibraryDirty;
    private readonly CancellationTokenSource _lifetime = new();

    public WorkspaceViewModel(GalleryWorkspaceViewModel gallery, StudioWorkspaceViewModel studio) {
        Gallery = gallery ?? throw new ArgumentNullException(nameof(gallery));
        Studio = studio ?? throw new ArgumentNullException(nameof(studio));
        ShowGalleryCommand = new RelayCommand(() => Activate(ApplicationWorkspace.Gallery), () => CanSwitchWorkspace);
        ShowStudioCommand = new RelayCommand(() => Activate(ApplicationWorkspace.Studio), () => CanSwitchWorkspace);
        OpenSelectedTemplateInStudioCommand = new RelayCommand<StudioLibraryEntryViewModel?>(OpenSelectedTemplateInStudio,
            CanOpenSelectedTemplateInStudio);
        Gallery.LibraryEditInStudioCommand = OpenSelectedTemplateInStudioCommand;
        CancelCloseCommand = new RelayCommand(CancelClose);
        DiscardAndCloseCommand = new RelayCommand(DiscardAndClose);
        ApplyStudioDraftToGalleryCommand = new AsyncRelayCommand(async token => { await ApplyStudioDraftToGalleryAsync(token); },
            () => CanApplyStudioDraftToGallery);
        Studio.ApplyToGalleryCommand = ApplyStudioDraftToGalleryCommand;
        Gallery.Session.TemplateBrowser.PropertyChanged += OnBrowserPropertyChanged;
        Gallery.PropertyChanged += OnGalleryPropertyChanged;
        Gallery.StudioDraftRequested += OnStudioDraftRequested;
        Studio.PropertyChanged += OnStudioPropertyChanged;
        Studio.LibraryEntries.CollectionChanged += OnStudioLibraryChanged;
        Gallery.RefreshLibraryCommand.CanExecuteChanged += OnGalleryRefreshCanExecuteChanged;
    }

    public event Action? CloseRequested;
    public GalleryWorkspaceViewModel Gallery { get; }
    public StudioWorkspaceViewModel Studio { get; }
    public ApplicationWorkspace ActiveWorkspace => _activeWorkspace;
    public bool IsGalleryActive => _activeWorkspace == ApplicationWorkspace.Gallery;
    public bool IsStudioActive => _activeWorkspace == ApplicationWorkspace.Studio;
    public bool IsCloseConfirmationOpen => _isCloseConfirmationOpen;
    public bool CanSwitchWorkspace => !_disposed && !IsCloseConfirmationOpen && !Gallery.Session.TemplateBrowser.IsDialogOpen
        && !Studio.IsModalOpen;
    public RelayCommand ShowGalleryCommand { get; }
    public RelayCommand ShowStudioCommand { get; }
    public RelayCommand<StudioLibraryEntryViewModel?> OpenSelectedTemplateInStudioCommand { get; }
    public RelayCommand CancelCloseCommand { get; }
    public RelayCommand DiscardAndCloseCommand { get; }
    public AsyncRelayCommand ApplyStudioDraftToGalleryCommand { get; }
    public bool CanApplyStudioDraftToGallery => CanSwitchWorkspace && Studio.HasDraft && !Studio.IsBusy
        && !Studio.IsSaving && Gallery.CanApplyDraft;

    public async Task<bool> ApplyStudioDraftToGalleryAsync(CancellationToken cancellationToken = default) {
        if (!CanApplyStudioDraftToGallery || !Studio.TryApplyInputs()) return false;
        var draft = Studio.ActiveDraft!;
        var editRevision = draft.EditRevision;
        var bindingGeneration = draft.BindingGeneration;
        Studio.ReportGalleryApplyFailure("");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var applied = await Gallery.ApplyDraftAsync(draft, cancellation.Token);
        if (_disposed) return applied;
        // Applying a captured draft must not navigate away from a subsequently opened draft.
        if (applied) {
            if (ReferenceEquals(Studio.ActiveDraft, draft) && CanSwitchWorkspace && draft.EditRevision == editRevision
                && draft.BindingGeneration == bindingGeneration && !Studio.HasPendingInputs) SetActiveWorkspace(ApplicationWorkspace.Gallery);
        } else if (Gallery.HasError && ReferenceEquals(Studio.ActiveDraft, draft) && !Studio.HasError) {
            Studio.ReportGalleryApplyFailure(Gallery.Error);
        }
        return applied;
    }

    public bool RequestClose() {
        if (Studio.IsSaving || Studio.IsBusy) {
            Studio.ReportCloseBlocked();
            SetActiveWorkspace(ApplicationWorkspace.Studio);
            return false;
        }
        if (Studio.IsModalOpen) {
            SetActiveWorkspace(ApplicationWorkspace.Studio);
            return false;
        }
        if (!_discardStudioConfirmed && Studio.HasUnsavedChanges) {
            SetCloseConfirmation(true);
            return false;
        }
        return true;
    }

    private void Activate(ApplicationWorkspace workspace) {
        if (!CanSwitchWorkspace) return;
        SetActiveWorkspace(workspace);
    }

    private bool CanOpenSelectedTemplateInStudio(StudioLibraryEntryViewModel? entry) => CanSwitchWorkspace
        && !Studio.IsBusy && !Studio.IsSaving && !Gallery.IsBusy
        && (entry ?? Gallery.SelectedTemplate) is { } selected && Gallery.LibraryEntries.Contains(selected);

    private void OpenSelectedTemplateInStudio(StudioLibraryEntryViewModel? entry) {
        if (!CanOpenSelectedTemplateInStudio(entry)) return;
        var selected = entry ?? Gallery.SelectedTemplate!;
        var draft = StudioDraft.FromLibrary(selected.Document);
        if (Studio.RequestOpenDraft(draft)) SetActiveWorkspace(ApplicationWorkspace.Studio);
    }

    internal void RevealGalleryForClose() => SetActiveWorkspace(ApplicationWorkspace.Gallery);

    private void SetActiveWorkspace(ApplicationWorkspace workspace) {
        if (_activeWorkspace == workspace) return;
        _activeWorkspace = workspace;
        OnPropertyChanged(nameof(ActiveWorkspace));
        OnPropertyChanged(nameof(IsGalleryActive));
        OnPropertyChanged(nameof(IsStudioActive));
        RefreshGalleryLibraryIfNeeded();
    }

    private void CancelClose() {
        _discardStudioConfirmed = false;
        SetCloseConfirmation(false);
    }

    private void DiscardAndClose() {
        if (!IsCloseConfirmationOpen) return;
        _discardStudioConfirmed = true;
        SetCloseConfirmation(false);
        CloseRequested?.Invoke();
        // An unrelated window guard can still reject the close attempt.
        _discardStudioConfirmed = false;
    }

    private void SetCloseConfirmation(bool value) {
        SetProperty(ref _isCloseConfirmationOpen, value, nameof(IsCloseConfirmationOpen));
        RefreshNavigation();
    }

    private void OnBrowserPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(TemplateBrowserViewModel.IsDialogOpen)) RefreshNavigation();
    }

    private void OnStudioPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(StudioWorkspaceViewModel.IsModalOpen)) RefreshNavigation();
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.HasDraft) or nameof(StudioWorkspaceViewModel.IsBusy)
            or nameof(StudioWorkspaceViewModel.IsSaving) or nameof(StudioWorkspaceViewModel.HasPendingInputs)) RefreshApplyDraft();
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.IsBusy) or nameof(StudioWorkspaceViewModel.IsSaving)) RefreshGalleryLibraryIfNeeded();
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.IsBusy) or nameof(StudioWorkspaceViewModel.IsSaving))
            OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
    }

    private void OnGalleryPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.CanApplyDraft)) RefreshApplyDraft();
        if (e.PropertyName == nameof(GalleryWorkspaceViewModel.IsBusy)) RefreshGalleryLibraryIfNeeded();
        if (e.PropertyName is nameof(GalleryWorkspaceViewModel.SelectedTemplate) or nameof(GalleryWorkspaceViewModel.IsBusy))
            OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
    }

    private void OnStudioLibraryChanged(object? sender, NotifyCollectionChangedEventArgs e) {
        _galleryLibraryDirty = true;
        RefreshGalleryLibraryIfNeeded();
    }

    private void OnGalleryRefreshCanExecuteChanged(object? sender, EventArgs e) => RefreshGalleryLibraryIfNeeded();

    private void RefreshGalleryLibraryIfNeeded() {
        if (!_galleryLibraryDirty || _disposed || !IsGalleryActive || Studio.IsBusy || Studio.IsSaving
            || Gallery.IsBusy || !Gallery.RefreshLibraryCommand.CanExecute(null)) return;
        _galleryLibraryDirty = false;
        Gallery.RefreshLibraryCommand.Execute(null);
    }

    private void RefreshApplyDraft() {
        OnPropertyChanged(nameof(CanApplyStudioDraftToGallery));
        ApplyStudioDraftToGalleryCommand.NotifyCanExecuteChanged();
    }

    private void OnStudioDraftRequested(StudioDraft draft, string? samplePath, ImageMetadataOverride? metadataOverride, double? outputPpi) {
        SetActiveWorkspace(ApplicationWorkspace.Studio);
        if (IsCloseConfirmationOpen) {
            draft.Close();
            return;
        }
        Studio.RequestOpenDraft(draft, samplePath, metadataOverride, outputPpi);
    }

    private void RefreshNavigation() {
        OnPropertyChanged(nameof(CanSwitchWorkspace));
        ShowGalleryCommand.NotifyCanExecuteChanged();
        ShowStudioCommand.NotifyCanExecuteChanged();
        OpenSelectedTemplateInStudioCommand.NotifyCanExecuteChanged();
        RefreshApplyDraft();
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(Gallery.LibraryEditInStudioCommand, OpenSelectedTemplateInStudioCommand)) Gallery.LibraryEditInStudioCommand = null;
        Gallery.Session.TemplateBrowser.PropertyChanged -= OnBrowserPropertyChanged;
        Gallery.StudioDraftRequested -= OnStudioDraftRequested;
        Gallery.PropertyChanged -= OnGalleryPropertyChanged;
        Studio.PropertyChanged -= OnStudioPropertyChanged;
        Studio.LibraryEntries.CollectionChanged -= OnStudioLibraryChanged;
        Gallery.RefreshLibraryCommand.CanExecuteChanged -= OnGalleryRefreshCanExecuteChanged;
        if (ReferenceEquals(Studio.ApplyToGalleryCommand, ApplyStudioDraftToGalleryCommand)) Studio.ApplyToGalleryCommand = null;
        _lifetime.Cancel();
        _lifetime.Dispose();
        RefreshNavigation();
    }
}
