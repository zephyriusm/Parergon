namespace Watermark.App.Models.Logos;

/// <summary>
/// Stable logical identity for the two Inspector Logo slots. The value is
/// intentionally independent from InfoBar array order and layout order.
/// </summary>
public readonly record struct LogoSlot {
    public LogoSlot(int value) {
        if (value <= 0) {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Logo slot must be positive.");
        }

        Value = value;
    }

    public int Value { get; }

    public bool IsSupported => Value is 1 or 2;

    public static LogoSlot Logo1 => new(1);

    public static LogoSlot Logo2 => new(2);

    public override string ToString() => $"Logo {Value}";
}
