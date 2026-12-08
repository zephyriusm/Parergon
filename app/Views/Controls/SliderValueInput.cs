using System.Globalization;

namespace Parergon.App.Views.Controls;

/// <summary>Numeric draft and whole-value rules shared by inline slider editors.</summary>
public static class SliderValueInput
{
    public static bool IsNumericDraft(string? text)
    {
        if (text is null)
        {
            return false;
        }

        var hasDecimalPoint = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is >= '0' and <= '9')
            {
                continue;
            }

            if (index == 0 && character is '+' or '-')
            {
                continue;
            }

            if (character == '.' && !hasDecimalPoint)
            {
                hasDecimalPoint = true;
                continue;
            }

            return false;
        }

        return true;
    }

    public static bool TryNormalize(string? text, double minimum, double maximum, out double value)
    {
        value = 0d;
        if (!IsNumericDraft(text)
            || !double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var parsedValue)
            || !double.IsFinite(parsedValue)
            || !double.IsFinite(minimum)
            || !double.IsFinite(maximum))
        {
            return false;
        }

        var integerMinimum = Math.Ceiling(minimum);
        var integerMaximum = Math.Floor(maximum);
        if (integerMinimum > integerMaximum)
        {
            return false;
        }

        value = Math.Clamp(Math.Truncate(parsedValue), integerMinimum, integerMaximum);
        return true;
    }
}
