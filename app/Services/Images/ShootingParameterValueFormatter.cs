using System.Globalization;

namespace Parergon.App.Services.Images;

/// <summary>
/// Shared numeric display rules for shooting parameters. Labels and units are
/// added by each presentation; source metadata retains its original precision.
/// </summary>
public static class ShootingParameterValueFormatter
{
    public static string? FormatFocalLength(double? value) => FormatPositiveDouble(value, 0, "0");

    public static string? FormatAperture(double? value) => FormatPositiveDouble(value, 1, "0.0");

    public static string? FormatIso(int? value) => value is > 0
        ? value.Value.ToString(CultureInfo.InvariantCulture)
        : null;

    public static string? FormatShutterSpeed(decimal? seconds)
    {
        if (seconds is not > 0)
        {
            return null;
        }

        var value = seconds.Value;
        if (value < 1m)
        {
            var reciprocal  = 1m / value;
            var denominator = decimal.Round(reciprocal, 0, MidpointRounding.AwayFromZero);
            if (decimal.Abs(reciprocal - denominator) / reciprocal <= 0.005m)
            {
                return denominator == 1m
                    ? "1"
                    : $"1/{denominator.ToString("0", CultureInfo.InvariantCulture)}";
            }
        }

        return value == decimal.Truncate(value)
            ? value.ToString("0", CultureInfo.InvariantCulture)
            : decimal.Round(value, 1, MidpointRounding.AwayFromZero)
                .ToString("0.0", CultureInfo.InvariantCulture);
    }

    private static string? FormatPositiveDouble(double? value, int decimals, string format)
    {
        return value is > 0 && double.IsFinite(value.Value)
            ? Math.Round(value.Value, decimals, MidpointRounding.AwayFromZero)
                .ToString(format, CultureInfo.InvariantCulture)
            : null;
    }
}
