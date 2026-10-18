using System.Text.Json.Serialization;

namespace Parergon.App.Models.Templates;

/// <summary>
/// Content and styling for an information bar. Its structural or overlay
/// placement is defined by FrameSideSpec or TemplateOverlay, never here. The
/// internal layout always uses physical canvas coordinates.
/// </summary>
public sealed class InfoBar {
    public required string Id { get; init; }

    public ArgbColor? BackgroundColor { get; init; }

    /// <summary>
    /// Default font identity used by Glyph Connectors and as the family for
    /// Text font variant keys. Full Text font IDs override this default. It
    /// deliberately contains no text-size or color semantics.
    /// </summary>
    public string? DefaultFontId { get; init; }

    /// <summary>
    /// Uniform horizontal spacing between neighboring items in one content
    /// group, expressed in normalized logical visual units.
    /// </summary>
    public decimal ItemGapLogical { get; init; } = 0;

    /// <summary>
    /// Uniform vertical spacing between adjacent logical rows, expressed in
    /// normalized logical visual units. A missing value in an existing v5
    /// template intentionally retains the compact zero-gap default.
    /// </summary>
    public decimal RowGapLogical { get; init; } = 0;

    /// <summary>Template baseline multiplier applied before the shared Logo adjustment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoBaseScale { get; init; }

    /// <summary>Shared Logo adjustment in percent; zero uses the template baseline size.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoScalePercent { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InfoBarLayout? Layout { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoForeground { get; init; }

    public List<InfoBarItem> Items { get; init; } = [];
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CombinationInfoBarItem), "combination")]
[JsonDerivedType(typeof(ConnectorInfoBarItem), "connector")]
[JsonDerivedType(typeof(DividerInfoBarItem), "divider")]
[JsonDerivedType(typeof(LogoInfoBarItem), "logo")]
[JsonDerivedType(typeof(IconInfoBarItem), "icon")]
[JsonDerivedType(typeof(TextInfoBarItem), "text")]
public abstract class InfoBarItem {
    public required string Id { get; init; }

    public required uint Order { get; init; }

    /// <summary>
    /// Zero-based row index within the information bar.
    /// </summary>
    public required uint Row { get; init; }

    /// <summary>
    /// Number of vertical tracks available to this item. It is independent of
    /// the content type and must be at least one.
    /// </summary>
    public uint RowSpan { get; init; } = 1;

    public required InfoBarColumn Column { get; init; }

    /// <summary>
    /// Optional items reserve a stable order in a template and may be enabled
    /// or disabled by a sparse runtime override. Required items stay active.
    /// </summary>
    public bool Optional { get; init; }

    /// <summary>
    /// Template-default activity. An inactive optional item is removed before
    /// all Grid sizing and gap calculations; it is distinct from empty
    /// metadata content.
    /// </summary>
    public bool Active { get; init; } = true;
}

public sealed class LogoInfoBarItem : InfoBarItem {
    /// <summary>
    /// Stable logical identity resolved by LogoRegistry. Template JSON never
    /// stores a file path, format, or intrinsic dimensions.
    /// </summary>
    public string? AssetId { get; init; }

    /// <summary>
    /// Legacy v5/v6 height. New templates use InfoBar.LogoScalePercent.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LogoHeightLogical { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArgbColor? TintColor { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TintWithForeground { get; init; }
}

/// <summary>A fixed template decoration, independent from editable Logo slots.</summary>
public sealed class IconInfoBarItem : InfoBarItem {
    public required string AssetId { get; init; }

    public required decimal HeightLogical { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IconTextLabel? Label { get; init; }
}

/// <summary>
/// Text drawn inside an icon frame using the final font and color of another
/// Text item in the same InfoBar. The frame asset contains no baked-in label.
/// </summary>
public sealed class IconTextLabel {
    public required string Text { get; init; }

    public required string FontSourceItemId { get; init; }

    public decimal FontSizeScale { get; init; } = 0.8m;
}

public sealed class TextInfoBarItem : InfoBarItem {
    public required TextContent Content { get; init; }

    public required FontSpec Font { get; init; }

}

/// <summary>
/// A non-textual visual relationship between ordered InfoBar content items.
/// The symbol itself determines whether Native receives a primitive line or a
/// glyph. Connector sizing never inherits a Text point size.
/// </summary>
public sealed class ConnectorInfoBarItem : InfoBarItem {
    public required string Symbol { get; init; }

    /// <summary>
    /// Fraction of the item's resolved row-span height used as the visual
    /// scale. The default intentionally reflects the template-design default,
    /// not a font scale.
    /// </summary>
    public decimal VisualScale { get; init; } = 0.70m;

    /// <summary>
    /// Primitive vertical-line thickness as a fraction of the resolved
    /// row-span height. Glyph connectors must leave this unset.
    /// </summary>
    public decimal? ThicknessScale { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArgbColor? Color { get; init; }
}

/// <summary>
/// A primitive visual separator between a Logo area and metadata. It is kept
/// separate from Connector, whose semantic role is Logo-to-Logo relation.
/// </summary>
public sealed class DividerInfoBarItem : InfoBarItem {
    public decimal VisualScale { get; init; } = 0.70m;

    public required decimal ThicknessScale { get; init; }

    public required ArgbColor Color { get; init; }
}

/// <summary>
/// A non-recursive local layout unit. It participates in the outer InfoBar
/// Grid as one ordinary item and currently supports vertical Text leaves.
/// </summary>
public sealed class CombinationInfoBarItem : InfoBarItem {
    public required CombinationDirection Direction { get; init; }

    public required CombinationHorizontalAlignment HorizontalAlignment { get; init; }

    public decimal RowGapLogical { get; init; }

    public List<CombinationLeafItem> Items { get; init; } = [];
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(CombinationTextInfoBarItem), "text")]
public abstract class CombinationLeafItem {
    public required string Id { get; init; }
}

public sealed class CombinationTextInfoBarItem : CombinationLeafItem {
    public required TextContent Content { get; init; }

    public required FontSpec Font { get; init; }
}
