using Watermark.App.Models.Templates.Capabilities;

namespace Watermark.App.Models.Templates;

/// <summary>
/// A saved child of one built-in preset. Its complete baseline is independent
/// of later changes to the installed preset and application defaults.
/// </summary>
public sealed record UserTemplateDocument {
    public required int SchemaVersion { get; init; }

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string PresetId { get; init; }

    public required string PresetRevision { get; init; }

    public required WatermarkTemplate BaseTemplateSnapshot { get; init; }

    public required RawCapabilityDocument CapabilitiesSnapshot { get; init; }

    public required BuiltInTemplateDefaults DefaultsSnapshot { get; init; }

    public required RuntimeTemplateOverrides SavedOverrides { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }
}
