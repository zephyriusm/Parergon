using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views;

/// <summary>
/// Logo 大小输入与预设下拉控件：支持“自动”档位、预设列表选择，以及 [16, 240] du 自定义数值输入。
/// </summary>
public partial class LogoSizeEditor : UserControl
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<LogoSizeEditor, string>(
        nameof(Text), LogoSizePolicy.AutoToken, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> AutoLabelProperty = AvaloniaProperty.Register<LogoSizeEditor, string>(
        nameof(AutoLabel), "Auto");

    public static readonly RoutedEvent<RoutedEventArgs> ValueCommittedEvent =
        RoutedEvent.Register<LogoSizeEditor, RoutedEventArgs>(
            nameof(ValueCommitted), RoutingStrategies.Bubble);

    private readonly ListBox _presets;
    private          bool    _updatingInput;
    private          bool    _updatingPresets;
    private          bool    _hasDraft;
    private          bool    _committing;
    private          long    _bindingGeneration;
    private          long    _presetGeneration;

    private Flyout PresetFlyout => (Flyout)LogoSizePresetButton.Flyout!;

    public LogoSizeEditor()
    {
        InitializeComponent();
        _presets = (ListBox)PresetFlyout.Content!;
        ApplyAutoLabel();
        _presets.SelectionChanged  += OnPresetSelectionChanged;
        _presets.ContainerPrepared += OnPresetContainerPrepared;
        PresetFlyout.Opening += (_, _) =>
        {
            _presetGeneration = _bindingGeneration;
            if (LogoSizeShell.Bounds.Width > 0)
            {
                var width = Math.Max(88, Math.Round(LogoSizeShell.Bounds.Width) - 10);
                _presets.Width    = width;
                _presets.MinWidth = width;
            }

            ClearPresetSelection();
            UpdatePresetContainers();
        };
        PresetFlyout.Closed           += (_, _) => ClearPresetSelection();
        LogoSizeInput.PropertyChanged += OnInputPropertyChanged;
        PropertyChanged               += OnEditorPropertyChanged;
        DataContextChanged += (_, _) =>
        {
            _bindingGeneration++;
            CancelEdit();
            PresetFlyout.Hide();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            CancelEdit();
            PresetFlyout.Hide();
        };
        RestoreDraft();
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string AutoLabel
    {
        get => GetValue(AutoLabelProperty);
        set => SetValue(AutoLabelProperty, value);
    }

    public string DraftText
    {
        get => LogoSizeInput.Text ?? "";
        set => LogoSizeInput.SetCurrentValue(TextBox.TextProperty, value ?? "");
    }

    public event EventHandler<RoutedEventArgs>? ValueCommitted
    {
        add => AddHandler(ValueCommittedEvent, value);
        remove => RemoveHandler(ValueCommittedEvent, value);
    }

    public bool CommitEdit()
    {
        if (!IsEffectivelyEnabled)
        {
            CancelEdit();
            return false;
        }

        if (!_hasDraft)
        {
            return false;
        }

        if (!LogoSizePolicy.TryNormalize(DraftText, out var normalized, AutoLabel))
        {
            RestoreDraft();
            LogoSizeShell.Classes.Set("invalid", true);
            return false;
        }

        _committing = true;
        try
        {
            SetCurrentValue(TextProperty, normalized);
        }
        finally
        {
            _committing = false;
        }

        RestoreDraft();
        LogoSizeShell.Classes.Set("invalid", false);
        RaiseEvent(new RoutedEventArgs(ValueCommittedEvent));
        return true;
    }

    public void CancelEdit()
    {
        RestoreDraft();
        LogoSizeShell.Classes.Set("invalid", false);
    }

    private string EffectiveAutoLabel() => string.IsNullOrWhiteSpace(AutoLabel) ? "Auto" : AutoLabel.Trim();

    private IReadOnlyList<string> BuildPresets() =>
    [
        EffectiveAutoLabel(),
        .. LogoSizePolicy.Presets.Select(value => value.ToString(CultureInfo.InvariantCulture)),
    ];

    private bool IsAutomaticToken(string? raw) =>
        LogoSizePolicy.TryNormalize(raw, out var normalized, AutoLabel)
        && string.Equals(normalized, LogoSizePolicy.AutoToken, StringComparison.Ordinal);

    private string FormatDisplayText(string? raw) =>
        IsAutomaticToken(raw) ? EffectiveAutoLabel() : (raw ?? "");

    private void ApplyAutoLabel()
    {
        _presets.ItemsSource = BuildPresets();
        AutomationProperties.SetHelpText(this, "du");
        if (!_hasDraft)
        {
            RestoreDraft();
        }

        if (PresetFlyout.IsOpen)
        {
            UpdatePresetContainers();
        }
    }

    private void RestoreDraft()
    {
        var display  = FormatDisplayText(Text);
        var showUnit = !IsAutomaticToken(Text);
        _updatingInput = true;
        try
        {
            LogoSizeInput.SetCurrentValue(TextBox.TextProperty, display);
        }
        finally
        {
            _updatingInput = false;
        }

        LogoSizeUnitLabel.IsVisible = showUnit;
        _hasDraft                   = false;
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput)
        {
            return;
        }

        _hasDraft                   = !string.Equals(DraftText, FormatDisplayText(Text), StringComparison.Ordinal);
        LogoSizeUnitLabel.IsVisible = !IsAutomaticToken(DraftText);
        LogoSizeShell.Classes.Set("invalid", false);
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextProperty && (!_hasDraft || _committing))
        {
            RestoreDraft();
            if (PresetFlyout.IsOpen)
            {
                UpdatePresetContainers();
            }
        }

        if (e.Property == AutoLabelProperty)
        {
            ApplyAutoLabel();
        }

        if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) && !IsEffectivelyEnabled)
        {
            CancelEdit();
            PresetFlyout.Hide();
        }
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(LogoSizeShell).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source && source.GetSelfAndVisualAncestors()
                .TakeWhile(visual => !ReferenceEquals(visual, LogoSizeShell))
                .Any(visual => visual is Button or TextBox))
        {
            return;
        }

        LogoSizeInput.Focus();
        LogoSizeInput.SelectAll();
        e.Handled = true;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            PresetFlyout.ShowAt(LogoSizePresetButton);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        }
    }

    private void OnInputLostFocus(object? sender, RoutedEventArgs e) => CommitEdit();

    private void OnPresetSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingPresets || !PresetFlyout.IsOpen || _presetGeneration != _bindingGeneration
            || _presets.SelectedItem is not string value)
        {
            return;
        }

        DraftText = value;
        _hasDraft = true;
        CommitEdit();
        PresetFlyout.Hide();
    }

    private void OnPresetKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _presets.SelectedItem is string value)
        {
            DraftText = value;
            _hasDraft = true;
            CommitEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        }
    }

    private void ClearPresetSelection()
    {
        _updatingPresets = true;
        try
        {
            _presets.SelectedItem = null;
        }
        finally
        {
            _updatingPresets = false;
        }
    }

    private void OnPresetContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        e.Container.Classes.Set("current",
            string.Equals(e.Container.DataContext as string, CurrentPresetValue(), StringComparison.Ordinal));

    private void UpdatePresetContainers()
    {
        var current = CurrentPresetValue();
        for (var i = 0; i < _presets.ItemCount; i++)
        {
            if (_presets.ContainerFromIndex(i) is { } container)
            {
                container.Classes.Set("current",
                    string.Equals(_presets.Items[i] as string, current, StringComparison.Ordinal));
            }
        }

        if (current is not null && _presets.Items.Cast<string>().Contains(current, StringComparer.Ordinal))
        {
            _presets.ScrollIntoView(current);
        }
    }

    private string? CurrentPresetValue() =>
        LogoSizePolicy.TryNormalize(Text, out var normalized, AutoLabel)
            ? (string.Equals(normalized, LogoSizePolicy.AutoToken, StringComparison.Ordinal)
                ? EffectiveAutoLabel()
                : normalized)
            : Text?.Trim();
}
