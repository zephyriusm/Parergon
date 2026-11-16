using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views;

/// <summary>
/// The font size box shared by Studio and Gallery: the value at the left, its unit, and a list of common
/// sizes. The arrow opens the list; double-clicking the value (or F2) lets it be typed, and Enter or
/// leaving the box submits it in the unit's accepted form, a whole number for du.
/// </summary>
public partial class FontSizeEditor : UserControl {
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<FontSizeEditor, string>(
        nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);
    /// <summary>The unit shown and typed. The binding behind Text supplies and receives values in this unit.</summary>
    public static readonly StyledProperty<FontSizeUnit> UnitProperty = AvaloniaProperty.Register<FontSizeEditor, FontSizeUnit>(
        nameof(Unit), FontSizeUnit.Du);
    public static readonly RoutedEvent<RoutedEventArgs> ValueCommittedEvent = RoutedEvent.Register<FontSizeEditor, RoutedEventArgs>(
        nameof(ValueCommitted), RoutingStrategies.Bubble);

    private readonly ListBox _presets;
    private bool _updatingInput;
    private bool _updatingPresets;
    private bool _hasDraft;
    private bool _committing;
    private long _bindingGeneration;
    private long _presetGeneration;
    private Flyout PresetFlyout => (Flyout)FontSizePresetButton.Flyout!;

    public FontSizeEditor() {
        InitializeComponent();
        _presets = (ListBox)PresetFlyout.Content!;
        ApplyUnit();
        _presets.SelectionChanged += OnPresetSelectionChanged;
        PresetFlyout.Opening += (_, _) => {
            _presetGeneration = _bindingGeneration;
            ClearPresetSelection();
        };
        PresetFlyout.Closed += (_, _) => ClearPresetSelection();
        FontSizeInput.PropertyChanged += OnInputPropertyChanged;
        PropertyChanged += OnEditorPropertyChanged;
        DataContextChanged += (_, _) => {
            _bindingGeneration++;
            CancelEdit();
            PresetFlyout.Hide();
        };
        DetachedFromVisualTree += (_, _) => {
            CancelEdit();
            PresetFlyout.Hide();
        };
        RestoreDraft();
    }

    public string Text {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public FontSizeUnit Unit {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    /// <summary>True while the value is being typed; otherwise it is only shown.</summary>
    public bool IsEditing => !FontSizeInput.IsReadOnly;

    /// <summary>Lets the value be typed, with all of it selected.</summary>
    public void BeginEdit() {
        if (!IsEffectivelyEnabled) return;
        FontSizeInput.IsReadOnly = false;
        FontSizeInput.Focus();
        FontSizeInput.SelectAll();
    }

    private void EndEdit() {
        FontSizeInput.IsReadOnly = true;
        FontSizeInput.ClearSelection();
    }

    private void ApplyUnit() {
        _presets.ItemsSource = FontSizeDisplay.Presets(Unit);
        FontSizeUnitLabel.Text = FontSizeDisplay.Label(Unit);
        AutomationProperties.SetHelpText(this, FontSizeDisplay.Label(Unit));
    }

    public string DraftText {
        get => FontSizeInput.Text ?? "";
        set => FontSizeInput.SetCurrentValue(TextBox.TextProperty, value ?? "");
    }

    public event EventHandler<RoutedEventArgs>? ValueCommitted {
        add => AddHandler(ValueCommittedEvent, value);
        remove => RemoveHandler(ValueCommittedEvent, value);
    }

    public bool CommitEdit() {
        if (!IsEffectivelyEnabled) {
            CancelEdit();
            return false;
        }
        if (!_hasDraft) {
            EndEdit();
            return false;
        }
        if (!FontSizeDisplay.TryNormalize(Unit, DraftText, out var normalized)) {
            RestoreDraft();
            EndEdit();
            FontSizeShell.Classes.Set("invalid", true);
            return false;
        }
        _committing = true;
        try { SetCurrentValue(TextProperty, normalized); }
        finally { _committing = false; }
        RestoreDraft();
        EndEdit();
        FontSizeShell.Classes.Set("invalid", false);
        RaiseEvent(new RoutedEventArgs(ValueCommittedEvent));
        return true;
    }

    public void CancelEdit() {
        RestoreDraft();
        EndEdit();
        FontSizeShell.Classes.Set("invalid", false);
    }

    private void RestoreDraft() {
        _updatingInput = true;
        try { FontSizeInput.SetCurrentValue(TextBox.TextProperty, Text ?? ""); }
        finally { _updatingInput = false; }
        _hasDraft = false;
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e) {
        if (e.Property != TextBox.TextProperty || _updatingInput) return;
        _hasDraft = DraftText != Text;
        FontSizeShell.Classes.Set("invalid", false);
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e) {
        if (e.Property == TextProperty && (!_hasDraft || _committing)) RestoreDraft();
        if (e.Property == UnitProperty) {
            CancelEdit();
            PresetFlyout.Hide();
            ApplyUnit();
        }
        if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) && !IsEffectivelyEnabled) {
            CancelEdit();
            PresetFlyout.Hide();
        }
    }

    private void OnInputDoubleTapped(object? sender, TappedEventArgs e) {
        if (IsEditing) return;
        BeginEdit();
        e.Handled = true;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e) {
        if (!IsEditing && !_hasDraft && e.Key is Key.F2 or Key.Enter) {
            // From the keyboard, F2 or Enter does what a double-click does.
            BeginEdit();
            e.Handled = true;
        } else if (!IsEditing && e.Key == Key.Down) {
            PresetFlyout.ShowAt(FontSizePresetButton);
            e.Handled = true;
        } else if (e.Key == Key.Enter) {
            CommitEdit();
            e.Handled = true;
        } else if (e.Key == Key.Escape) {
            CancelEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        }
    }

    private void OnInputLostFocus(object? sender, RoutedEventArgs e) => CommitEdit();

    private void OnPresetSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_updatingPresets || !PresetFlyout.IsOpen || _presetGeneration != _bindingGeneration
            || _presets.SelectedItem is not string value) return;
        DraftText = value;
        _hasDraft = true;
        CommitEdit();
        PresetFlyout.Hide();
    }

    private void OnPresetKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Escape) {
            CancelEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        } else if (e.Key == Key.Enter && _presets.SelectedItem is string value) {
            DraftText = value;
            _hasDraft = true;
            CommitEdit();
            PresetFlyout.Hide();
            e.Handled = true;
        }
    }

    private void ClearPresetSelection() {
        _updatingPresets = true;
        try { _presets.SelectedItem = null; }
        finally { _updatingPresets = false; }
    }
}
