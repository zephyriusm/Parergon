using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 通用“模式 + 颜色”一体化控件：非纯色模式显示选项文本，纯色模式原位内嵌左色块与可编辑 HEX，右侧保留模式切换下拉。
/// </summary>
public partial class ColorModeEditor : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<StudioPropertyOption>?> OptionsProperty =
        AvaloniaProperty.Register<ColorModeEditor, IReadOnlyList<StudioPropertyOption>?>(nameof(Options));

    public static readonly StyledProperty<StudioPropertyOption?> SelectedOptionProperty =
        AvaloniaProperty.Register<ColorModeEditor, StudioPropertyOption?>(nameof(SelectedOption),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> ColorTextProperty =
        AvaloniaProperty.Register<ColorModeEditor, string>(nameof(ColorText), "#FF000000",
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> SolidValueProperty =
        AvaloniaProperty.Register<ColorModeEditor, string>(nameof(SolidValue), "solid");

    /// <summary>当 <see cref="ColorText"/> 为空或无法解析时显示的兜底色。</summary>
    public static readonly StyledProperty<string> EmptyColorProperty =
        AvaloniaProperty.Register<ColorModeEditor, string>(nameof(EmptyColor), "#FF000000");

    /// <summary>模式下拉触发按钮的无障碍名称，用于区分着色、背景等不同字段。</summary>
    public static readonly StyledProperty<string?> ModeAutomationNameProperty =
        AvaloniaProperty.Register<ColorModeEditor, string?>(nameof(ModeAutomationName));

    private readonly CompositeDropdownPopupController<StudioPropertyOption> _popup;
    private          bool                                                   _syncingColor;

    public ColorModeEditor()
    {
        InitializeComponent();
        _popup = new CompositeDropdownPopupController<StudioPropertyOption>(
            ColorModeShell,
            ColorModeButton,
            (Flyout)ColorModeButton.Flyout!,
            ColorModeList,
            IsCurrentMode,
            option => SetCurrentValue(SelectedOptionProperty, option),
            CompositeDropdownWidthMode.AdaptiveMinToShell);

        ColorModePicker.PropertyChanged += (_, e) =>
        {
            if (e.Property == BlockColorPicker.ColorTextProperty && !_syncingColor)
            {
                SetCurrentValue(ColorTextProperty, ColorModePicker.ColorText);
            }
        };
        PropertyChanged += OnEditorPropertyChanged;
        DataContextChanged += (_, _) =>
        {
            _popup.NotifyContextChanged();
            SyncMode();
            SyncColor();
        };
        DetachedFromVisualTree += (_, _) => _popup.Hide();
        SyncMode();
        SyncColor();
        SyncModeAutomationName();
    }

    public IReadOnlyList<StudioPropertyOption>? Options
    {
        get => GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public StudioPropertyOption? SelectedOption
    {
        get => GetValue(SelectedOptionProperty);
        set => SetValue(SelectedOptionProperty, value);
    }

    public string ColorText
    {
        get => GetValue(ColorTextProperty);
        set => SetValue(ColorTextProperty, value);
    }

    public string SolidValue
    {
        get => GetValue(SolidValueProperty);
        set => SetValue(SolidValueProperty, value);
    }

    public string EmptyColor
    {
        get => GetValue(EmptyColorProperty);
        set => SetValue(EmptyColorProperty, value);
    }

    public string? ModeAutomationName
    {
        get => GetValue(ModeAutomationNameProperty);
        set => SetValue(ModeAutomationNameProperty, value);
    }

    public TextBox HexInput => ColorModeHexInput;

    private bool IsSolidMode => string.Equals(SelectedOption?.Value, SolidValue, StringComparison.Ordinal);

    private string EffectiveColor =>
        ColorField.TryNormalize(ColorText, out var argb)
            ? argb
            : ColorField.TryNormalize(EmptyColor, out var fallback)
                ? fallback
                : "#FF000000";

    public bool CommitHex()
    {
        if (!IsEffectivelyEnabled || !IsSolidMode)
        {
            SyncColor();
            return false;
        }

        var effective = EffectiveColor;
        var text      = (ColorModeHexInput.Text ?? "").Trim().TrimStart('#');
        if (string.Equals(text, ColorField.Shorten(effective), StringComparison.OrdinalIgnoreCase))
        {
            SyncColor();
            return true;
        }

        if (!ColorField.TryNormalize(text, out var argb))
        {
            SyncColor();
            ColorModeShell.Classes.Set("invalid", true);
            return false;
        }

        SetCurrentValue(ColorTextProperty, argb);
        SyncColor();
        return true;
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == OptionsProperty)
        {
            _popup.SetItems(Options);
            SyncMode();
        }
        else if (e.Property == SelectedOptionProperty || e.Property == SolidValueProperty)
        {
            SyncMode();
        }
        else if (e.Property == ColorTextProperty || e.Property == EmptyColorProperty)
        {
            SyncColor();
        }
        else if (e.Property == ModeAutomationNameProperty)
        {
            SyncModeAutomationName();
        }
        else if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) &&
                 !IsEffectivelyEnabled)
        {
            _popup.Hide();
            SyncColor();
        }
    }

    private void SyncMode()
    {
        var solid = IsSolidMode;
        ColorModePicker.IsVisible  = solid;
        ColorModeHexRow.IsVisible  = solid;
        ColorModeDivider.IsVisible = solid;
        ColorModeLabel.IsVisible   = !solid;
        ColorModeLabel.Text        = SelectedOption?.Label ?? "";
        if (!solid)
        {
            ColorModeShell.Classes.Set("invalid", false);
        }

        if (_popup.IsOpen)
        {
            _popup.UpdateContainers();
        }
    }

    private void SyncColor()
    {
        var effective = EffectiveColor;
        _syncingColor = true;
        try
        {
            ColorModePicker.ColorText = effective;
            ColorModeHexInput.SetCurrentValue(TextBox.TextProperty, ColorField.Shorten(effective));
        }
        finally
        {
            _syncingColor = false;
        }

        ColorModeShell.Classes.Set("invalid", false);
    }

    private void SyncModeAutomationName()
    {
        if (!string.IsNullOrWhiteSpace(ModeAutomationName))
        {
            AutomationProperties.SetName(ColorModeButton, ModeAutomationName);
        }
        else
        {
            ColorModeButton.ClearValue(AutomationProperties.NameProperty);
        }
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(ColorModeShell).Properties.IsLeftButtonPressed
            || CompositeDropdownPopupController.IsInteractiveDescendant(e.Source, ColorModeShell))
        {
            return;
        }

        if (IsSolidMode)
        {
            ColorModeHexInput.Focus();
            ColorModeHexInput.SelectAll();
        }
        else
        {
            _popup.Show();
        }

        e.Handled = true;
    }

    private void OnHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            _popup.Show();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            CommitHex();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SyncColor();
            e.Handled = true;
        }
    }

    private void OnHexLostFocus(object? sender, RoutedEventArgs e) => CommitHex();

    private void OnModeKeyDown(object? sender, KeyEventArgs e) => _popup.HandleKeyDown(e);

    private bool IsCurrentMode(StudioPropertyOption? option) =>
        option is not null && SelectedOption is not null
                           && string.Equals(option.Value, SelectedOption.Value, StringComparison.Ordinal);
}
