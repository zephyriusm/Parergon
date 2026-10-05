using Watermark.App.Models.Templates;
using Watermark.App.Models.Templates.Capabilities;
using Watermark.App.Models.Images;

namespace Watermark.App.Services.Templates.Capabilities;

/// <summary>
/// Converts optional capability value lists at the JSON boundary. Position is
/// the first value-constrained property and reuses the domain CanvasSide enum.
/// </summary>
public sealed class CapabilityAllowedValuesParser
{
    private static readonly IReadOnlyDictionary<string, CanvasSide> PositionValues =
        new Dictionary<string, CanvasSide>(StringComparer.Ordinal) {
            ["top"] = CanvasSide.Top,
            ["right"] = CanvasSide.Right,
            ["bottom"] = CanvasSide.Bottom,
            ["left"] = CanvasSide.Left,
        };

    public IReadOnlyList<CanvasSide>? Parse(
        WatermarkPropertyKey propertyKey,
        IReadOnlyList<string>? rawValues)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (rawValues is null)
        {
            return null;
        }

        if (propertyKey is not InfoBarPositionKey)
        {
            throw new CapabilityAllowedValuesParseException(
                $"allowedValues is not supported for property '{propertyKey.CanonicalName}'.");
        }

        if (rawValues.Count == 0)
        {
            throw new CapabilityAllowedValuesParseException(
                "Editable InfoBar position requires at least one allowed value.");
        }

        var values = new List<CanvasSide>(rawValues.Count);
        var seen = new HashSet<CanvasSide>();
        for (var index = 0; index < rawValues.Count; index++)
        {
            var rawValue = rawValues[index];
            if (string.IsNullOrWhiteSpace(rawValue)
                || !PositionValues.TryGetValue(rawValue, out var side))
            {
                throw new CapabilityAllowedValuesParseException(
                    $"Unknown InfoBar position: {rawValue ?? "<null>"}.");
            }

            if (!seen.Add(side))
            {
                throw new CapabilityAllowedValuesParseException(
                    $"Duplicate InfoBar position: {rawValue}.");
            }

            values.Add(side);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    public IReadOnlyList<OverlayAnchor>? ParseOverlayAnchors(
        WatermarkPropertyKey propertyKey,
        IReadOnlyList<string>? rawValues) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (rawValues is null) {
            return null;
        }

        if (propertyKey is not OverlayPositionKey) {
            throw new CapabilityAllowedValuesParseException(
                $"allowedValues is not supported for property '{propertyKey.CanonicalName}'.");
        }

        if (rawValues.Count == 0) {
            throw new CapabilityAllowedValuesParseException(
                "Editable overlay position requires at least one allowed value.");
        }

        var values = new List<OverlayAnchor>(rawValues.Count);
        var seen = new HashSet<OverlayAnchor>();
        foreach (var rawValue in rawValues) {
            var anchor = rawValue switch {
                "topLeft" => OverlayAnchor.TopLeft,
                "topCenter" => OverlayAnchor.TopCenter,
                "topRight" => OverlayAnchor.TopRight,
                "centerLeft" => OverlayAnchor.CenterLeft,
                "center" => OverlayAnchor.Center,
                "centerRight" => OverlayAnchor.CenterRight,
                "bottomLeft" => OverlayAnchor.BottomLeft,
                "bottomCenter" => OverlayAnchor.BottomCenter,
                "bottomRight" => OverlayAnchor.BottomRight,
                _ => (OverlayAnchor?)null,
            };
            if (anchor is null) {
                throw new CapabilityAllowedValuesParseException(
                    $"Unknown overlay position: {rawValue ?? "<null>"}.");
            }

            if (!seen.Add(anchor.Value)) {
                throw new CapabilityAllowedValuesParseException(
                    $"Duplicate overlay position: {rawValue}.");
            }

            values.Add(anchor.Value);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    public IReadOnlyList<BackgroundMode>? ParseBackgroundModes(
        WatermarkPropertyKey propertyKey,
        IReadOnlyList<string>? rawValues) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (rawValues is null) {
            return null;
        }

        if (propertyKey is not BackgroundModeKey) {
            throw new CapabilityAllowedValuesParseException(
                $"allowedValues is not supported for property '{propertyKey.CanonicalName}'.");
        }

        if (rawValues.Count == 0) {
            throw new CapabilityAllowedValuesParseException(
                "Editable Background mode requires at least one allowed value.");
        }

        var values = new List<BackgroundMode>(rawValues.Count);
        var seen = new HashSet<BackgroundMode>();
        foreach (var rawValue in rawValues) {
            var mode = rawValue switch {
                "white" => BackgroundMode.White,
                "blurry" => BackgroundMode.Blurry,
                "black" => BackgroundMode.Black,
                // Accept the pre-Background-template capability spelling so
                // existing sidecars remain loadable during the transition.
                "solid" => BackgroundMode.White,
                "image" => BackgroundMode.Blurry,
                _ => (BackgroundMode?)null,
            };
            if (mode is null) {
                throw new CapabilityAllowedValuesParseException(
                    $"Unknown Background mode: {rawValue ?? "<null>"}.");
            }

            if (!seen.Add(mode.Value)) {
                throw new CapabilityAllowedValuesParseException(
                    $"Duplicate Background mode: {rawValue}.");
            }

            values.Add(mode.Value);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    public IReadOnlyList<ContentSourceKind>? ParseContentSources(
        WatermarkPropertyKey propertyKey,
        IReadOnlyList<string>? rawValues) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (rawValues is null) {
            return null;
        }

        if (propertyKey is not ContentSourceKey) {
            throw new CapabilityAllowedValuesParseException(
                $"allowedSources is not supported for property '{propertyKey.CanonicalName}'.");
        }

        if (rawValues.Count == 0) {
            throw new CapabilityAllowedValuesParseException(
                "Content source capability requires at least one allowed source.");
        }

        var values = new List<ContentSourceKind>(rawValues.Count);
        var seen = new HashSet<ContentSourceKind>();
        foreach (var rawValue in rawValues) {
            var value = rawValue switch {
                "metadata" => ContentSourceKind.Metadata,
                "text" => ContentSourceKind.Text,
                _ => (ContentSourceKind?)null,
            };
            if (value is null) {
                throw new CapabilityAllowedValuesParseException(
                    $"Unknown content source: {rawValue ?? "<null>"}.");
            }

            if (!seen.Add(value.Value)) {
                throw new CapabilityAllowedValuesParseException(
                    $"Duplicate content source: {rawValue}.");
            }

            values.Add(value.Value);
        }

        return Array.AsReadOnly(values.ToArray());
    }

    public IReadOnlyList<string>? ParseMetadataFields(
        WatermarkPropertyKey propertyKey,
        IReadOnlyList<string>? rawValues) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (rawValues is null) {
            return null;
        }

        if (propertyKey is not ContentSourceKey) {
            throw new CapabilityAllowedValuesParseException(
                $"allowedMetadataFields is not supported for property '{propertyKey.CanonicalName}'.");
        }

        if (rawValues.Count == 0) {
            throw new CapabilityAllowedValuesParseException(
                "Content source capability requires at least one allowed metadata field.");
        }

        var values = new List<string>(rawValues.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawValue in rawValues) {
            if (string.IsNullOrWhiteSpace(rawValue)
                || !MetadataFieldNames.IsSupported(rawValue)) {
                throw new CapabilityAllowedValuesParseException(
                    $"Unknown metadata field: {rawValue ?? "<null>"}.");
            }

            if (!seen.Add(rawValue)) {
                throw new CapabilityAllowedValuesParseException(
                    $"Duplicate metadata field: {rawValue}.");
            }

            values.Add(rawValue);
        }

        return Array.AsReadOnly(values.ToArray());
    }
}

public sealed class CapabilityAllowedValuesParseException : FormatException
{
    public CapabilityAllowedValuesParseException(string message)
        : base(message)
    {
    }
}
