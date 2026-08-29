using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>
/// A renderer-independent watermark template definition.
/// </summary>
public sealed class WatermarkTemplate {
    public required int FormatVersion { get; init; }

    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public List<string> Tags { get; init; } = [];

    public required CanvasDefinition Canvas { get; init; }

    /// <summary>
    /// The read-only template definition's structural frame. Runtime changes
    /// are represented separately by RuntimeTemplateOverrides.
    /// </summary>
    public required FrameDefinition Frame { get; init; }

    /// <summary>
    /// Optional template-persisted Background settings. A missing value is
    /// resolved as white with blur 50 by EffectiveTemplateBuilder.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TemplateBackgroundSettings? Background { get; init; }

    public MetadataDefaults MetadataDefaults { get; init; } = new();

    public List<InfoBar> InfoBars { get; init; } = [];

    /// <summary>
    /// Template-defined overlays. The first version exposes no free-form
    /// overlay designer; these entries remain declarative template content.
    /// </summary>
    public List<TemplateOverlay> Overlays { get; init; } = [];
}
