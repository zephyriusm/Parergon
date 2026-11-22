using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>
/// Logo 着色一体控件：非单色显示模式名，单色模式内嵌左色块与直显可编辑 HEX，右侧提供模式切换下拉。
/// </summary>
public partial class LogoTintEditor : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<StudioPropertyOption>?> OptionsProperty =
        AvaloniaProperty.Register<LogoTintEditor, IReadOnlyList<StudioPropertyOption>?>(nameof(Options));

    public static readonly StyledProperty<StudioPropertyOption?> SelectedOptionProperty =
        AvaloniaProperty.Register<LogoTintEditor, StudioPropertyOption?>(nameof(SelectedOption),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> ColorTextProperty =
        AvaloniaProperty.Register<LogoTintEditor, string>(nameof(ColorText), "#FF000000",
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> SolidValueProperty =
        AvaloniaProperty.Register<LogoTintEditor, string>(nameof(SolidValue), "solid");

    private readonly ListBox _modeList;
    private          bool    _syncingColor;
    private          bool    _updatingMode;
    private          long    _bindingGeneration;
    private          long    _modeGeneration;

    private Flyout ModeFlyout => (Flyout)LogoTintModeButton.Flyout!;

    public LogoTintEditor()
    {
        InitializeComponent();
        _modeList                   =  (ListBox)ModeFlyout.Content!;
        _modeList.SelectionChanged  += OnModeSelectionChanged;
        _modeList.ContainerPrepared += OnModeContainerPrepared;
        ModeFlyout.Opening += (_, _) =>
        {
            _modeGeneration = _bindingGeneration;
            if (LogoTintShell.Bounds.Width > 0)
            {
                var width = Math.Max(88, Math.Round(LogoTintShell.Bounds.Width) - 10);
                _modeList.Width    = width;
                _modeList.MinWidth = width;
            }

            ClearModeSelection();
            UpdateModeContainers();
        };
        ModeFlyout.Closed += (_, _) => ClearModeSelection();
        LogoTintColorPicker.PropertyChanged += (_, e) =>
        {
            if (e.Property == BlockColorPicker.ColorTextProperty && !_syncingColor)
            {
                SetCurrentValue(ColorTextProperty, LogoTintColorPicker.ColorText);
            }
        };
        PropertyChanged += OnEditorPropertyChanged;
        DataContextChanged += (_, _) =>
        {
            _bindingGeneration++;
            ModeFlyout.Hide();
            SyncMode();
            SyncColor();
        };
        DetachedFromVisualTree += (_, _) => ModeFlyout.Hide();
        SyncMode();
        SyncColor();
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

    public TextBox HexInput => LogoTintHexInput;

    private bool IsSolidMode => string.Equals(SelectedOption?.Value, SolidValue, StringComparison.Ordinal);

    public bool CommitHex()
    {
        if (!IsEffectivelyEnabled || !IsSolidMode)
        {
            SyncColor();
            return false;
        }

        var text = (LogoTintHexInput.Text ?? "").Trim().TrimStart('#');
        if (string.Equals(text, ColorField.Shorten(ColorText), StringComparison.OrdinalIgnoreCase))
        {
            SyncColor();
            return true;
        }

        if (!ColorField.TryNormalize(text, out var argb))
        {
            SyncColor();
            LogoTintShell.Classes.Set("invalid", true);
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
            _modeList.ItemsSource = Options;
            SyncMode();
        }
        else if (e.Property == SelectedOptionProperty || e.Property == SolidValueProperty)
        {
            SyncMode();
        }
        else if (e.Property == ColorTextProperty)
        {
            SyncColor();
        }
        else if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) &&
                 !IsEffectivelyEnabled)
        {
            ModeFlyout.Hide();
            SyncColor();
        }
    }

    private void SyncMode()
    {
        var solid = IsSolidMode;
        LogoTintColorPicker.IsVisible = solid;
        LogoTintHexRow.IsVisible      = solid;
        LogoTintModeLabel.IsVisible   = !solid;
        LogoTintModeLabel.Text        = SelectedOption?.Label ?? "";
        if (!solid)
        {
            LogoTintShell.Classes.Set("invalid", false);
        }

        if (ModeFlyout.IsOpen)
        {
            UpdateModeContainers();
        }
    }

    private void SyncColor()
    {
        _syncingColor = true;
        try
        {
            LogoTintColorPicker.ColorText = ColorField.TryNormalize(ColorText, out var argb) ? argb : "#FF000000";
            LogoTintHexInput.SetCurrentValue(TextBox.TextProperty, ColorField.Shorten(ColorText));
        }
        finally
        {
            _syncingColor = false;
        }

        LogoTintShell.Classes.Set("invalid", false);
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(LogoTintShell).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source && source.GetSelfAndVisualAncestors()
                .TakeWhile(visual => !ReferenceEquals(visual, LogoTintShell))
                .Any(visual => visual is Button or TextBox))
        {
            return;
        }

        if (IsSolidMode)
        {
            LogoTintHexInput.Focus();
            LogoTintHexInput.SelectAll();
        }
        else
        {
            ModeFlyout.ShowAt(LogoTintModeButton);
        }

        e.Handled = true;
    }

    private void OnHexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            ModeFlyout.ShowAt(LogoTintModeButton);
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

    private void OnModeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingMode || !ModeFlyout.IsOpen || _modeGeneration != _bindingGeneration
            || _modeList.SelectedItem is not StudioPropertyOption option)
        {
            return;
        }

        SetCurrentValue(SelectedOptionProperty, option);
        ModeFlyout.Hide();
    }

    private void OnModeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ModeFlyout.Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _modeList.SelectedItem is StudioPropertyOption option)
        {
            SetCurrentValue(SelectedOptionProperty, option);
            ModeFlyout.Hide();
            e.Handled = true;
        }
    }

    private void ClearModeSelection()
    {
        _updatingMode = true;
        try
        {
            _modeList.SelectedItem = null;
        }
        finally
        {
            _updatingMode = false;
        }
    }

    private void OnModeContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        e.Container.Classes.Set("current", IsCurrentMode(e.Container.DataContext as StudioPropertyOption));

    private void UpdateModeContainers()
    {
        for (var i = 0; i < _modeList.ItemCount; i++)
        {
            if (_modeList.ContainerFromIndex(i) is { } container)
            {
                container.Classes.Set("current", IsCurrentMode(_modeList.Items[i] as StudioPropertyOption));
            }
        }
    }

    private bool IsCurrentMode(StudioPropertyOption? option) =>
        option is not null && SelectedOption is not null
                           && string.Equals(option.Value, SelectedOption.Value, StringComparison.Ordinal);
}
