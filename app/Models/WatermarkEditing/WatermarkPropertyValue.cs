using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;

namespace Parergon.App.Models.WatermarkEditing;

public abstract record WatermarkPropertyValue;

public sealed record PhotoCornersValue(bool Enabled, decimal RadiusLogical) : WatermarkPropertyValue;

public sealed record InfoBarPositionValue(CanvasSide Position) : WatermarkPropertyValue;

public sealed record OverlayPositionValue(OverlayAnchor Anchor) : WatermarkPropertyValue;

public sealed record BackgroundModeValue(BackgroundMode Mode) : WatermarkPropertyValue;

public sealed record NormalizedIntensityValue(NormalizedIntensity Intensity) : WatermarkPropertyValue;

public sealed record PercentageValue(decimal Percent) : WatermarkPropertyValue;

/// <summary>Removes only the overrides owned by one numeric slider property.</summary>
public sealed record SliderDefaultValue : WatermarkPropertyValue;

public sealed record ColorValue(ArgbColor Color) : WatermarkPropertyValue;

public sealed record LogoSourceValue : WatermarkPropertyValue {
    public LogoSourceValue(LogoSource source) {
        Source = source ?? throw new ArgumentNullException(nameof(source));
    }

    public LogoSource Source { get; }
}

public sealed record LogoConnectorTextValue(string Text) : WatermarkPropertyValue;

public sealed record BoolValue(bool IsEnabled) : WatermarkPropertyValue;

public sealed record FontIdValue : WatermarkPropertyValue {
    public FontIdValue(string fontId, bool? italic = null, bool? bold = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontId);
        FontId = fontId.Trim();
        Italic = italic;
        Bold = bold;
    }

    public string FontId { get; }

    public bool? Italic { get; }

    public bool? Bold { get; }
}

public sealed record FontSizePtValue(decimal FontSizePt) : WatermarkPropertyValue;

/// <summary>
/// Explicitly removes a text Color override so the effective value comes from
/// the template definition (or the existing renderer fallback when it is null).
/// </summary>
public sealed record ColorDefaultValue : WatermarkPropertyValue;

public sealed record ContentTextValue : WatermarkPropertyValue {
    public ContentTextValue(
        TextContent content,
        ContentMode? mode = null,
        SeparatorOverride? separatorOverride = null) {
        Content = TextContentUtilities.Clone(content);
        Mode = mode;
        SeparatorOverride = separatorOverride;
    }

    public TextContent Content { get; }

    public ContentMode? Mode { get; }

    public SeparatorOverride? SeparatorOverride { get; }
}

public sealed record ContentDefaultSeparatorValue(SeparatorOverride Override)
    : WatermarkPropertyValue;
