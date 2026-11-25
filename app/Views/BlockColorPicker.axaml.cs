using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace Parergon.App.Views;

/// <summary>A reusable swatch and HEX picker; published colors use the existing ARGB convention.</summary>
public partial class BlockColorPicker : UserControl
{
    private const string AutoContrastTag = "";

    private static readonly IReadOnlyList<string> DefaultColors = Array.AsReadOnly(new[]
    {
        "#FFFFFF", "#D9E3F0", "#697689", "#111111", "#555555", "#F47373", "#FF8A65", "#DCE775", "#37D67A",
        "#2CCCE4", "#BA68C8", "#00000000",
    });

    // 启用自动对比色时第 1 格为“自动”色块，移除定位相近的 #555555 以维持 6×2 网格，保留透明色块。
    private static readonly IReadOnlyList<string> AutoContrastPresetColors = Array.AsReadOnly(new[]
    {
        "#FFFFFF", "#D9E3F0", "#697689", "#111111", "#F47373", "#FF8A65", "#DCE775", "#37D67A",
        "#2CCCE4", "#BA68C8", "#00000000",
    });

    public static readonly StyledProperty<string> ColorTextProperty =
        AvaloniaProperty.Register<BlockColorPicker, string>(
            nameof(ColorText), "#FF111111", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<string>> PresetColorsProperty =
        AvaloniaProperty.Register<BlockColorPicker, IReadOnlyList<string>>(
            nameof(PresetColors), DefaultColors);

    public static readonly StyledProperty<bool> AllowsAutoContrastProperty =
        AvaloniaProperty.Register<BlockColorPicker, bool>(nameof(AllowsAutoContrast));

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<BlockColorPicker, bool>(nameof(IsReadOnly));

    private readonly Border      _panel;
    private readonly Border      _preview;
    private readonly Border      _previewBadge;
    private readonly TextBlock   _label;
    private readonly TextBox     _input;
    private readonly UniformGrid _presets;
    private          bool        _updatingInput;
    private          bool        _publishingColor;
    private          bool        _hasDraft;
    private          long        _bindingGeneration;
    private          long        _popupGeneration;

    public BlockColorPicker()
    {
        InitializeComponent();
        _panel = (Border)ColorFlyout.Content!;
        _preview = _panel.GetLogicalDescendants().OfType<Border>()
            .Single(control => control.Name == "ColorPreviewFill");
        _previewBadge = _panel.GetLogicalDescendants().OfType<Border>()
            .Single(control => control.Name == "ColorPreviewBadge");
        _label = _panel.GetLogicalDescendants().OfType<TextBlock>()
            .Single(control => control.Name == "ColorPreviewLabel");
        _input = _panel.GetLogicalDescendants().OfType<TextBox>().Single(control => control.Name == "ColorHexInput");
        _presets = _panel.GetLogicalDescendants().OfType<UniformGrid>()
            .Single(control => control.Name == "ColorPresetGrid");
        _input.PropertyChanged += OnHexChanged;
        PropertyChanged        += OnPickerChanged;
        AttachedToVisualTree   += (_, _) => UpdatePreview();
        ResourcesChanged       += (_, _) => UpdatePreview();
        DataContextChanged += (_, _) =>
        {
            _bindingGeneration++;
            CloseAndRestore();
        };
        DetachedFromVisualTree += (_, _) => CloseAndRestore();
        ColorFlyout.Opening += (_, _) =>
        {
            _popupGeneration = _bindingGeneration;
            RestoreDraft();
        };
        ColorFlyout.Opened += (_, _) =>
        {
            if (!CanEdit)
            {
                CloseAndRestore();
            }
        };
        ColorFlyout.Closed += (_, _) => RestoreDraft();
        BuildPresets();
        RestoreDraft();
    }

    public string ColorText
    {
        get => GetValue(ColorTextProperty);
        set => SetValue(ColorTextProperty, value);
    }

    public IReadOnlyList<string> PresetColors
    {
        get => GetValue(PresetColorsProperty);
        set => SetValue(PresetColorsProperty, value);
    }

    public bool AllowsAutoContrast
    {
        get => GetValue(AllowsAutoContrastProperty);
        set => SetValue(AllowsAutoContrastProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool IsAutoContrast => AllowsAutoContrast && string.IsNullOrWhiteSpace(ColorText);

    public Flyout  ColorFlyout => (Flyout)ColorPickerButton.Flyout!;
    public TextBox HexInput    => _input;

    public Color PreviewColor
    {
        get;
        private set;
    }

    public bool HasDraftError
    {
        get;
        private set;
    }

    public string DraftText
    {
        get => _input.Text ?? "";
        set => _input.SetCurrentValue(TextBox.TextProperty, value ?? "");
    }

    private bool CanEdit    => IsEffectivelyEnabled && !IsReadOnly;
    private bool CanPublish => CanEdit && ColorFlyout.IsOpen && _popupGeneration == _bindingGeneration;

    public bool CommitDraft()
    {
        if (!CanPublish)
        {
            RestoreDraft();
            return false;
        }

        if (!_hasDraft)
        {
            return false;
        }

        if (AllowsAutoContrast && string.IsNullOrWhiteSpace(DraftText))
        {
            PublishAuto();
            RestoreDraft();
            return true;
        }

        if (!TryColor(DraftText, out var color))
        {
            RestoreDraft();
            SetDraftError(true);
            return false;
        }

        Publish(color);
        RestoreDraft();
        return true;
    }

    private void OnPickerChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ColorTextProperty)
        {
            if (_publishingColor)
            {
                UpdatePreview();
            }
            else
            {
                RestoreDraft();
            }
        }
        else if (e.Property == PresetColorsProperty)
        {
            BuildPresets();
        }
        else if (e.Property == AllowsAutoContrastProperty)
        {
            BuildPresets();
            RestoreDraft();
        }

        if (e.Property == IsReadOnlyProperty || e.Property == IsEnabledProperty ||
            e.Property == IsEffectivelyEnabledProperty)
        {
            ColorPickerButton.IsEnabled = !IsReadOnly;
            _panel.IsEnabled            = CanEdit;
            if (!CanEdit)
            {
                CloseAndRestore();
            }
        }
    }

    private void OnHexChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput || !CanPublish)
        {
            return;
        }

        _hasDraft = true;
        if (AllowsAutoContrast && string.IsNullOrWhiteSpace(DraftText))
        {
            // 允许用户先清空再键入新色值，待回车或失焦时再提交回退自动对比色。
            SetDraftError(false);
            return;
        }

        if (TryColor(DraftText, out var color))
        {
            SetDraftError(false);
            Publish(color);
        }
        else
        {
            SetDraftError(true);
        }
    }

    private void OnHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitDraft();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseAndRestore();
            e.Handled = true;
        }
    }

    private void OnHexLostFocus(object? sender, RoutedEventArgs e) => CommitDraft();

    private void Publish(Color color) => PublishColorText(Argb(color));

    private void PublishAuto() => PublishColorText(AutoContrastTag);

    private void PublishColorText(string value)
    {
        if (!CanPublish)
        {
            return;
        }

        _publishingColor = true;
        try
        {
            SetCurrentValue(ColorTextProperty, value);
        }
        finally
        {
            _publishingColor = false;
        }

        UpdatePreview();
    }

    private void RestoreDraft()
    {
        _updatingInput = true;
        try
        {
            DraftText = IsAutoContrast
                ? ""
                : TryColor(ColorText, out var color)
                    ? DisplayHex(color)
                    : ColorText ?? "";
        }
        finally
        {
            _updatingInput = false;
        }

        _hasDraft = false;
        SetDraftError(false);
        UpdatePreview();
    }

    private void CloseAndRestore()
    {
        ColorFlyout.Hide();
        RestoreDraft();
    }

    private void SetDraftError(bool error)
    {
        HasDraftError = error;
        _input.Classes.Set("invalid", error);
    }

    private void UpdatePreview()
    {
        var autoTooltip = ResolveResource("StudioType_AutoContrastForeground", "Automatic contrast");
        foreach (var autoSwatch in _presets.Children.OfType<Button>().Where(button => Equals(button.Tag, AutoContrastTag)))
        {
            AutomationProperties.SetName(autoSwatch, autoTooltip);
            ToolTip.SetTip(autoSwatch, autoTooltip);
        }

        string? canonical;
        if (IsAutoContrast)
        {
            PreviewColor = Colors.Transparent;
            var autoBrush = (IBrush)Resources["BlockColorAutoContrastBrush"]!;
            ColorTriggerFill.Background = autoBrush;
            _preview.Background         = autoBrush;
            _previewBadge.Classes.Set("auto-contrast", true);
            _label.Text             = ResolveResource("Gallery_FieldAutomatic", "Automatic");
            _label.Foreground       = ResolveResource<IBrush>("Brush.Text.Primary", Brushes.Black);
            _input.PlaceholderText  = ResolveResource("Studio_AutoPlaceholder", "Automatic");
            ToolTip.SetTip(ColorPickerButton, autoTooltip);
            canonical = AutoContrastTag;
        }
        else
        {
            var valid = TryColor(ColorText, out var color);
            PreviewColor = valid ? color : Colors.Transparent;
            var brush = new SolidColorBrush(PreviewColor);
            ColorTriggerFill.Background = brush;
            _preview.Background         = brush;
            _previewBadge.Classes.Set("auto-contrast", false);
            _label.Text            = valid ? DisplayHex(color) : ColorText ?? "";
            _label.Foreground      = ContrastText(PreviewColor);
            _input.PlaceholderText = "#RRGGBB";
            ToolTip.SetTip(ColorPickerButton, _label.Text);
            canonical = valid ? Argb(color) : null;
        }

        foreach (var swatch in _presets.Children.OfType<Button>())
        {
            swatch.Classes.Set("selected", Equals(swatch.Tag, canonical));
        }
    }

    private void BuildPresets()
    {
        _presets.Children.Clear();
        if (AllowsAutoContrast)
        {
            _presets.Children.Add(BuildAutoSwatch());
        }

        var colors = AllowsAutoContrast && (PresetColors is null || ReferenceEquals(PresetColors, DefaultColors))
            ? AutoContrastPresetColors
            : PresetColors ?? DefaultColors;
        foreach (var value in colors)
        {
            if (!TryColor(value, out var color))
            {
                continue;
            }

            var swatch = new Button
            {
                Name    = "ColorSwatch" + _presets.Children.Count,
                Tag     = Argb(color),
                Classes = { "block-color-swatch" },
                Content = new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(2),
                    Background = (IBrush)Resources["BlockColorCheckerBrush"]!,
                    Child = new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(2) },
                },
            };
            AutomationProperties.SetName(swatch, DisplayHex(color));
            ToolTip.SetTip(swatch, DisplayHex(color));
            swatch.Click += (_, _) =>
            {
                if (!CanPublish)
                {
                    return;
                }

                Publish(color);
                RestoreDraft();
            };
            _presets.Children.Add(swatch);
        }

        UpdatePreview();
    }

    private Button BuildAutoSwatch()
    {
        var label = ResolveResource("StudioType_AutoContrastForeground", "Automatic contrast");
        var swatch = new Button
        {
            Name    = "ColorSwatchAuto",
            Tag     = AutoContrastTag,
            Classes = { "block-color-swatch", "auto-contrast" },
            Content = new Border
            {
                Width        = 20,
                Height       = 20,
                CornerRadius = new CornerRadius(2),
                ClipToBounds = true,
                Background   = (IBrush)Resources["BlockColorAutoContrastBrush"]!,
            },
        };
        AutomationProperties.SetName(swatch, label);
        ToolTip.SetTip(swatch, label);
        swatch.Click += (_, _) =>
        {
            if (!CanPublish)
            {
                return;
            }

            PublishAuto();
            RestoreDraft();
        };
        return swatch;
    }

    private T ResolveResource<T>(string key, T fallback)
    {
        if (this.TryFindResource(key, ActualThemeVariant, out var local) && local is T localValue)
        {
            return localValue;
        }

        if (Application.Current?.TryFindResource(key, ActualThemeVariant, out var app) == true &&
            app is T appValue)
        {
            return appValue;
        }

        return fallback;
    }

    private static bool TryColor(string? text, out Color color)
    {
        color = default;
        var value = text?.Trim();
        if (value is null || value.Length is not (4 or 7 or 9) || value[0] != '#'
            || !uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                out var number))
        {
            return false;
        }

        color = value.Length switch
        {
            4 => Color.FromRgb((byte)(((number >> 8) & 15) * 17), (byte)(((number >> 4) & 15) * 17),
                (byte)((number & 15) * 17)),
            7 => Color.FromRgb((byte)(number >> 16), (byte)(number >> 8), (byte)number),
            _ => Color.FromArgb((byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number),
        };
        return true;
    }

    private static string Argb(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string DisplayHex(Color color) =>
        color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : Argb(color);

    private static IBrush ContrastText(Color color)
    {
        var alpha = color.A / 255d;

        double Linear(byte channel)
        {
            var value = (channel * alpha + 240 * (1 - alpha)) / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }

        var luminance = .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        return luminance > .179 ? Brushes.Black : Brushes.White;
    }
}
