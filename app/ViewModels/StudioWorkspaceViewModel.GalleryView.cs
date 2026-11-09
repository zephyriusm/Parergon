using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// The preview's “Picture / Gallery view” switch. The Gallery view shows the template's Gallery cards beside the
/// preview; trying values there changes only the preview.
/// </summary>
public sealed partial class StudioWorkspaceViewModel {
    private readonly Services.Templates.Gallery.GalleryInstanceService? _galleryInstances;
    private readonly Services.Logos.LogoRegistry? _logos;
    private readonly Services.Fonts.IFontFallbackHintService? _fontHints;
    private bool _isGalleryView;
    private StudioGalleryTrialViewModel? _galleryTrial;
    private TemplateDefinition? _trialDefinition;
    private RelayCommand? _showPictureCommand;
    private RelayCommand? _showGalleryViewCommand;
    private RelayCommand? _resetGalleryTrialCommand;

    public bool CanShowGalleryView => _galleryInstances is not null;
    public bool IsGalleryView {
        get => _isGalleryView;
        set {
            if (!SetProperty(ref _isGalleryView, value && CanShowGalleryView)) return;
            OnPropertyChanged(nameof(IsPictureView));
            RefreshGalleryTrial(force: true);
        }
    }
    public bool IsPictureView => !_isGalleryView;
    public StudioGalleryTrialViewModel? GalleryTrial => _galleryTrial;
    public RelayCommand ShowPictureCommand => _showPictureCommand ??= new RelayCommand(() => IsGalleryView = false);
    public RelayCommand ShowGalleryViewCommand => _showGalleryViewCommand ??= new RelayCommand(() => IsGalleryView = true, () => CanShowGalleryView && HasDraft);
    public RelayCommand ResetGalleryTrialCommand => _resetGalleryTrialCommand ??= new RelayCommand(() => _galleryTrial?.ResetAll());

    /// <summary>Starts the trial over whenever the template changes (or the view opens); closes it when the view does.</summary>
    private void RefreshGalleryTrial(bool force = false) {
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        if (!force && ReferenceEquals(definition, _trialDefinition) && (_galleryTrial is not null || !_isGalleryView)) return;
        var hadTrial = _galleryTrial?.HasTrialEdits == true;
        _galleryTrial?.Dispose();
        _galleryTrial = null;
        _trialDefinition = definition;
        if (_isGalleryView && HasDraft && _galleryInstances is not null && !HasPendingInputs) {
            try {
                var metadata = _previewMetadataOverride?.ApplyTo(new ImageMetadata());
                _galleryTrial = new StudioGalleryTrialViewModel(_galleryInstances, _activeDraft!, _localization, _logos, _fonts, _fontHints,
                    metadata, () => QueuePreview());
            } catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Text.Json.JsonException) {
                // An incomplete design has no Gallery view yet; the picture still shows the error.
                _trialDefinition = null;
            }
        }
        OnPropertyChanged(nameof(GalleryTrial));
        _showGalleryViewCommand?.NotifyCanExecuteChanged();
        if (hadTrial) QueuePreview();
    }

    /// <summary>The design the preview draws: the trial in the Gallery view, otherwise the draft.</summary>
    private (TemplateDefinition Definition, TemplateCapabilities Capabilities) PreviewDesign(Models.Templates.Studio.StudioDraft draft) =>
        _isGalleryView && _galleryTrial?.TrialSnapshot is { } trial ? (trial.Definition, trial.Capabilities)
            : (draft.WorkingDefinition, draft.WorkingCapabilities);
}
