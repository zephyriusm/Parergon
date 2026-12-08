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
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;

namespace Parergon.App.Views.Controls;

/// <summary>A reusable swatch and HEX picker; published colors use the existing ARGB convention.</summary>
public partial class BlockColorPicker : UserControl
{
    private const string AutoContrastTag = "";

    // 摄影装裱高质感 12 色预设：首行 6 级中性色阶（含纯白与暖纸白 #F6F5F1），次行 5 个克制胶片点缀色 + 透明。
    private static readonly IReadOnlyList<string> DefaultColors = Array.AsReadOnly(new[]
    {
        "#FFFFFF", "#F6F5F1", "#D4D4D8", "#71717A", "#3F3F46", "#18181B",
        "#C83E37", "#C98A4B", "#4A7C59", "#3B6E8C", "#8B7355", "#00000000",
    });

    public static readonly StyledProperty<string> ColorTextProperty =
        AvaloniaProperty.Register<BlockColorPicker, string>(
            nameof(ColorText), "#FF18181B", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<string>> PresetColorsProperty =
        AvaloniaProperty.Register<BlockColorPicker, IReadOnlyList<string>>(
            nameof(PresetColors), DefaultColors);

    public static readonly StyledProperty<bool> AllowsAutoContrastProperty =
        AvaloniaProperty.Register<BlockColorPicker, bool>(nameof(AllowsAutoContrast));

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<BlockColorPicker, bool>(nameof(IsReadOnly));

    private readonly Border      _panel;
    private readonly Border      _preview;
    private readonly Border      _previewAlphaBadge;
    private readonly TextBlock   _previewAlphaLabel;
    private readonly Grid        _autoPreview;
    private readonly TextBlock   _autoPreviewHint;
    private readonly TextBlock   _label;
    private readonly Button      _autoButton;
    private readonly TextBlock   _autoLabel;
    private readonly PathIcon    _autoCheck;
    private readonly Border      _inputWell;
    private readonly TextBox     _input;
    private readonly TextBox     _alphaInput;
    private readonly UniformGrid _presets;
    private          string      _autoContrastLabel = "Automatic contrast";
    private          bool        _updatingInput;
    private          bool        _publishingColor;
    private          bool        _hasDraft;
    private          bool        _hasAlphaDraft;
    private          long        _bindingGeneration;
    private          long        _popupGeneration;

    public BlockColorPicker()
    {
        InitializeComponent();
        _panel = (Border)ColorFlyout.Content!;
        _preview = _panel.GetLogicalDescendants().OfType<Border>()
            .Single(control => control.Name == "ColorPreviewFill");
        _previewAlphaBadge = _panel.GetLogicalDescendants().OfType<Border>()
            .Single(control => control.Name == "ColorPreviewAlphaBadge");
        _previewAlphaLabel = _panel.GetLogicalDescendants().OfType<TextBlock>()
            .Single(control => control.Name == "ColorPreviewAlphaLabel");
        _autoPreview = _panel.GetLogicalDescendants().OfType<Grid>()
            .Single(control => control.Name == "ColorAutoPreview");
        _autoPreviewHint = _panel.GetLogicalDescendants().OfType<TextBlock>()
            .Single(control => control.Name == "ColorAutoPreviewHint");
        _label = _panel.GetLogicalDescendants().OfType<TextBlock>()
            .Single(control => control.Name == "ColorPreviewLabel");
        _autoButton = _panel.GetLogicalDescendants().OfType<Button>()
            .Single(control => control.Name == "ColorAutoContrastButton");
        _autoLabel = _panel.GetLogicalDescendants().OfType<TextBlock>()
            .Single(control => control.Name == "ColorAutoContrastLabel");
        _autoCheck = _panel.GetLogicalDescendants().OfType<PathIcon>()
            .Single(control => control.Name == "ColorAutoContrastCheck");
        _inputWell = _panel.GetLogicalDescendants().OfType<Border>()
            .Single(control => control.Name == "ColorInputWell");
        _input = _panel.GetLogicalDescendants().OfType<TextBox>().Single(control => control.Name == "ColorHexInput");
        _alphaInput = _panel.GetLogicalDescendants().OfType<TextBox>()
            .Single(control => control.Name == "ColorAlphaInput");
        _presets = _panel.GetLogicalDescendants().OfType<UniformGrid>()
            .Single(control => control.Name == "ColorPresetGrid");
        _input.PropertyChanged      += OnHexChanged;
        _alphaInput.PropertyChanged += OnAlphaChanged;
        PropertyChanged             += OnPickerChanged;
        AttachedToVisualTree   += (_, _) => UpdateLocalizedLabels();
        ResourcesChanged       += (_, _) => UpdateLocalizedLabels();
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
        UpdateLocalizedLabels();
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
    public TextBox AlphaInput  => _alphaInput;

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

        if (!TryHexInput(DraftText, CurrentAlphaOrDefault(), out var color, out _))
        {
            RestoreDraft();
            SetDraftError(true);
            return false;
        }

        Publish(color);
        RestoreDraft();
        return true;
    }

    public bool CommitAlphaDraft()
    {
        if (!CanPublish)
        {
            RestoreDraft();
            return false;
        }

        if (!_hasAlphaDraft)
        {
            return false;
        }

        if (!TryAlphaPercent(_alphaInput.Text, out var alpha))
        {
            RestoreDraft();
            SetDraftError(true);
            return false;
        }

        var rgb = TryCurrentRgb(out var current) ? current : Color.FromRgb(24, 24, 27);
        Publish(Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B));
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

        if (TryHexInput(DraftText, CurrentAlphaOrDefault(), out var color, out var explicitAlpha))
        {
            SetDraftError(false);
            if (explicitAlpha)
            {
                _updatingInput = true;
                try
                {
                    _alphaInput.SetCurrentValue(TextBox.TextProperty, FormatAlphaPercent(color.A));
                }
                finally
                {
                    _updatingInput = false;
                }

                _hasAlphaDraft = false;
            }

            Publish(color);
        }
        else
        {
            SetDraftError(true);
        }
    }

    private void OnAlphaChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput || !CanPublish)
        {
            return;
        }

        _hasAlphaDraft = true;
        if (TryAlphaPercent(_alphaInput.Text, out var alpha))
        {
            SetDraftError(false);
            var rgb = TryCurrentRgb(out var current) ? current : Color.FromRgb(24, 24, 27);
            Publish(Color.FromArgb(alpha, rgb.R, rgb.G, rgb.B));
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

    private void OnAlphaKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitAlphaDraft();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseAndRestore();
            e.Handled = true;
        }
    }

    private void OnHexLostFocus(object? sender, RoutedEventArgs e) => CommitDraft();

    private void OnAlphaLostFocus(object? sender, RoutedEventArgs e) => CommitAlphaDraft();

    private void OnAutoContrastClick(object? sender, RoutedEventArgs e)
    {
        if (!CanPublish)
        {
            return;
        }

        PublishAuto();
        RestoreDraft();
    }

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
            if (IsAutoContrast)
            {
                DraftText = "";
                _alphaInput.SetCurrentValue(TextBox.TextProperty, "");
            }
            else if (TryColor(ColorText, out var color))
            {
                DraftText = DisplayRgb6(color);
                _alphaInput.SetCurrentValue(TextBox.TextProperty, FormatAlphaPercent(color.A));
            }
            else
            {
                DraftText = ColorText ?? "";
                _alphaInput.SetCurrentValue(TextBox.TextProperty, "");
            }
        }
        finally
        {
            _updatingInput = false;
        }

        _hasDraft      = false;
        _hasAlphaDraft = false;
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
        _inputWell.Classes.Set("invalid", error);
    }

    private void UpdateLocalizedLabels()
    {
        _autoContrastLabel    = ResolveResource("StudioType_AutoContrastForeground", "Automatic contrast");
        _autoLabel.Text       = _autoContrastLabel;
        _autoPreviewHint.Text = ResolveResource("ColorPicker_AutoContrastHint", "Matches background contrast");
        AutomationProperties.SetName(_autoButton, _autoContrastLabel);
        ToolTip.SetTip(_autoButton, _autoContrastLabel);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        _autoButton.IsVisible = AllowsAutoContrast;
        _autoButton.Classes.Set("selected", IsAutoContrast);
        _autoCheck.IsVisible = IsAutoContrast;

        string? canonical;
        if (IsAutoContrast)
        {
            PreviewColor                   = Colors.Transparent;
            ColorTriggerFill.IsVisible     = false;
            ColorTriggerAutoIcon.IsVisible = true;
            _preview.IsVisible             = false;
            _autoPreview.IsVisible         = true;
            _previewAlphaBadge.IsVisible   = false;
            _input.PlaceholderText         = "RRGGBB";
            ToolTip.SetTip(ColorPickerButton, _autoContrastLabel);
            canonical = null;
        }
        else
        {
            var valid = TryColor(ColorText, out var color);
            PreviewColor                   = valid ? color : Colors.Transparent;
            var brush = new SolidColorBrush(PreviewColor);
            ColorTriggerFill.Background    = brush;
            ColorTriggerFill.IsVisible     = true;
            ColorTriggerAutoIcon.IsVisible = false;
            _preview.Background            = brush;
            _preview.IsVisible             = true;
            _autoPreview.IsVisible         = false;
            var contrast = ContrastText(PreviewColor);
            _label.Text                    = valid ? DisplayRgbHash(color) : ColorText ?? "";
            _label.Foreground              = contrast.Foreground;
            _previewAlphaBadge.IsVisible   = valid && color.A < 255;
            if (_previewAlphaBadge.IsVisible)
            {
                _previewAlphaBadge.Background  = contrast.BadgeBackground;
                _previewAlphaLabel.Foreground  = contrast.Foreground;
                _previewAlphaLabel.Text        = $"{FormatAlphaPercent(color.A)}%";
            }

            _input.PlaceholderText = "RRGGBB";
            ToolTip.SetTip(ColorPickerButton, valid ? DisplayHex(color) : _label.Text);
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
        foreach (var value in PresetColors ?? DefaultColors)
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
                    Width        = 20,
                    Height       = 20,
                    CornerRadius = new CornerRadius(2),
                    ClipToBounds = true,
                    Background   = (IBrush)Resources["BlockColorCheckerBrush"]!,
                    Child        = new Border
                    {
                        Background = new SolidColorBrush(color),
                        Classes    = { "block-color-swatch-fill" },
                    },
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

    private byte CurrentAlphaOrDefault() =>
        !IsAutoContrast && TryColor(ColorText, out var existing)
            ? existing.A
            : TryAlphaPercent(_alphaInput.Text, out var typedAlpha)
                ? typedAlpha
                : (byte)255;

    private bool TryCurrentRgb(out Color color)
    {
        if (!IsAutoContrast && TryColor(ColorText, out color))
        {
            return true;
        }

        color = default;
        return false;
    }

    private static bool TryHexInput(string? text, byte fallbackAlpha, out Color color, out bool explicitAlpha)
    {
        color         = default;
        explicitAlpha = false;
        var raw = text?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        var normalized = raw[0] == '#' ? raw : "#" + raw;
        if (!TryColor(normalized, out var parsed))
        {
            return false;
        }

        if (normalized.Length == 9)
        {
            explicitAlpha = true;
            color         = parsed;
        }
        else
        {
            color = Color.FromArgb(fallbackAlpha, parsed.R, parsed.G, parsed.B);
        }

        return true;
    }

    private static bool TryAlphaPercent(string? text, out byte alpha)
    {
        alpha = 255;
        var raw = text?.Trim().TrimEnd('%').Trim();
        if (string.IsNullOrEmpty(raw) ||
            !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) ||
            percent is < 0 or > 100)
        {
            return false;
        }

        alpha = (byte)Math.Round(percent * 255d / 100d);
        return true;
    }

    private static string FormatAlphaPercent(byte alpha) =>
        ((int)Math.Round(alpha * 100d / 255d)).ToString(CultureInfo.InvariantCulture);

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

    private static string DisplayRgb6(Color color) => $"{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string DisplayRgbHash(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static string DisplayHex(Color color) =>
        color.A == 255 ? DisplayRgbHash(color) : Argb(color);

    private static (IBrush Foreground, IBrush BadgeBackground) ContrastText(Color color)
    {
        var alpha = color.A / 255d;
        byte Blend(byte channel) => (byte)Math.Clamp((int)Math.Round(channel * alpha + 240 * (1d - alpha)), 0, 255);
        var blended  = new ArgbColor(255, Blend(color.R), Blend(color.G), Blend(color.B));
        var selected = PerceptualColor.SelectReadableForeground(blended);
        var isDarkFg = selected == PerceptualColor.DefaultDarkForeground;
        var fgBrush  = new SolidColorBrush(Color.FromArgb(selected.Alpha, selected.Red, selected.Green, selected.Blue));
        var badgeBg  = new SolidColorBrush(isDarkFg ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(38, 255, 255, 255));
        return (fgBrush, badgeBg);
    }
}
