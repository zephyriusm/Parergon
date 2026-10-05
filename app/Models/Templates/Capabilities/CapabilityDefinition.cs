namespace Watermark.App.Models.Templates.Capabilities;

/// <summary>
/// Parsed capability declaration. It contains no JSON protocol strings.
/// </summary>
public sealed record CapabilityDefinition {
    public required WatermarkPropertyKey PropertyKey { get; init; }

    public required CapabilityMode Mode { get; init; }

    /// <summary>
    /// Optional Inspector-only display name for a target. It never participates
    /// in target identity or RuntimeTemplateOverrides.
    /// </summary>
    public string? DisplayName { get; init; }

    public bool? Editable { get; init; }

    /// <summary>
    /// Optional, typed value restrictions. Position capabilities preserve the
    /// declaration order for deterministic Inspector presentation.
    /// </summary>
    public IReadOnlyList<CanvasSide>? AllowedValues { get; init; }

    public IReadOnlyList<OverlayAnchor>? AllowedOverlayAnchors { get; init; }

    public IReadOnlyList<BackgroundMode>? AllowedBackgroundModes { get; init; }

    /// <summary>
    /// Optional logical InfoBar identity used by size-like capabilities whose
    /// target cannot be inferred safely from the current physical side.
    /// </summary>
    public string? TargetInfoBarId { get; init; }

    public string? TargetItemId { get; init; }

    public string? TargetCombinationItemId { get; init; }

    public string? TargetLeafId { get; init; }

    public IReadOnlyList<ContentSourceKind>? AllowedContentSources { get; init; }

    public IReadOnlyList<string>? AllowedMetadataFields { get; init; }

    public IReadOnlyList<string>? AllowedFontIds { get; init; }

    public bool? AllowDisable { get; init; }

    public bool? AllowMetadataField { get; init; }

    public bool? AllowLiteralText { get; init; }

    public bool? AllowPreset { get; init; }

    public bool? AllowCustomTemplate { get; init; }

    /// <summary>
    /// Percentage values are expressed in the same 0-100 unit as the v5
    /// FrameSideSpec.Percent field.
    /// </summary>
    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }

    public decimal? Step { get; init; }

    public bool? AllowAuto { get; init; }

    public bool? AllowNone { get; init; }
}
