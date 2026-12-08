using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// The preview's “Picture / Gallery view” switch. The Gallery view shows the template's Gallery cards beside the
/// preview; trying values there changes only the preview.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private readonly Services.Templates.Gallery.GalleryInstanceService? _galleryInstances;
    private readonly Services.Logos.LogoRegistry?                       _logos;
    private readonly Services.Fonts.IFontFallbackHintService?           _fontHints;
    private          bool                                               _isGalleryView;
    private          int                                                _selectedInspectorTabIndex;
    private          StudioGalleryTrialViewModel?                       _galleryTrial;
    private          TemplateDefinition?                                _trialDefinition;
    private          RelayCommand?                                      _resetGalleryTrialCommand;

    public bool CanShowGalleryView => _galleryInstances is not null;

    public bool IsGalleryView
    {
        get => _isGalleryView;
        set
        {
            var effective = value && CanShowGalleryView;
            if (SetProperty(ref _isGalleryView, effective))
            {
                OnPropertyChanged(nameof(ShowsGalleryPanel));
                RefreshGalleryTrial(force: true);
            }

            if (effective && _selectedInspectorTabIndex != 1)
            {
                _selectedInspectorTabIndex = 1;
                OnPropertyChanged(nameof(SelectedInspectorTabIndex));
            }
            else if (!effective && _selectedInspectorTabIndex == 1)
            {
                _selectedInspectorTabIndex = 0;
                OnPropertyChanged(nameof(SelectedInspectorTabIndex));
            }
        }
    }

    /// <summary>右侧检查器页签索引：0 = 属性，1 = Gallery 预览，2 = 照片信息。</summary>
    public int SelectedInspectorTabIndex
    {
        get => _selectedInspectorTabIndex;
        set
        {
            var clamped = Math.Clamp(value, 0, 2);
            if (_selectedInspectorTabIndex == clamped)
            {
                return;
            }

            _selectedInspectorTabIndex = clamped;
            OnPropertyChanged();
            IsGalleryView = clamped == 1;
        }
    }

    public StudioGalleryTrialViewModel? GalleryTrial => _galleryTrial;

    public RelayCommand ResetGalleryTrialCommand =>
        _resetGalleryTrialCommand ??= new RelayCommand(() => _galleryTrial?.ResetAll());

    /// <summary>Starts the trial over whenever the template changes (or the view opens); closes it when the view does.</summary>
    private void RefreshGalleryTrial(bool force = false)
    {
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        if (!force && ReferenceEquals(definition, _trialDefinition) && (_galleryTrial is not null || !_isGalleryView))
        {
            return;
        }

        var hadTrial = _galleryTrial?.HasTrialEdits == true;
        _galleryTrial?.Dispose();
        _galleryTrial    = null;
        _trialDefinition = definition;
        if (_isGalleryView && HasDraft && _galleryInstances is not null && !HasPendingInputs)
        {
            try
            {
                var metadata = _previewSource?.Metadata ?? _previewMetadataOverride?.ApplyTo(new ImageMetadata());
                _galleryTrial = new StudioGalleryTrialViewModel(_galleryInstances, _activeDraft!, _localization, _logos,
                    _fonts, _fontHints,
                    metadata, () => QueuePreview());
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                  or System.Text.Json.JsonException)
            {
                // An incomplete design has no Gallery view yet; the picture still shows the error.
                _trialDefinition = null;
            }
        }

        OnPropertyChanged(nameof(GalleryTrial));
        if (hadTrial)
        {
            QueuePreview();
        }
    }

    /// <summary>The design the preview draws: the trial in the Gallery view, otherwise the draft.</summary>
    private TemplateDefinition PreviewDesign(Models.Templates.Studio.StudioDraft draft) =>
        _isGalleryView && _galleryTrial?.TrialSnapshot is { } trial
            ? trial.Definition
            : draft.WorkingDefinition;
}
