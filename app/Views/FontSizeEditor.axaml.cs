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
/// The font size box shared by Studio and Gallery: the value at the left, its unit, and a list of common
/// sizes. The value can be typed directly or chosen from the list, and Enter or leaving the box submits
/// it in the unit's accepted form, a whole number for du.
/// </summary>
public partial class FontSizeEditor : UserControl
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<FontSizeEditor, string>(
        nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The unit shown and typed. The binding behind Text supplies and receives values in this unit.</summary>
    public static readonly StyledProperty<FontSizeUnit> UnitProperty =
        AvaloniaProperty.Register<FontSizeEditor, FontSizeUnit>(
            nameof(Unit), FontSizeUnit.Du);

    public static readonly RoutedEvent<RoutedEventArgs> ValueCommittedEvent =
        RoutedEvent.Register<FontSizeEditor, RoutedEventArgs>(
            nameof(ValueCommitted), RoutingStrategies.Bubble);

    private readonly ListBox _presets;
    private          bool    _updatingInput;
    private          bool    _updatingPresets;
    private          bool    _hasDraft;
    private          bool    _committing;
    private          long    _bindingGeneration;
    private          long    _presetGeneration;
    private          Flyout  PresetFlyout => (Flyout)FontSizePresetButton.Flyout!;

    public FontSizeEditor()
    {
        InitializeComponent();
        _presets = (ListBox)PresetFlyout.Content!;
        ApplyUnit();
        _presets.SelectionChanged  += OnPresetSelectionChanged;
        _presets.ContainerPrepared += OnPresetContainerPrepared;
        PresetFlyout.Opening += (_, _) =>
        {
            _presetGeneration = _bindingGeneration;
            if (FontSizeShell.Bounds.Width > 0)
            {
                var width = Math.Max(88, Math.Round(FontSizeShell.Bounds.Width) - 10);
                _presets.Width    = width;
                _presets.MinWidth = width;
            }

            ClearPresetSelection();
            UpdatePresetContainers();
        };
        PresetFlyout.Closed           += (_, _) => ClearPresetSelection();
        FontSizeInput.PropertyChanged += OnInputPropertyChanged;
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
        SizeChanged += (_, e) => UpdateCompactGeometry(e.NewSize.Width);
        RestoreDraft();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        UpdateCompactGeometry(finalSize.Width);
        return base.ArrangeOverride(finalSize);
    }

    private void UpdateCompactGeometry(double width)
    {
        var compact = width is > 0 and < 84;
        FontSizeGrid.ColumnDefinitions[3].Width = new GridLength(compact ? 16 : 28);
        FontSizePresetButton.Width              = compact ? 16 : 28;
        FontSizePresetButton.MinWidth           = compact ? 16 : 28;
        FontSizeChevronIcon.Width               = compact ? 12 : 16;
        FontSizeChevronIcon.Height              = compact ? 12 : 16;
        FontSizeInput.Padding                   = new Thickness(compact ? 4 : 8, 0, 0, 0);
        FontSizeUnitLabel.Margin                = new Thickness(compact ? 1 : 2, 0, compact ? 3 : 6, 0);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public FontSizeUnit Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    private void ApplyUnit()
    {
        _presets.ItemsSource   = FontSizeDisplay.Presets(Unit);
        FontSizeUnitLabel.Text = FontSizeDisplay.Label(Unit);
        AutomationProperties.SetHelpText(this, FontSizeDisplay.Label(Unit));
    }

    public string DraftText
    {
        get => FontSizeInput.Text ?? "";
        set => FontSizeInput.SetCurrentValue(TextBox.TextProperty, value ?? "");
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

        if (!FontSizeDisplay.TryNormalize(Unit, DraftText, out var normalized))
        {
            RestoreDraft();
            FontSizeShell.Classes.Set("invalid", true);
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
        FontSizeShell.Classes.Set("invalid", false);
        RaiseEvent(new RoutedEventArgs(ValueCommittedEvent));
        return true;
    }

    public void CancelEdit()
    {
        RestoreDraft();
        FontSizeShell.Classes.Set("invalid", false);
    }

    private void RestoreDraft()
    {
        _updatingInput = true;
        try
        {
            FontSizeInput.SetCurrentValue(TextBox.TextProperty, Text ?? "");
        }
        finally
        {
            _updatingInput = false;
        }

        _hasDraft = false;
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput)
        {
            return;
        }

        _hasDraft = DraftText != Text;
        FontSizeShell.Classes.Set("invalid", false);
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

        if (e.Property == UnitProperty)
        {
            CancelEdit();
            PresetFlyout.Hide();
            ApplyUnit();
        }

        if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) && !IsEffectivelyEnabled)
        {
            CancelEdit();
            PresetFlyout.Hide();
        }
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(FontSizeShell).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source && source.GetSelfAndVisualAncestors()
                .TakeWhile(visual => !ReferenceEquals(visual, FontSizeShell))
                .Any(visual => visual is Button or TextBox))
        {
            return;
        }

        FontSizeInput.Focus();
        FontSizeInput.SelectAll();
        e.Handled = true;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            PresetFlyout.ShowAt(FontSizePresetButton);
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
        FontSizeDisplay.TryNormalize(Unit, Text ?? "", out var normalized) ? normalized : Text?.Trim();
}
