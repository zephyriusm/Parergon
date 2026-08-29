namespace Watermark.App.Models.Templates;

/// <summary>
/// The background rendering mode exposed by the template and Inspector.
/// </summary>
public enum BackgroundMode {
    White,
    Blurry,
    Black,
}

/// <summary>
/// Template-persisted background settings. Blur is kept as the logical
/// Inspector value (0..100), rather than a renderer pixel radius.
/// </summary>
public sealed record TemplateBackgroundSettings {
    public BackgroundMode Mode { get; init; } = BackgroundMode.White;

    public int Blur { get; init; } = 50;
}

/// <summary>
/// A normalized 0..1 rendering intensity. The Inspector exposes the same
/// value as a 0..100 number, but conversion happens at the editing boundary.
/// </summary>
public readonly record struct NormalizedIntensity {
    public NormalizedIntensity(decimal value) {
        if (value < 0m || value > 1m) {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Normalized intensity must be between 0 and 1.");
        }

        Value = value;
    }

    public decimal Value { get; }

    public decimal Percent => Value * 100m;

    public static NormalizedIntensity Zero => new(0m);

    public static NormalizedIntensity FromPercent(decimal percent) {
        if (percent < 0m || percent > 100m) {
            throw new ArgumentOutOfRangeException(
                nameof(percent),
                percent,
                "Intensity percentage must be between 0 and 100.");
        }

        return new NormalizedIntensity(percent / 100m);
    }
}

/// <summary>
/// Effective background settings after template defaults and sparse runtime
/// overrides have been resolved. Shadow remains an application-level render
/// setting while Mode and Blur are the template-visible Background values.
/// </summary>
public sealed record BackgroundSettings {
    public BackgroundMode Mode { get; init; } = BackgroundMode.White;

    public NormalizedIntensity Blur { get; init; } = NormalizedIntensity.FromPercent(50m);

    public NormalizedIntensity Shadow { get; init; } = NormalizedIntensity.FromPercent(10m);
}
