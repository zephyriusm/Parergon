using System.ComponentModel;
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

    public WorkspaceViewModel(GalleryWorkspaceViewModel gallery, StudioWorkspaceViewModel studio) {
        Gallery = gallery ?? throw new ArgumentNullException(nameof(gallery));
        Studio = studio ?? throw new ArgumentNullException(nameof(studio));
        ShowGalleryCommand = new RelayCommand(() => Activate(ApplicationWorkspace.Gallery), () => CanSwitchWorkspace);
        ShowStudioCommand = new RelayCommand(() => Activate(ApplicationWorkspace.Studio), () => CanSwitchWorkspace);
        CancelCloseCommand = new RelayCommand(CancelClose);
        DiscardAndCloseCommand = new RelayCommand(DiscardAndClose);
        Gallery.Session.TemplateBrowser.PropertyChanged += OnBrowserPropertyChanged;
        Gallery.StudioDraftRequested += OnStudioDraftRequested;
        Studio.PropertyChanged += OnStudioPropertyChanged;
    }

    public event Action? CloseRequested;
    public GalleryWorkspaceViewModel Gallery { get; }
    public StudioWorkspaceViewModel Studio { get; }
    public ApplicationWorkspace ActiveWorkspace => _activeWorkspace;
    public bool IsGalleryActive => _activeWorkspace == ApplicationWorkspace.Gallery;
    public bool IsStudioActive => _activeWorkspace == ApplicationWorkspace.Studio;
    public bool IsCloseConfirmationOpen => _isCloseConfirmationOpen;
    public bool CanSwitchWorkspace => !IsCloseConfirmationOpen && !Gallery.Session.TemplateBrowser.IsDialogOpen
        && !Studio.IsModalOpen;
    public RelayCommand ShowGalleryCommand { get; }
    public RelayCommand ShowStudioCommand { get; }
    public RelayCommand CancelCloseCommand { get; }
    public RelayCommand DiscardAndCloseCommand { get; }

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

    internal void RevealGalleryForClose() => SetActiveWorkspace(ApplicationWorkspace.Gallery);

    private void SetActiveWorkspace(ApplicationWorkspace workspace) {
        if (_activeWorkspace == workspace) return;
        _activeWorkspace = workspace;
        OnPropertyChanged(nameof(ActiveWorkspace));
        OnPropertyChanged(nameof(IsGalleryActive));
        OnPropertyChanged(nameof(IsStudioActive));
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
    }

    public void Dispose() {
        Gallery.Session.TemplateBrowser.PropertyChanged -= OnBrowserPropertyChanged;
        Gallery.StudioDraftRequested -= OnStudioDraftRequested;
        Studio.PropertyChanged -= OnStudioPropertyChanged;
    }
}
