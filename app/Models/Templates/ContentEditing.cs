namespace Watermark.App.Models.Templates;

/// <summary>
/// Describes how the current content was assembled. It is deliberately a
/// small runtime hint; the persisted content remains ordinary TextContent.
/// </summary>
public enum ContentMode {
    Standard,
    Custom,
}

/// <summary>
/// Explicit separator policy state. A nullable SeparatorOverride property
/// means no runtime patch was written; when present, Mode still makes
/// Inherit and None unambiguous.
/// </summary>
public enum SeparatorOverrideMode {
    Inherit,
    Explicit,
    None,
}

public sealed record SeparatorOverride {
    public SeparatorOverride(
        SeparatorOverrideMode mode,
        string? value = null) {
        if (!Enum.IsDefined(mode)) {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (mode == SeparatorOverrideMode.Explicit
            && value is null) {
            throw new ArgumentNullException(nameof(value));
        }

        if (mode != SeparatorOverrideMode.Explicit
            && value is not null) {
            throw new ArgumentException(
                "Only an Explicit separator override can carry a value.",
                nameof(value));
        }

        Mode = mode;
        Value = value;
    }

    public SeparatorOverrideMode Mode { get; }

    public string? Value { get; }
}
