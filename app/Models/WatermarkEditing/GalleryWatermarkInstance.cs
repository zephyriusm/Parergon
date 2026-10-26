using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Templates;

namespace Parergon.App.Models.WatermarkEditing;

/// <summary>
/// One photo's template state. Applying a template creates a new identity and
/// captures a complete baseline; subsequent edits only change this session.
/// </summary>
public sealed class GalleryWatermarkInstance {
    public GalleryWatermarkInstance(
        string photoId,
        string entryId,
        string presetId,
        string name,
        WatermarkTemplate definition,
        ResolvedCapabilitySet capabilities,
        RuntimeTemplateOverrides? savedOverrides = null,
        BuiltInTemplateDefaults? defaultsSnapshot = null,
        DateTimeOffset? savedAt = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(photoId);
        if (photoId.Any(char.IsControl)) {
            throw new ArgumentException("Photo identity cannot contain control characters.", nameof(photoId));
        }

        InstanceId = Guid.NewGuid().ToString("N");
        PhotoId = photoId;
        Snapshot = new GalleryTemplateSnapshot(
            entryId, presetId, name, definition, capabilities,
            savedOverrides, defaultsSnapshot, savedAt);
        EditSession = Snapshot.CreateEditSession();
    }

    public string InstanceId { get; }

    public string PhotoId { get; }

    public GalleryTemplateSnapshot Snapshot { get; }

    public TemplateEditSession EditSession { get; }

    public long EditRevision => EditSession.EditRevision;

    /// <summary>
    /// Complete sparse configuration for the current legacy definition. The
    /// captured user-template baseline remains available separately in Snapshot.
    /// </summary>
    public RuntimeTemplateOverrides Overrides => EditSession.WorkingOverrides;

    public EffectiveTemplate BuildEffectiveTemplate(EffectiveTemplateBuilder builder) {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Build(
            Snapshot.Definition, Overrides, Snapshot.DefaultsSnapshot);
    }
}
