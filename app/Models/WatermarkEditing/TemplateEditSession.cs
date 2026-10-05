using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Services.WatermarkEditing;

namespace Watermark.App.Models.WatermarkEditing;

/// <summary>
/// In-memory editing state for one catalog entry. Multiple entries may share
/// a preset definition without sharing their saved or working configuration.
/// </summary>
public sealed class TemplateEditSession {
    private readonly ResolvedCapabilitySet _capabilities;
    private readonly BuiltInTemplateDefaults _defaultsSnapshot;
    private RuntimeTemplateOverrides _savedOverrides;
    private RuntimeTemplateOverrides _workingOverrides;
    private ContentEditorSessionState _contentEditorState = new();

    public TemplateEditSession(
        string entryId,
        string presetId,
        string name,
        WatermarkTemplate baseTemplate,
        ResolvedCapabilitySet capabilities,
        RuntimeTemplateOverrides? savedOverrides = null,
        BuiltInTemplateDefaults? defaultsSnapshot = null,
        DateTimeOffset? savedAt = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(presetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(baseTemplate);
        ArgumentNullException.ThrowIfNull(capabilities);

        EntryId = entryId;
        PresetId = presetId;
        Name = name;
        BaseTemplate = baseTemplate;
        _capabilities = CloneCapabilities(capabilities);
        _defaultsSnapshot = CloneDefaults(defaultsSnapshot ?? BuiltInTemplateDefaults.Standard);
        _savedOverrides = RuntimeTemplateOverridesCloner.Clone(savedOverrides);
        _workingOverrides = RuntimeTemplateOverridesCloner.Clone(_savedOverrides);
        SavedAt = savedAt;
    }

    public string EntryId { get; }

    public string PresetId { get; }

    public string Name { get; private set; }

    public DateTimeOffset? SavedAt { get; private set; }

    public bool IsUserTemplate => SavedAt is not null;

    public BuiltInTemplateDefaults DefaultsSnapshot => CloneDefaults(_defaultsSnapshot);

    /// <summary>
    /// Follows the existing loaded-template read-only contract: callers must
    /// not mutate this definition or its collections. All edits belong in
    /// WorkingOverrides. Persistent definition snapshots are a storage concern.
    /// </summary>
    public WatermarkTemplate BaseTemplate { get; }

    public ResolvedCapabilitySet Capabilities => CloneCapabilities(_capabilities);

    public RuntimeTemplateOverrides SavedOverrides =>
        RuntimeTemplateOverridesCloner.Clone(_savedOverrides);

    public RuntimeTemplateOverrides WorkingOverrides =>
        RuntimeTemplateOverridesCloner.Clone(_workingOverrides);

    public ContentEditorSessionState ContentEditorState => _contentEditorState.Clone();

    public ContentSectionDraft? ContentDraft => _contentEditorState.Draft?.Clone();

    public bool HasUnsavedChanges => _contentEditorState.Draft is not null
        || !RuntimeTemplateOverridesComparer.AreEqual(_savedOverrides, _workingOverrides);

    public void UpdateWorkingOverrides(RuntimeTemplateOverrides overrides) {
        ArgumentNullException.ThrowIfNull(overrides);
        _workingOverrides = RuntimeTemplateOverridesCloner.Clone(overrides);
    }

    public void StoreContentEditorState(ContentEditorSessionState state) {
        ArgumentNullException.ThrowIfNull(state);
        _contentEditorState = state.Clone();
    }

    public void RestoreSavedOverrides() {
        _workingOverrides = RuntimeTemplateOverridesCloner.Clone(_savedOverrides);
        _contentEditorState = _contentEditorState.WithoutDraft();
    }

    /// <summary>
    /// Advances only the in-memory baseline. A future save workflow must first
    /// validate/apply the content draft and successfully persist its candidate.
    /// </summary>
    public void AcceptSavedOverrides() {
        if (_contentEditorState.Draft is not null) {
            throw new InvalidOperationException(
                "Apply or discard the content draft before accepting the saved configuration.");
        }

        _savedOverrides = RuntimeTemplateOverridesCloner.Clone(_workingOverrides);
    }

    /// <summary>
    /// Accepts exactly the configuration written to disk. Newer working edits
    /// and drafts may have arrived during the asynchronous write and stay intact.
    /// </summary>
    public void AcceptPersistedOverrides(RuntimeTemplateOverrides persistedOverrides, DateTimeOffset savedAt) {
        ArgumentNullException.ThrowIfNull(persistedOverrides);
        _savedOverrides = RuntimeTemplateOverridesCloner.Clone(persistedOverrides);
        SavedAt = savedAt;
    }

    public void AcceptPersistedName(string name, DateTimeOffset savedAt) {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        SavedAt = savedAt;
    }

    private static BuiltInTemplateDefaults CloneDefaults(BuiltInTemplateDefaults defaults) {
        return new BuiltInTemplateDefaults {
            BorderPercent = defaults.BorderPercent,
            BorderColor = defaults.BorderColor,
            Background = defaults.Background with { },
            MetadataDefaults = new MetadataDefaults { OnMissing = defaults.MetadataDefaults.OnMissing },
        };
    }

    private static ResolvedCapabilitySet CloneCapabilities(ResolvedCapabilitySet source) {
        return new ResolvedCapabilitySet(source.Select(static capability => capability with {
            AllowedValues = AsReadOnly(capability.AllowedValues),
            AllowedOverlayAnchors = AsReadOnly(capability.AllowedOverlayAnchors),
            AllowedBackgroundModes = AsReadOnly(capability.AllowedBackgroundModes),
            AllowedContentSources = AsReadOnly(capability.AllowedContentSources),
            AllowedMetadataFields = AsReadOnly(capability.AllowedMetadataFields),
            AllowedFontIds = AsReadOnly(capability.AllowedFontIds),
            Target = capability.Target is { } target
                ? target with {
                    DefaultContent = target.DefaultContent is { } content
                        ? TextContentUtilities.Clone(content)
                        : null,
                }
                : null,
        }));
    }

    private static IReadOnlyList<T>? AsReadOnly<T>(IReadOnlyList<T>? values) {
        return values is null ? null : Array.AsReadOnly(values.ToArray());
    }
}
