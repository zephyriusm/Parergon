using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.WatermarkEditing;

namespace Parergon.App.ViewModels;

public partial class MainViewModel {
    private GalleryWatermarkInstance? _activeGalleryInstance;
    private EffectiveTemplate? _galleryResetBaseline;
    private bool _isGalleryWorkspace;

    public GalleryWatermarkInstance? ActiveWatermarkInstance => _activeGalleryInstance;

    // Legacy standalone sessions remain usable during the model transition.
    // The production Gallery never exposes template-library writes, even with no photos.
    public bool CanManageTemplateLibrary => !_isGalleryWorkspace && Images.Count == 0 && SelectedImage is null;

    internal void UseGalleryWorkspace() {
        if (_isGalleryWorkspace) return;
        _isGalleryWorkspace = true;
        OnPropertyChanged(nameof(CanManageTemplateLibrary));
        TemplateBrowser.RefreshState();
    }

    private void EnsureTemplateLibraryEditing() {
        if (!CanManageTemplateLibrary) {
            throw new InvalidOperationException("Gallery instances cannot be saved to or managed as template-library entries.");
        }
    }

    private bool IsPublishedGalleryEdit(PropertyEditCommand command) {
        return ResolvedCapabilities.Any(capability => capability.Mode == CapabilityMode.Editable
            && capability.Target is not null
            && (command.PropertyKey is ContentDefaultSeparatorKey
                ? capability.PropertyKey is ContentSourceKey
                    && string.Equals(capability.Target.InfoBarId, command.Target?.InfoBarId, StringComparison.Ordinal)
                : capability.PropertyKey == command.PropertyKey
                    && (command.Target is null || WatermarkTargetIdentity.Matches(capability.Target, command.Target))));
    }

    private PropertyEditResult? ApplyGalleryResets(IReadOnlyList<PropertyEditCommand> commands) {
        if (_activeGalleryInstance is null
            || !commands.Any(command => command.Value is SliderDefaultValue or ColorDefaultValue)) {
            return null;
        }

        var candidate = _runtimeTemplateOverrides;
        var effective = _effectiveTemplate!;
        var changed = false;
        var impact = PreviewImpact.None;
        foreach (var command in commands) {
            var result = GalleryOverrideResetService.TryReset(
                _activeGalleryInstance, candidate, command, _effectiveTemplateBuilder, _effectiveTemplateRevision)
                ?? _watermarkPropertyEditService.Apply(_activeTemplate!, candidate, ResolvedCapabilities,
                    _effectiveTemplateRevision, command, _activeEditSession!.DefaultsSnapshot);
            if (result.Status == PropertyEditStatus.ValidationFailed) {
                return result;
            }
            if (result.Status == PropertyEditStatus.Committed) {
                candidate = result.CandidateOverrides!;
                effective = result.CandidateEffectiveTemplate!;
                impact |= result.PreviewImpact;
                changed = true;
            }
        }
        return changed
            ? PropertyEditResult.Committed(commands[0].PropertyKey, candidate, effective,
                checked(_effectiveTemplateRevision + 1), impact)
            : PropertyEditResult.NoChange(commands[0].PropertyKey);
    }

    private void ApplyTemplateToPhoto(
        ImageItemViewModel photo,
        string entryId,
        string presetId,
        string name,
        WatermarkTemplate template,
        ResolvedCapabilitySet capabilities,
        RuntimeTemplateOverrides? savedOverrides,
        BuiltInTemplateDefaults? defaultsSnapshot,
        DateTimeOffset? savedAt) {
        var instance = new GalleryWatermarkInstance(
            photo.PhotoId, entryId, presetId, name, template, capabilities,
            savedOverrides, defaultsSnapshot ?? _effectiveTemplateBuilder.DefaultsSnapshot, savedAt);
        // Build before touching the previous instance, including its input draft.
        var effective = instance.BuildEffectiveTemplate(_effectiveTemplateBuilder);
        StoreActiveTemplateSession();
        photo.WatermarkInstance = instance;
        ActivatePhotoSession(instance, effective);
    }

    partial void OnSelectedImageChanging(ImageItemViewModel? value) {
        if (V8Gallery is not null) return;
        LogoEditor.SizeEditor.CommitNow();
        PhotoCornersEditor.Commit();
        StoreActiveTemplateSession();
    }

    private void RestorePhotoSession(ImageItemViewModel? photo) {
        var instance = photo?.WatermarkInstance;
        ActivatePhotoSession(instance, instance?.BuildEffectiveTemplate(_effectiveTemplateBuilder));
    }

    private void ActivatePhotoSession(GalleryWatermarkInstance? instance, EffectiveTemplate? effective) {
        _activeGalleryInstance = instance;
        _galleryResetBaseline = instance is null ? null : _effectiveTemplateBuilder.Build(
            instance.Snapshot.Definition, instance.Snapshot.SavedOverrides, instance.Snapshot.DefaultsSnapshot);
        _activeEditSession = instance?.EditSession;
        _activeTemplate = _activeEditSession?.BaseTemplate;
        _effectiveTemplate = effective;
        _runtimeTemplateOverrides = _activeEditSession?.WorkingOverrides ?? new RuntimeTemplateOverrides();
        _templateLoadFailed = false;
        ActiveTemplateId = _activeTemplate?.Id;
        SetResolvedCapabilities(_activeEditSession?.Capabilities ?? ResolvedCapabilitySet.Empty);
        _effectiveTemplateRevision = checked(_effectiveTemplateRevision + 1);
        RefreshActiveTemplateName();
        _isRestoringTemplateSession = true;
        try {
            RefreshPositionEditor(forceContent: true, resetContentSelection: true, discardPhotoCornersInput: true);
            if (_activeEditSession is not null) {
                ContentEditor.RestoreSessionState(_activeEditSession.ContentEditorState);
            }
        }
        finally {
            _isRestoringTemplateSession = false;
        }
        OnPropertyChanged(nameof(ActiveWatermarkInstance));
        OnPropertyChanged(nameof(ActiveTemplateEntryId));
        OnPropertyChanged(nameof(ActivePresetId));
        OnPropertyChanged(nameof(CanManageTemplateLibrary));
        RefreshTemplateSessionState();
        if (_loadedImage is not null) {
            RefreshFullCanvasPixelSize();
            QueuePreview(templateChanged: true);
        }
    }
}
