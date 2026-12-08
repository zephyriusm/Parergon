using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Controls;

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

    private readonly CompositeDropdownPopupController<string> _popup;
    private readonly PresetTextInputCoordinator             _input;

    public FontSizeEditor()
    {
        InitializeComponent();
        var flyout = (Flyout)FontSizePresetButton.Flyout!;
        _popup = new CompositeDropdownPopupController<string>(
            FontSizeShell,
            FontSizePresetButton,
            flyout,
            FontSizePresetList,
            IsCurrentPreset,
            OnPresetChosen,
            CompositeDropdownWidthMode.FixedToShell,
            scrollCurrentIntoView: true,
            onEscape: OnPresetEscape);
        _input = new PresetTextInputCoordinator(
            this,
            FontSizeShell,
            FontSizeInput,
            () => Text ?? "",
            TryNormalizeInput,
            normalized => SetCurrentValue(TextProperty, normalized),
            () => RaiseEvent(new RoutedEventArgs(ValueCommittedEvent)),
            _popup.Show,
            _popup.Hide,
            _popup.NotifyContextChanged,
            UpdateOpenPopupContainers);

        ApplyUnit();
        PropertyChanged += OnEditorPropertyChanged;
        SizeChanged     += (_, e) => UpdateCompactGeometry(e.NewSize.Width);
        _input.RestoreDraft();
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

    public string DraftText
    {
        get => _input.DraftText;
        set => _input.DraftText = value;
    }

    public event EventHandler<RoutedEventArgs>? ValueCommitted
    {
        add => AddHandler(ValueCommittedEvent, value);
        remove => RemoveHandler(ValueCommittedEvent, value);
    }

    public bool CommitEdit() => _input.CommitEdit();

    public void CancelEdit() => _input.CancelEdit();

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

    private void ApplyUnit()
    {
        _popup.SetItems(FontSizeDisplay.Presets(Unit));
        FontSizeUnitLabel.Text = FontSizeDisplay.Label(Unit);
        AutomationProperties.SetHelpText(this, FontSizeDisplay.Label(Unit));
        UpdateOpenPopupContainers();
    }

    private bool TryNormalizeInput(string rawText, out string normalized) =>
        FontSizeDisplay.TryNormalize(Unit, rawText, out normalized);

    private void UpdateOpenPopupContainers()
    {
        if (_popup.IsOpen)
        {
            _popup.UpdateContainers();
        }
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextProperty)
        {
            _input.NotifySourceTextChanged();
        }
        else if (e.Property == UnitProperty)
        {
            _input.CancelEdit();
            _popup.Hide();
            ApplyUnit();
        }
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e) =>
        _input.HandleShellPointerPressed(e);

    private void OnInputKeyDown(object? sender, KeyEventArgs e) =>
        _input.HandleInputKeyDown(e);

    private void OnInputLostFocus(object? sender, RoutedEventArgs e) =>
        _input.HandleInputLostFocus(e);

    private void OnPresetKeyDown(object? sender, KeyEventArgs e) =>
        _popup.HandleKeyDown(e);

    private void OnPresetChosen(string value) => _input.CommitPreset(value);

    private void OnPresetEscape() => _input.CancelEdit();

    private bool IsCurrentPreset(string? value) =>
        string.Equals(value, CurrentPresetValue(), StringComparison.Ordinal);

    private string? CurrentPresetValue() =>
        FontSizeDisplay.TryNormalize(Unit, Text ?? "", out var normalized) ? normalized : Text?.Trim();
}
