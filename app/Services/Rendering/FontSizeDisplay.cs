using System.Globalization;

namespace Parergon.App.Services.Rendering;

/// <summary>The unit a font size is shown and typed in. A template always stores du.</summary>
public enum FontSizeUnit
{
    Du,
    Pt
}

/// <summary>
/// How a font size is shown and typed, for each unit. The unit is a matter of display only: values
/// are converted to du before they reach a template, an instance or the renderer.
/// </summary>
public static class FontSizeDisplay
{
    /// <summary>
    /// The unit the size boxes use. It is du today; a setting will choose between du and pt later, and
    /// everything that reads a size box goes through this value, so the points rules are kept in place.
    /// </summary>
    public static FontSizeUnit Unit
    {
        get;
        set;
    } = FontSizeUnit.Du;

    public static string Label(FontSizeUnit unit) => unit == FontSizeUnit.Pt ? "pt" : "du";

    public static double Minimum(FontSizeUnit unit) =>
        unit == FontSizeUnit.Pt ? GalleryFontSizeInputPolicy.Minimum : DuFontSizeInputPolicy.Minimum;

    public static double Maximum(FontSizeUnit unit) =>
        unit == FontSizeUnit.Pt ? GalleryFontSizeInputPolicy.Maximum : DuFontSizeInputPolicy.Maximum;

    /// <summary>The sizes offered in the drop-down list.</summary>
    public static IReadOnlyList<string> Presets(FontSizeUnit unit) => unit == FontSizeUnit.Pt
        ? [.. GalleryFontSizeInputPolicy.Presets.Select(GalleryFontSizeInputPolicy.Format)]
        : [.. DuFontSizeInputPolicy.Presets.Select(value => value.ToString(CultureInfo.InvariantCulture))];

    /// <summary>The accepted form of a typed size, or false when the text is not a number.</summary>
    public static bool TryNormalize(FontSizeUnit unit, string? text, out string normalized) => unit == FontSizeUnit.Pt
        ? GalleryFontSizeInputPolicy.TryNormalize(text, out normalized)
        : DuFontSizeInputPolicy.TryNormalize(text, out normalized);

    /// <summary>A computed size as a typed one would be accepted: a whole number of du, or points to one decimal.</summary>
    public static string Format(FontSizeUnit unit, double value) => unit == FontSizeUnit.Pt
        ? GalleryFontSizeInputPolicy.Format(value)
        : DuFontSizeInputPolicy.Format(value);
}

/// <summary>
/// A size typed in du is a whole number: a decimal is rounded to the nearest one, halves away from zero.
/// </summary>
public static class DuFontSizeInputPolicy
{
    public const double Minimum = 1;
    public const double Maximum = 999;

    public static IReadOnlyList<int> Presets
    {
        get;
    } = Array.AsReadOnly(
        [8, 10, 12, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 48, 56, 64, 72, 96]);

    public static int Normalize(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Font size must be finite.");
        }

        if (value <= Minimum)
        {
            return (int)Minimum;
        }

        if (value >= Maximum)
        {
            return (int)Maximum;
        }

        return (int)Math.Round(value, MidpointRounding.AwayFromZero);
    }

    public static string Format(double value) => Normalize(value).ToString(CultureInfo.InvariantCulture);

    public static bool TryNormalize(string? text, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Decimal first, so that 16.5 written in text rounds as written rather than as its binary neighbour.
        if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            var rounded = decimal.Round(Math.Clamp(number, (decimal)Minimum, (decimal)Maximum), 0,
                MidpointRounding.AwayFromZero);
            normalized = rounded.ToString("0", CultureInfo.InvariantCulture);
            return true;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
        {
            return false;
        }

        normalized = Format(value);
        return true;
    }

    /// <summary>
    /// A stored size as the box shows it. A whole number shows as such; a size that is not whole, saved
    /// before sizes were typed in whole du or converted from points, shows to two decimals unchanged.
    /// </summary>
    public static string Display(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
