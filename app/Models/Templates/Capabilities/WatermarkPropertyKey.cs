using Parergon.App.Models.Logos;

namespace Parergon.App.Models.Templates.Capabilities;

/// <summary>
/// Strongly typed identity for a property that can be exposed by the
/// Inspector. JSON protocol strings are converted to this model exactly once
/// by CapabilityPropertyKeyParser.
/// </summary>
public abstract record WatermarkPropertyKey {
    public abstract string CanonicalName { get; }
}

/// <summary>Built-in photo setting shared by every template.</summary>
public sealed record PhotoCornersKey : WatermarkPropertyKey {
    public override string CanonicalName => "photo.corners";
}

public sealed record InfoBarPositionKey : WatermarkPropertyKey {
    public override string CanonicalName => "infoBar.position";
}

public sealed record OverlayPositionKey : WatermarkPropertyKey {
    public override string CanonicalName => "overlay.position";
}

public sealed record InfoBarSizeKey : WatermarkPropertyKey {
    public override string CanonicalName => "infoBar.size";
}

public sealed record SidebarWidthKey : WatermarkPropertyKey {
    public override string CanonicalName => "sidebar.width";
}

public sealed record LogoSourceKey : WatermarkPropertyKey {
    public LogoSourceKey(int slot) {
        LogoSlot = new LogoSlot(slot);
    }

    public LogoSourceKey(LogoSlot slot) {
        LogoSlot = slot;
    }

    public LogoSlot LogoSlot { get; }

    public int Slot => LogoSlot.Value;

    public override string CanonicalName => $"logo.{Slot}.source";
}

/// <summary>Application-owned editor for the optional Logo connector item.</summary>
public sealed record LogoConnectorTextKey : WatermarkPropertyKey {
    public override string CanonicalName => "logo.connectorText";
}

public sealed record LogoSizeKey : WatermarkPropertyKey {
    public override string CanonicalName => "logo.size";
}

public sealed record FramePercentKey : WatermarkPropertyKey {
    public FramePercentKey(CanvasSide? side) {
        Side = side;
    }

    public CanvasSide? Side { get; }

    public override string CanonicalName => Side is { } side
        ? $"frame.{side.ToString().ToLowerInvariant()}.percent"
        : "frame.percent";
}

public sealed record FrameColorKey : WatermarkPropertyKey {
    public FrameColorKey(CanvasSide? side) {
        Side = side;
    }

    public CanvasSide? Side { get; }

    public override string CanonicalName => Side is { } side
        ? $"frame.{side.ToString().ToLowerInvariant()}.color"
        : "frame.color";
}

public sealed record BackgroundModeKey : WatermarkPropertyKey {
    public override string CanonicalName => "background.mode";
}

/// <summary>
/// Retained only so older callers fail through the normal unsupported-key
/// path instead of breaking source compatibility. New capabilities use
/// BackgroundModeKey and the background.mode protocol name.
/// </summary>
[Obsolete("Use BackgroundModeKey.")]
public sealed record BackgroundStyleKey : WatermarkPropertyKey {
    public override string CanonicalName => "background.style";
}

public sealed record BackgroundBlurKey : WatermarkPropertyKey {
    public override string CanonicalName => "background.blur";
}

public sealed record BackgroundShadowKey : WatermarkPropertyKey {
    public override string CanonicalName => "background.shadow";
}

public sealed record ContentSourceKey : WatermarkPropertyKey {
    public override string CanonicalName => "content.source";
}

public sealed record ContentEnabledKey : WatermarkPropertyKey {
    public override string CanonicalName => "content.enabled";
}

public sealed record TypographyFontKey : WatermarkPropertyKey {
    public override string CanonicalName => "typography.font";
}

public sealed record TypographyFontSizeKey : WatermarkPropertyKey {
    public override string CanonicalName => "typography.fontSize";
}

public sealed record TextColorKey : WatermarkPropertyKey {
    public override string CanonicalName => "color.text";
}

/// <summary>
/// Internal fixed key for the InfoBar-level Content Default Separator. It is
/// not a dynamic capability key and is authorized through the owning
/// content.source capability.
/// </summary>
public sealed record ContentDefaultSeparatorKey : WatermarkPropertyKey {
    public override string CanonicalName => "content.defaultSeparator";
}

/// <summary>
/// Named first-version keys for callers that want a stable slot constant
/// without passing a numeric literal through UI code.
/// </summary>
public static class WatermarkPropertyKeys {
    public static LogoSourceKey Logo1SourceKey { get; } = new(1);

    public static LogoSourceKey Logo2SourceKey { get; } = new(2);
}
