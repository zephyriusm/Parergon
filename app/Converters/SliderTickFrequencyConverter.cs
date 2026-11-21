using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Parergon.App.Converters;

/// <summary>
/// Keeps visual tick marks readable without changing the Slider's snap step.
/// </summary>
public sealed class SliderTickFrequencyConverter : IMultiValueConverter
{
    public object Convert(
        IList<object?> values,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        if (values.Count != 3
            || values[0] is not double minimum
            || values[1] is not double maximum
            || values[2] is not double step
            || !double.IsFinite(minimum)
            || !double.IsFinite(maximum)
            || !double.IsFinite(step)
            || maximum <= minimum
            || step <= 0d)
        {
            return AvaloniaProperty.UnsetValue;
        }

        return Math.Max(1d, Math.Ceiling((maximum - minimum) / (10d * step))) * step;
    }
}
