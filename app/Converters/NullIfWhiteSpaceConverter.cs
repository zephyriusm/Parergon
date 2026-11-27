using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Parergon.App.Converters;

/// <summary>将空或空白字符串转为 null，防止 Avalonia ToolTip 弹出无文本的空白气泡。</summary>
public sealed class NullIfWhiteSpaceConverter : IValueConverter
{
    public static NullIfWhiteSpaceConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string text && string.IsNullOrWhiteSpace(text) ? null : value;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return AvaloniaProperty.UnsetValue;
    }
}
