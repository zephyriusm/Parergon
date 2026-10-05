using System.Globalization;
using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;

namespace Watermark.App.Services.Templates.Capabilities;

/// <summary>
/// The only component that knows the capability sidecar key protocol.
/// </summary>
public sealed class CapabilityPropertyKeyParser {
    private static readonly IReadOnlyDictionary<string, Func<WatermarkPropertyKey>> KnownKeys =
        new Dictionary<string, Func<WatermarkPropertyKey>>(StringComparer.Ordinal) {
            ["infoBar.position"] = static () => new InfoBarPositionKey(),
            ["overlay.position"] = static () => new OverlayPositionKey(),
            ["infoBar.size"] = static () => new InfoBarSizeKey(),
            ["sidebar.width"] = static () => new SidebarWidthKey(),
            ["background.mode"] = static () => new BackgroundModeKey(),
            ["background.blur"] = static () => new BackgroundBlurKey(),
            ["background.shadow"] = static () => new BackgroundShadowKey(),
            ["content.source"] = static () => new ContentSourceKey(),
            ["content.enabled"] = static () => new ContentEnabledKey(),
            ["typography.font"] = static () => new TypographyFontKey(),
            ["typography.fontSize"] = static () => new TypographyFontSizeKey(),
            ["color.text"] = static () => new TextColorKey(),
        };

    private static readonly IReadOnlyDictionary<string, CanvasSide> FrameSides =
        new Dictionary<string, CanvasSide>(StringComparer.Ordinal) {
            ["top"] = CanvasSide.Top,
            ["right"] = CanvasSide.Right,
            ["bottom"] = CanvasSide.Bottom,
            ["left"] = CanvasSide.Left,
        };

    public WatermarkPropertyKey Parse(string rawKey) {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawKey);

        if (KnownKeys.TryGetValue(rawKey, out var keyFactory)) {
            return keyFactory();
        }

        if (TryParseLogoSource(rawKey, out var logoSourceKey)) {
            return logoSourceKey;
        }

        if (TryParseFrameProperty(rawKey, out var framePropertyKey)) {
            return framePropertyKey;
        }

        throw new CapabilityPropertyKeyParseException(
            rawKey,
            $"Unknown capability property key: {rawKey}");
    }

    private static bool TryParseLogoSource(
        string rawKey,
        out LogoSourceKey key) {
        key = null!;
        var segments = rawKey.Split('.');
        if (segments.Length != 3
            || !string.Equals(segments[0], "logo", StringComparison.Ordinal)
            || !string.Equals(segments[2], "source", StringComparison.Ordinal)) {
            return false;
        }

        if (!int.TryParse(
                segments[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var slot)
            || slot <= 0) {
            throw new CapabilityPropertyKeyParseException(
                rawKey,
                $"Invalid logo slot in capability property key: {rawKey}");
        }

        key = new LogoSourceKey(slot);
        return true;
    }

    private static bool TryParseFrameProperty(
        string rawKey,
        out WatermarkPropertyKey key) {
        key = null!;
        var segments = rawKey.Split('.');
        if (segments.Length == 2
            && string.Equals(segments[0], "frame", StringComparison.Ordinal)) {
            key = segments[1] switch {
                "percent" => new FramePercentKey(null),
                "color" => new FrameColorKey(null),
                _ => null!,
            };
            return key is not null;
        }

        if (segments.Length != 3
            || !string.Equals(segments[0], "frame", StringComparison.Ordinal)
            || !FrameSides.TryGetValue(segments[1], out var side)) {
            return false;
        }

        key = segments[2] switch {
            "percent" => new FramePercentKey(side),
            "color" => new FrameColorKey(side),
            _ => null!,
        };
        return key is not null;
    }
}

public sealed class CapabilityPropertyKeyParseException : FormatException {
    public CapabilityPropertyKeyParseException(string rawKey, string message)
        : base(message) {
        RawKey = rawKey;
    }

    public string RawKey { get; }
}
