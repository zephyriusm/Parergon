namespace Watermark.App.Models.Templates.Capabilities;

public sealed record ResolvedCapability {
    public required WatermarkPropertyKey PropertyKey { get; init; }

    public required CapabilityMode Mode { get; init; }

    /// <summary>
    /// Optional Inspector-only display name for the resolved target.
    /// </summary>
    public string? DisplayName { get; init; }

    public bool? Editable { get; init; }

    public IReadOnlyList<CanvasSide>? AllowedValues { get; init; }

    public IReadOnlyList<OverlayAnchor>? AllowedOverlayAnchors { get; init; }

    public IReadOnlyList<BackgroundMode>? AllowedBackgroundModes { get; init; }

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

    public decimal? Minimum { get; init; }

    public decimal? Maximum { get; init; }

    public decimal? Step { get; init; }

    public bool AllowAuto { get; init; }

    public bool AllowNone { get; init; }

    /// <summary>
    /// Hidden declarations may intentionally target a property that is absent
    /// from a template, so their target is nullable.
    /// </summary>
    public WatermarkCapabilityTarget? Target { get; init; }
}
