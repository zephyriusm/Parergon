using System.Globalization;
using System.Text.RegularExpressions;

namespace Parergon.App.Services.Images;

public static partial class GpsCoordinatesFormatting
{
    public static string Format(double latitude, double longitude) =>
        Coordinate(latitude, "N", "S") + ", " + Coordinate(longitude, "E", "W");

    /// <summary>
    /// 解析常见十进制度 GPS 坐标字符串（支持 "30.5728, 104.0668"、"30.5728° N, 104.0668° E"、中文逗号及正负号），
    /// 空白字符串视为清空（返回 true 且经纬度均为 null）。
    /// </summary>
    public static bool TryParse(string? text, out double? latitude, out double? longitude)
    {
        latitude  = null;
        longitude = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var normalized = text.Trim().Replace('，', ',').Replace(';', ',').Replace('；', ',');
        var parts = normalized.Contains(',')
            ? normalized.Split(',', StringSplitOptions.TrimEntries)
            : normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        if (!TryParsePart(parts[0], out var firstVal, out var firstDir)
            || !TryParsePart(parts[1], out var secondVal, out var secondDir))
        {
            return false;
        }

        // 若两个分量各自带有明确方向，仅允许一个属于南北纬、另一个属于东西经。
        if (firstDir is not null && secondDir is not null)
        {
            var firstIsLat  = firstDir is 'N' or 'S';
            var secondIsLat = secondDir is 'N' or 'S';
            if (firstIsLat == secondIsLat)
            {
                return false;
            }

            if (!firstIsLat)
            {
                (firstVal, secondVal) = (secondVal, firstVal);
            }
        }
        else if (firstDir is 'E' or 'W' || secondDir is 'N' or 'S')
        {
            (firstVal, secondVal) = (secondVal, firstVal);
        }

        if (!double.IsFinite(firstVal) || !double.IsFinite(secondVal)
            || firstVal is < -90d or > 90d || secondVal is < -180d or > 180d)
        {
            return false;
        }

        latitude  = firstVal;
        longitude = secondVal;
        return true;
    }

    private static bool TryParsePart(string part, out double value, out char? direction)
    {
        value     = 0d;
        direction = null;
        if (string.IsNullOrWhiteSpace(part))
        {
            return false;
        }

        var match = CoordinatePartRegex().Match(part.Trim());
        if (!match.Success)
        {
            return false;
        }

        var prefixDir = match.Groups["prefixDir"].Value;
        var suffixDir = match.Groups["suffixDir"].Value;
        if (prefixDir.Length > 0 && suffixDir.Length > 0)
        {
            return false;
        }

        var dirText = prefixDir.Length > 0 ? prefixDir : suffixDir;
        if (dirText.Length == 1)
        {
            direction = char.ToUpperInvariant(dirText[0]);
        }

        if (!double.TryParse(match.Groups["num"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw)
            || !double.IsFinite(raw))
        {
            return false;
        }

        if (direction is not null && raw < 0d)
        {
            return false;
        }

        value = direction is 'S' or 'W' ? -raw : raw;
        return true;
    }

    [GeneratedRegex(@"^(?:(?<prefixDir>[NSEWnsew])\s*)?(?<num>[+-]?(?:\d+\.?\d*|\.\d+))\s*°?(?:\s*(?<suffixDir>[NSEWnsew]))?$")]
    private static partial Regex CoordinatePartRegex();

    private static string Coordinate(double value, string positive, string negative) =>
        Math.Abs(value).ToString("F4", CultureInfo.InvariantCulture) + "° " + (value < 0 ? negative : positive);
}
