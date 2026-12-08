using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Controls;

/// <summary>
/// A colour as one field: a swatch that opens the palette and the value beside it, typed without “#”.
/// <see cref="ColorText"/> is #AARRGGBB, or empty while the colour is chosen automatically; a typed value is
/// taken on Enter or on leaving the box, Escape puts the current one back, and anything that is not a colour
/// is refused without changing it.
/// </summary>
public partial class ColorField : UserControl
{
    public static readonly StyledProperty<string> ColorTextProperty = AvaloniaProperty.Register<ColorField, string>(
        nameof(ColorText), "", defaultBindingMode: BindingMode.TwoWay);

    /// <summary>What the swatch shows while <see cref="ColorText"/> is empty.</summary>
    public static readonly StyledProperty<string> EmptyColorProperty = AvaloniaProperty.Register<ColorField, string>(
        nameof(EmptyColor), "#FF000000");

    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<ColorField, string?>(nameof(PlaceholderText));

    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<ColorField, bool>(nameof(IsCompact));

    public static readonly StyledProperty<bool> AllowsAutoContrastProperty =
        AvaloniaProperty.Register<ColorField, bool>(nameof(AllowsAutoContrast));

    private bool _syncing;

    public ColorField()
    {
        InitializeComponent();
        ColorFieldPicker.PropertyChanged += (_, e) =>
        {
            if (e.Property == BlockColorPicker.ColorTextProperty && !_syncing)
            {
                SetCurrentValue(ColorTextProperty, ColorFieldPicker.ColorText);
            }
        };
        Sync();
        SyncCompact();
    }

    public string ColorText
    {
        get => GetValue(ColorTextProperty);
        set => SetValue(ColorTextProperty, value);
    }

    public string EmptyColor
    {
        get => GetValue(EmptyColorProperty);
        set => SetValue(EmptyColorProperty, value);
    }

    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public bool AllowsAutoContrast
    {
        get => GetValue(AllowsAutoContrastProperty);
        set => SetValue(AllowsAutoContrastProperty, value);
    }

    public TextBox          HexInput    => ColorFieldHex;
    public BlockColorPicker ColorPicker => ColorFieldPicker;
    public Border           Frame       => ColorFieldFrame;

    /// <summary>RGB, RRGGBB or AARRGGBB, with or without “#”, as #AARRGGBB; six digits are opaque.</summary>
    public static bool TryNormalize(string? text, out string argb)
    {
        var hex = (text ?? "").Trim().TrimStart('#').ToUpperInvariant();
        argb = "";
        if (!Regex.IsMatch(hex, "^([0-9A-F]{3}|[0-9A-F]{6}|[0-9A-F]{8})$"))
        {
            return false;
        }

        if (hex.Length == 3)
        {
            hex = string.Concat(hex.Select(digit => new string(digit, 2)));
        }

        argb = "#" + (hex.Length == 6 ? "FF" + hex : hex);
        return true;
    }

    /// <summary>The value as shown in the box: no “#”, and no alpha while the colour is opaque. Empty when it is not a colour.</summary>
    public static string Shorten(string? color)
    {
        if (!TryNormalize(color, out var argb))
        {
            return "";
        }

        return argb.StartsWith("#FF", StringComparison.Ordinal) ? argb[3..] : argb[1..];
    }

    /// <summary>Takes what is typed in the box; false (and the old value back) when it is not a colour.</summary>
    public bool CommitHex()
    {
        var raw  = (ColorFieldHex.Text ?? "").Trim();
        var text = raw.TrimStart('#');
        if (raw.Length == 0 && AllowsAutoContrast)
        {
            // 允许清空前景色框直接回退为自动对比色。
            if (!string.IsNullOrEmpty(ColorText))
            {
                SetCurrentValue(ColorTextProperty, "");
            }

            Sync();
            return true;
        }

        if (raw.Length > 0 && text.Length == 0)
        {
            // 仅输入 "#" 属于不完整色值，拒绝提交并给出错误边框反馈。
            Sync();
            ColorFieldFrame.Classes.Set("invalid", true);
            return false;
        }

        if (string.Equals(text, Shorten(ColorText), StringComparison.OrdinalIgnoreCase))
        {
            Sync();
            return true;
        }

        if (!TryNormalize(text, out var argb))
        {
            Sync();
            ColorFieldFrame.Classes.Set("invalid", true);
            return false;
        }

        SetCurrentValue(ColorTextProperty, argb);
        Sync();
        return true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColorTextProperty || change.Property == EmptyColorProperty ||
            change.Property == AllowsAutoContrastProperty)
        {
            Sync();
        }
        else if (change.Property == PlaceholderTextProperty)
        {
            ColorFieldHex.PlaceholderText = PlaceholderText;
        }
        else if (change.Property == IsCompactProperty)
        {
            SyncCompact();
        }
    }

    private void Sync()
    {
        if (ColorFieldPicker is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            ColorFieldPicker.AllowsAutoContrast = AllowsAutoContrast;
            // 支持自动对比色时保留空值以展示对角自动图标，否则回退占位色。
            ColorFieldPicker.ColorText = TryNormalize(ColorText, out var argb)
                ? argb
                : AllowsAutoContrast
                    ? ""
                    : EmptyColor;
            ColorFieldHex.SetCurrentValue(TextBox.TextProperty, Shorten(ColorText));
            // No “#” before the placeholder of an automatic colour; the box gets a little room instead.
            ColorFieldHash.IsVisible = !IsCompact && ColorFieldHex.Text is { Length: > 0 };
            ColorFieldHex.Margin     = new Thickness(ColorFieldHash.IsVisible ? 0 : 3, 0, 0, 0);
        }
        finally
        {
            _syncing = false;
        }

        ColorFieldFrame.Classes.Set("invalid", false);
    }

    private void SyncCompact()
    {
        Classes.Set("compact", IsCompact);
        if (ColorFieldFrame is null)
        {
            return;
        }

        ColorFieldFrame.Classes.Set("compact", IsCompact);
        ColorFieldHash.IsVisible = !IsCompact && ColorFieldHex.Text is { Length: > 0 };
    }

    private void OnHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHex();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Sync();
            e.Handled = true;
        }
    }

    private void OnHexLostFocus(object? sender, RoutedEventArgs e) => CommitHex();
}
