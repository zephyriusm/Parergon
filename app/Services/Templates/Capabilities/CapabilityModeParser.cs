using Watermark.App.Models.Templates.Capabilities;

namespace Watermark.App.Services.Templates.Capabilities;

public sealed class CapabilityModeParser {
    private static readonly IReadOnlyDictionary<string, CapabilityMode> KnownModes =
        new Dictionary<string, CapabilityMode>(StringComparer.Ordinal) {
            ["hidden"] = CapabilityMode.Hidden,
            ["fixed"] = CapabilityMode.Fixed,
            ["editable"] = CapabilityMode.Editable,
        };

    public CapabilityMode Parse(string rawMode) {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawMode);

        if (KnownModes.TryGetValue(rawMode, out var mode)) {
            return mode;
        }

        throw new CapabilityModeParseException(
            rawMode,
            $"Invalid capability mode '{rawMode}'. Allowed values are hidden, fixed, and editable.");
    }
}

public sealed class CapabilityModeParseException : FormatException {
    public CapabilityModeParseException(string rawMode, string message)
        : base(message) {
        RawMode = rawMode;
    }

    public string RawMode { get; }
}
