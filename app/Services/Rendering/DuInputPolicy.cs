using System.Globalization;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Studio 与尺寸输入控件共用的 du 数值输入解析、取整与格式化规则：
/// 常规布局尺寸、间距、圆角、留白与厚度统一按整数 du 提交（四舍五入），细线线宽允许最多 1 位小数。
/// </summary>
public static class DuInputPolicy
{
    public static bool TryParseWhole(string? text, out double value, bool allowZero = true, bool allowNegative = false)
    {
        value = 0;
        if (!TryParseRaw(text, out var decimalValue, out var doubleValue))
        {
            return false;
        }

        if (decimalValue is { } number)
        {
            if (!allowNegative && number < 0)
            {
                return false;
            }

            var rounded = decimal.Round(number, 0, MidpointRounding.AwayFromZero);
            if (!allowZero && rounded <= 0)
            {
                return false;
            }

            value = (double)(rounded == 0 ? 0m : rounded);
            return true;
        }

        if (!allowNegative && doubleValue < 0)
        {
            return false;
        }

        var roundedDouble = Math.Round(doubleValue, 0, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(roundedDouble) || (!allowZero && roundedDouble <= 0))
        {
            return false;
        }

        value = roundedDouble == 0 ? 0d : roundedDouble;
        return true;
    }

    public static bool TryNormalizeWhole(
        string? text,
        out string normalized,
        bool allowZero = true,
        bool allowNegative = false)
    {
        if (!TryParseWhole(text, out var value, allowZero, allowNegative))
        {
            normalized = "";
            return false;
        }

        normalized = value.ToString("0", CultureInfo.InvariantCulture);
        return true;
    }

    public static string FormatWhole(double value)
    {
        var rounded = Math.Round(value, 0, MidpointRounding.AwayFromZero);
        return (rounded == 0 ? 0d : rounded).ToString("0", CultureInfo.InvariantCulture);
    }

    public static bool TryParseStroke(string? text, out double value, bool allowZero = true)
    {
        value = 0;
        if (!TryParseRaw(text, out var decimalValue, out var doubleValue))
        {
            return false;
        }

        if (decimalValue is { } number)
        {
            if (number < 0)
            {
                return false;
            }

            var rounded = decimal.Round(number, 1, MidpointRounding.AwayFromZero);
            if (!allowZero && rounded <= 0)
            {
                return false;
            }

            value = (double)(rounded == 0 ? 0m : rounded);
            return true;
        }

        if (doubleValue < 0)
        {
            return false;
        }

        var roundedDouble = Math.Round(doubleValue, 1, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(roundedDouble) || (!allowZero && roundedDouble <= 0))
        {
            return false;
        }

        value = roundedDouble == 0 ? 0d : roundedDouble;
        return true;
    }

    public static bool TryNormalizeStroke(string? text, out string normalized, bool allowZero = true)
    {
        if (!TryParseStroke(text, out var value, allowZero))
        {
            normalized = "";
            return false;
        }

        normalized = value.ToString("0.#", CultureInfo.InvariantCulture);
        return true;
    }

    public static bool TryParsePercentage(string? text, out double value, bool allowZero = true)
    {
        value = 0;
        if (!TryParseRaw(text, out var decimalValue, out var doubleValue))
        {
            return false;
        }

        if (decimalValue is { } number)
        {
            if (number is < 0m or > 100m)
            {
                return false;
            }

            var rounded = decimal.Round(number, 2, MidpointRounding.AwayFromZero);
            if (!allowZero && rounded <= 0m)
            {
                return false;
            }

            value = (double)(rounded == 0m ? 0m : rounded);
            return true;
        }

        if (doubleValue is < 0d or > 100d)
        {
            return false;
        }

        var roundedDouble = Math.Round(doubleValue, 2, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(roundedDouble) || (!allowZero && roundedDouble <= 0d))
        {
            return false;
        }

        value = roundedDouble == 0d ? 0d : roundedDouble;
        return true;
    }

    public static bool TryNormalizePercentage(string? text, out string normalized, bool allowZero = true)
    {
        if (!TryParsePercentage(text, out var value, allowZero))
        {
            normalized = "";
            return false;
        }

        normalized = value.ToString("0.##", CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// 将预览布局中读取到的实际 du 尺寸格式化为适合自动回填“固定”模式的整数字符串；
    /// 对折叠或尚未渲染的非正数值返回 null，以便交给输入兜底态处理。
    /// </summary>
    public static string? TryFormatMeasuredWhole(double? measuredDu, bool allowZero = true)
    {
        _ = allowZero;
        if (measuredDu is not { } raw || !double.IsFinite(raw) || raw <= 0)
        {
            return null;
        }

        var rounded = Math.Max(1L, (long)Math.Round(raw, 0, MidpointRounding.AwayFromZero));
        return rounded.ToString("0", CultureInfo.InvariantCulture);
    }

    private static bool TryParseRaw(string? text, out decimal? decimalValue, out double doubleValue)
    {
        decimalValue = null;
        doubleValue  = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        // 优先使用 decimal 解析十进制小数，确保如 12.5 按十进制书写直觉 AwayFromZero 进位。
        if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDecimal))
        {
            decimalValue = parsedDecimal;
            return true;
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDouble) &&
            double.IsFinite(parsedDouble))
        {
            doubleValue = parsedDouble;
            return true;
        }

        return false;
    }
}
