using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;

namespace Parergon.App.Services.Templates;

/// <summary>
/// An isolated capture of a published template in the current template format.
/// Legacy saved overrides and defaults are part of this fixed baseline until
/// the new definition format can represent all of those design values.
/// </summary>
public sealed class GalleryTemplateSnapshot {
    private readonly TemplateEditSession _baseline;

    public GalleryTemplateSnapshot(
        string entryId,
        string presetId,
        string name,
        WatermarkTemplate definition,
        ResolvedCapabilitySet capabilities,
        RuntimeTemplateOverrides? savedOverrides = null,
        BuiltInTemplateDefaults? defaultsSnapshot = null,
        DateTimeOffset? savedAt = null) {
        _baseline = new TemplateEditSession(
            entryId, presetId, name, definition, capabilities,
            savedOverrides, defaultsSnapshot, savedAt);
    }

    public string EntryId => _baseline.EntryId;

    public string PresetId => _baseline.PresetId;

    public string Name => _baseline.Name;

    public DateTimeOffset? SavedAt => _baseline.SavedAt;

    public WatermarkTemplate Definition => _baseline.BaseTemplate;

    public ResolvedCapabilitySet Capabilities => _baseline.Capabilities;

    public BuiltInTemplateDefaults DefaultsSnapshot => _baseline.DefaultsSnapshot;

    public RuntimeTemplateOverrides SavedOverrides => _baseline.SavedOverrides;

    public TemplateEditSession CreateEditSession() {
        return new TemplateEditSession(
            EntryId, PresetId, Name, Definition, Capabilities,
            SavedOverrides, DefaultsSnapshot, SavedAt);
    }
}
