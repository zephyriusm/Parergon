using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Parergon.App.Models.Templates;

namespace Parergon.App.Converters;

public sealed class ArgbColorToBrushConverter : IValueConverter
{
    public object? Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        return value is ArgbColor color
            ? new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue))
            : Brushes.Transparent;
    }

    public object? ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        return AvaloniaProperty.UnsetValue;
    }
}
