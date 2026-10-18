using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Templates.Capabilities;

public enum CapabilityTargetKind {
    FrameSide,
    FrameBorderGroup,
    InfoBarPlacement,
    InfoBarItem,
    Background,
    Canvas,
    InfoBar,
}

public enum CapabilityItemKind {
    Combination,
    Connector,
    Divider,
    Logo,
    Text,
}

/// <summary>
/// A renderer/domain target resolved from a typed property key. It contains
/// only template-domain identity and no UI control types.
/// </summary>
public sealed record WatermarkCapabilityTarget {
    public required CapabilityTargetKind Kind { get; init; }

    public PhotoCornersSettings? DefaultPhotoCorners { get; init; }

    public CanvasSide? Side { get; init; }

    public string? InfoBarId { get; init; }

    public string? OverlayId { get; init; }

    public OverlayAnchor? DefaultOverlayAnchor { get; init; }

    public string? ItemId { get; init; }

    public string? CombinationItemId { get; init; }

    public string? LeafId { get; init; }

    public CapabilityItemKind? ItemKind { get; init; }

    public int? Slot { get; init; }

    public LogoSlot? LogoSlot { get; init; }

    public LogoSource? DefaultLogoSource { get; init; }

    public LogoSource? EnabledLogoSource { get; init; }

    public string? DefaultConnectorText { get; init; }

    public TextContent? DefaultContent { get; init; }

    public string? DefaultFontId { get; init; }

    public bool DefaultItalic { get; init; }

    public bool DefaultBold { get; init; }

    public decimal? DefaultFontSizePt { get; init; }

    public ArgbColor? DefaultTextColor { get; init; }

    public bool DefaultAutoForeground { get; init; }

    public bool? DefaultActive { get; init; }

    public bool? IsOptional { get; init; }

    /// <summary>
    /// Template-defined percentage for a logical placement or a uniform frame
    /// border group. It is carried with the target so reducers can remove a
    /// differential size override when the user returns to the template
    /// default.
    /// </summary>
    public decimal? DefaultPercent { get; init; }

    public BackgroundMode? DefaultBackgroundMode { get; init; }

    public NormalizedIntensity? DefaultBlurIntensity { get; init; }

    public NormalizedIntensity? DefaultShadowIntensity { get; init; }
}
