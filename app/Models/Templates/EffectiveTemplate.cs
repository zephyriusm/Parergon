using Parergon.App.Models.Logos;

namespace Parergon.App.Models.Templates;

/// <summary>
/// The immutable render input produced from BuiltInTemplateDefaults,
/// WatermarkTemplate, and RuntimeTemplateOverrides. It retains the definition
/// for content while exposing a fully resolved structural frame. Content
/// overrides are already merged into the effective InfoBar item records.
/// </summary>
public sealed class EffectiveTemplate {
    public required WatermarkTemplate Definition { get; init; }

    public required EffectiveFrame Frame { get; init; }

    public required BackgroundSettings Background { get; init; }

    public CanvasDefinition Canvas => Definition.Canvas;

    public PhotoCornersSettings? ResolvedPhotoCorners { get; init; }

    public PhotoCornersSettings PhotoCorners => ResolvedPhotoCorners
        ?? PhotoCornersSettings.FromTemplate(Canvas);

    public MetadataDefaults MetadataDefaults => Definition.MetadataDefaults;

    public required IReadOnlyList<EffectiveInfoBar> InfoBars { get; init; }

    public IReadOnlyList<TemplateOverlay>? ResolvedOverlays { get; init; }

    public IReadOnlyList<TemplateOverlay> Overlays => ResolvedOverlays ?? Definition.Overlays;
}

public sealed class EffectiveFrame {
    public required EffectiveFrameSide Top { get; init; }

    public required EffectiveFrameSide Right { get; init; }

    public required EffectiveFrameSide Bottom { get; init; }

    public required EffectiveFrameSide Left { get; init; }

    public EffectiveFrameSide GetSide(CanvasSide side) {
        return side switch {
            CanvasSide.Top => Top,
            CanvasSide.Right => Right,
            CanvasSide.Bottom => Bottom,
            CanvasSide.Left => Left,
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };
    }
}

/// <summary>
/// Type-specific defaults and sparse overrides have been applied. Pixel bounds
/// still do not exist at this layer.
/// </summary>
public sealed class EffectiveFrameSide {
    public required FrameSideType Type { get; init; }

    public FrameSizing Sizing { get; init; }

    public required decimal Percent { get; init; }

    /// <summary>
    /// The template-side percentage before a runtime size override. This
    /// remains attached to the projected structural side so geometry can
    /// measure an InfoBar against its own definition after a move.
    /// </summary>
    public required decimal TemplatePercent { get; init; }

    public ArgbColor? Color { get; init; }

    public string? InfoBarId { get; init; }
}

/// <summary>
/// Content after template defaults and sparse runtime overrides have been
/// merged. Structural placement remains outside this model.
/// </summary>
public sealed record EffectiveInfoBar(
    string Id,
    ArgbColor? BackgroundColor,
    string? DefaultFontId,
    decimal ItemGapLogical,
    decimal RowGapLogical,
    IReadOnlyList<EffectiveInfoBarItem> Items) {
    public InfoBarLayout? Layout { get; init; }

    public decimal LogoBaseScale { get; init; } = 1m;

    public decimal LogoScalePercent { get; init; } = LogoSizeSettings.DefaultPercent;

    public decimal? LegacyLogoSizePercent { get; init; }

    public bool AutoForeground { get; init; }
}

public abstract record EffectiveInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    bool IsActive = true);

public sealed record EffectiveIconInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    string AssetId,
    decimal HeightLogical,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive) {
    public IconTextLabel? Label { get; init; }
}

/// <summary>
/// A resolved Logo item. Legacy template/runtime fields remain available for
/// compatibility, while <see cref="ConfiguredSource"/> carries the typed
/// Inspector selection when a LogoSource override is present.
/// </summary>
public sealed record EffectiveLogoInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    string? AssetId,
    decimal? LogoHeightLogical,
    string? RuntimeAssetId = null,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive) {
    public LogoSource? ConfiguredSource { get; init; }

    public ArgbColor? TintColor { get; init; }

    public bool TintWithForeground { get; init; }

    public bool AutoForeground { get; init; }
}

public sealed record EffectiveTextInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    TextContent Content,
    FontSpec Font,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive);

public sealed record EffectiveConnectorInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    string Symbol,
    decimal VisualScale,
    decimal? ThicknessScale,
    ArgbColor Color,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive) {
    public bool AutoForeground { get; init; }
}

public sealed record EffectiveDividerInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    decimal VisualScale,
    decimal ThicknessScale,
    ArgbColor Color,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive);

public sealed record EffectiveCombinationTextInfoBarItem(
    string Id,
    TextContent Content,
    FontSpec Font);

public sealed record EffectiveCombinationInfoBarItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    CombinationDirection Direction,
    CombinationHorizontalAlignment HorizontalAlignment,
    decimal RowGapLogical,
    IReadOnlyList<EffectiveCombinationTextInfoBarItem> Items,
    bool IsActive = true)
    : EffectiveInfoBarItem(Id, Order, Row, RowSpan, Column, IsActive);
