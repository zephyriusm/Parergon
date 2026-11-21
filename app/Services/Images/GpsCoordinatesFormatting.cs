using System.Globalization;

namespace Parergon.App.Services.Images;

internal static class GpsCoordinatesFormatting
{
    public static string Format(double latitude, double longitude) =>
        Coordinate(latitude, "N", "S") + ", " + Coordinate(longitude, "E", "W");

    private static string Coordinate(double value, string positive, string negative) =>
        Math.Abs(value).ToString("F4", CultureInfo.InvariantCulture) + "° " + (value < 0 ? negative : positive);
}
