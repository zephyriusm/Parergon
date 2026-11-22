using System.Globalization;

namespace Parergon.App.Services.Rendering;

/// <summary>Normalizes the Gallery's point-size input independently of stored font units.</summary>
public static class GalleryFontSizeInputPolicy
{
    public const double Minimum = 5;
    public const double Maximum = 48;

    public static IReadOnlyList<double> Presets
    {
        get;
    } = Array.AsReadOnly<double>([
        Minimum, 5.5, 6, 6.5, 7.5, 8, 9, 10.5, 11, 12, 14, 15, 16, 18, 22, 24, 26, 36, 42, Maximum,
    ]);

    public static double Normalize(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Font size must be finite.");
        }

        // Clamp before conversion so even the largest finite doubles are safe.
        if (value <= Minimum)
        {
            return Minimum;
        }

        if (value >= Maximum)
        {
            return Maximum;
        }

        // Preserve the decimal intent of values such as 11.05 and 6.15,
        // while keeping the representable values on either side distinct.
        var number = decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float,
            CultureInfo.InvariantCulture);
        return (double)NormalizeDecimal(number);
    }

    public static string Format(double value) => Normalize(value).ToString("0.#", CultureInfo.InvariantCulture);

    public static bool TryNormalize(string? text, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            normalized = NormalizeDecimal(number).ToString("0.#", CultureInfo.InvariantCulture);
            return true;
        }

        // Scientific values outside decimal's range may still be finite doubles.
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
        {
            return false;
        }

        normalized = Format(value);
        return true;
    }

    private static decimal NormalizeDecimal(decimal value)
    {
        var minimum = (decimal)Minimum;
        var maximum = (decimal)Maximum;
        if (value <= minimum)
        {
            return minimum;
        }

        if (value >= maximum)
        {
            return maximum;
        }

        return Math.Clamp(decimal.Round(value, 1, MidpointRounding.AwayFromZero), minimum, maximum);
    }
}
