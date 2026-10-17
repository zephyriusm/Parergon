using System.Text.Json.Serialization;
using Parergon.App.Models.Logos;

namespace Parergon.App.Models.Templates;

/// <summary>
/// Sparse, session-scoped changes made by the UI. Applying this patch never
/// mutates the loaded WatermarkTemplate definition or its JSON file.
/// </summary>
public sealed class RuntimeTemplateOverrides {
    // Read compatibility for the previous absolute 0..100 group percentage.
    // New edits are stored on InfoBars[].LogoScalePercent.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoSizePercent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PhotoCornersRuntimeOverride? PhotoCorners { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayPositionRuntimeOverride? OverlayPosition { get; init; }

    /// <summary>
    /// Sparse placement override for the single frame InfoBar targeted by the
    /// current position capability. The template definition remains unchanged.
    /// </summary>
    public InfoBarPositionRuntimeOverride? InfoBarPosition { get; init; }

    /// <summary>
    /// Logical InfoBar thickness override. It follows the InfoBar when the
    /// position capability projects it to another physical frame side.
    /// </summary>
    public InfoBarSizeRuntimeOverride? InfoBarSize { get; init; }

    /// <summary>
    /// Uniform border thickness override. All frame sides whose type is
    /// <c>border</c> consume this value; InfoBar sides do not.
    /// </summary>
    public SidebarWidthRuntimeOverride? SidebarWidth { get; init; }

    /// <summary>
    /// Background properties are deliberately sparse and independent. Changing
    /// one of them never rewrites the other two.
    /// </summary>
    public BackgroundMode? BackgroundModeOverride { get; init; }

    public NormalizedIntensity? BackgroundBlurOverride { get; init; }

    public NormalizedIntensity? BackgroundShadowOverride { get; init; }

    public FrameRuntimeOverrides? Frame { get; init; }

    /// <summary>
    /// Sparse content-size overrides. They do not mutate the template
    /// definition and are applied after each item's template default.
    /// </summary>
    public List<InfoBarRuntimeOverride> InfoBars { get; init; } = [];

    /// <summary>
    /// Atomic configured Logo source overrides. Each entry addresses one
    /// stable Logo slot and never exposes Active and AssetId as separate UI
    /// operations.
    /// </summary>
    public List<LogoSourceRuntimeOverride> Logos { get; init; } = [];
}

public sealed class OverlayPositionRuntimeOverride {
    public required string OverlayId { get; init; }

    public required OverlayAnchor Anchor { get; init; }
}

public sealed class LogoSourceRuntimeOverride {
    public required LogoSlot Slot { get; init; }

    public required string InfoBarId { get; init; }

    public required string ItemId { get; init; }

    public required LogoSource Source { get; init; }
}

public sealed class InfoBarPositionRuntimeOverride {
    public required string InfoBarId { get; init; }

    public required CanvasSide Side { get; init; }
}

public sealed class InfoBarSizeRuntimeOverride {
    public required string InfoBarId { get; init; }

    public required decimal Percent { get; init; }
}

public sealed class SidebarWidthRuntimeOverride {
    public required decimal Percent { get; init; }
}

public sealed class InfoBarRuntimeOverride {
    public required string InfoBarId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoScalePercent { get; set; }

    public SeparatorOverride? DefaultSeparatorOverride { get; set; }

    public List<InfoBarItemRuntimeOverride> Items { get; init; } = [];

    /// <summary>
    /// Content overrides for combination leaves remain in the owning InfoBar
    /// domain; they are not promoted to a separate top-level runtime system.
    /// </summary>
    public List<InfoBarLeafRuntimeOverride> Leaves { get; init; } = [];
}

public sealed class InfoBarItemRuntimeOverride {
    public required string ItemId { get; init; }

    /// <summary>
    /// Overrides only an optional item's template-default activity. Inactive
    /// items are filtered before InfoBar sizing and Native planning.
    /// </summary>
    public bool? Active { get; init; }

    /// <summary>
    /// Optional complete registered font-face identity for a Text item. The
    /// identity is resolved through FontRegistry; no file path is stored here.
    /// </summary>
    public string? FontId { get; init; }

    /// <summary>Null inherits the template's additional italic styling.</summary>
    public bool? Italic { get; init; }

    /// <summary>Null inherits the template's additional bold styling.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Bold { get; init; }

    /// <summary>
    /// Optional point-style font size for a Text item in the normalized visual
    /// design space.
    /// </summary>
    public decimal? FontSizePt { get; init; }

    /// <summary>
    /// Optional text color override. Null means the template FontSpec.Color is
    /// inherited; the explicit ColorDefaultValue edit removes this payload.
    /// </summary>
    public ArgbColor? Color { get; init; }

    /// <summary>
    /// Optional displayed height in normalized logical visual units for a Logo
    /// item.
    /// </summary>
    public decimal? LogoHeightLogical { get; init; }

    /// <summary>
    /// Supplies or replaces a Logo item's logical identity. This is needed for
    /// an inactive optional Logo slot that intentionally has no template asset.
    /// </summary>
    public string? AssetId { get; init; }

    /// <summary>
    /// Optional single-line text for a Logo connector. Null inherits its
    /// template symbol; an inactive connector is represented by Active=false.
    /// </summary>
    public string? ConnectorText { get; init; }

    public TextContent? ContentOverride { get; init; }

    public ContentMode? ContentMode { get; init; }

    public SeparatorOverride? SeparatorOverride { get; init; }
}

public sealed class InfoBarLeafRuntimeOverride {
    public required string CombinationItemId { get; init; }

    public required string LeafId { get; init; }

    /// <summary>
    /// Optional complete registered font-face identity for a Combination Text
    /// leaf. The identity is resolved through FontRegistry.
    /// </summary>
    public string? FontId { get; init; }

    /// <summary>Null inherits the template's additional italic styling.</summary>
    public bool? Italic { get; init; }

    /// <summary>Null inherits the template's additional bold styling.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Bold { get; init; }

    /// <summary>
    /// Optional point-style font size in the normalized visual design space.
    /// </summary>
    public decimal? FontSizePt { get; init; }

    /// <summary>
    /// Optional text color override for a Combination Text leaf.
    /// </summary>
    public ArgbColor? Color { get; init; }

    public TextContent? ContentOverride { get; init; }

    public ContentMode? ContentMode { get; init; }

    public SeparatorOverride? SeparatorOverride { get; init; }
}

/// <summary>
/// Sparse per-side overrides. A null property means "inherit from the template".
/// Removing the side patch performs reset without writing a prior value back to
/// the template definition.
/// </summary>
public sealed class FrameRuntimeOverrides {
    public FrameSideRuntimeOverride? Top { get; init; }

    public FrameSideRuntimeOverride? Right { get; init; }

    public FrameSideRuntimeOverride? Bottom { get; init; }

    public FrameSideRuntimeOverride? Left { get; init; }

    public FrameSideRuntimeOverride? GetSide(CanvasSide side) {
        return side switch {
            CanvasSide.Top => Top,
            CanvasSide.Right => Right,
            CanvasSide.Bottom => Bottom,
            CanvasSide.Left => Left,
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, null),
        };
    }
}

public sealed class FrameSideRuntimeOverride {
    public decimal? Percent { get; init; }

    public ArgbColor? Color { get; init; }
}
