using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Controls;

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

    private readonly CompositeDropdownPopupController<string> _popup;
    private readonly PresetTextInputCoordinator             _input;

    public LogoSizeEditor()
    {
        InitializeComponent();
        var flyout = (Flyout)LogoSizePresetButton.Flyout!;
        _popup = new CompositeDropdownPopupController<string>(
            LogoSizeShell,
            LogoSizePresetButton,
            flyout,
            LogoSizePresetList,
            IsCurrentPreset,
            OnPresetChosen,
            CompositeDropdownWidthMode.FixedToShell,
            scrollCurrentIntoView: true,
            onEscape: OnPresetEscape);
        _input = new PresetTextInputCoordinator(
            this,
            LogoSizeShell,
            LogoSizeInput,
            () => FormatDisplayText(Text),
            TryNormalizeInput,
            normalized => SetCurrentValue(TextProperty, normalized),
            () => RaiseEvent(new RoutedEventArgs(ValueCommittedEvent)),
            _popup.Show,
            _popup.Hide,
            _popup.NotifyContextChanged,
            UpdateOpenPopupContainers,
            text => LogoSizeUnitLabel.IsVisible = !IsAutomaticToken(text));

        ApplyAutoLabel();
        PropertyChanged += OnEditorPropertyChanged;
        _input.RestoreDraft();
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

    private bool TryNormalizeInput(string rawText, out string normalized) =>
        LogoSizePolicy.TryNormalize(rawText, out normalized, AutoLabel);

    private void ApplyAutoLabel()
    {
        _popup.SetItems(BuildPresets());
        AutomationProperties.SetHelpText(this, "du");
        if (!_input.HasDraft)
        {
            _input.RestoreDraft();
        }

        UpdateOpenPopupContainers();
    }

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
        else if (e.Property == AutoLabelProperty)
        {
            ApplyAutoLabel();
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
        LogoSizePolicy.TryNormalize(Text, out var normalized, AutoLabel)
            ? (string.Equals(normalized, LogoSizePolicy.AutoToken, StringComparison.Ordinal)
                ? EffectiveAutoLabel()
                : normalized)
            : Text?.Trim();
}
