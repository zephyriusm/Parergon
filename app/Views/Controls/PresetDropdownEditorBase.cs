using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 预设输入与下拉选择器公共控件基类：统一维护 <see cref="TextProperty"/>、<see cref="ValueCommittedEvent"/>、
/// 输入草稿协调器、下拉弹层控制器以及壳体/输入框/列表交互事件。
/// </summary>
public abstract class PresetDropdownEditorBase : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<PresetDropdownEditorBase, string>(
            nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    public static readonly RoutedEvent<RoutedEventArgs> ValueCommittedEvent =
        RoutedEvent.Register<PresetDropdownEditorBase, RoutedEventArgs>(
            nameof(ValueCommitted), RoutingStrategies.Bubble);

    private CompositeDropdownPopupController<string>? _popup;
    private PresetTextInputCoordinator?               _input;

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string DraftText
    {
        get => RequireInput().DraftText;
        set => RequireInput().DraftText = value;
    }

    public event EventHandler<RoutedEventArgs>? ValueCommitted
    {
        add => AddHandler(ValueCommittedEvent, value);
        remove => RemoveHandler(ValueCommittedEvent, value);
    }

    protected bool IsAttached => _input is not null && _popup is not null;

    protected bool HasDraft => RequireInput().HasDraft;

    public bool CommitEdit() => RequireInput().CommitEdit();

    public void CancelEdit() => RequireInput().CancelEdit();

    /// <summary>
    /// 绑定子类 XAML 中的命名子控件，装配弹层控制器与输入协调器。
    /// </summary>
    protected void AttachPresetControls(
        Border shell,
        TextBox input,
        Button presetButton,
        ListBox presetList,
        Action<string>? onDraftChanged = null)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(presetButton);
        ArgumentNullException.ThrowIfNull(presetList);

        var flyout = presetButton.Flyout as Flyout
                     ?? throw new InvalidOperationException("Preset button must declare a Flyout.");
        _popup = new CompositeDropdownPopupController<string>(
            shell,
            presetButton,
            flyout,
            presetList,
            IsCurrentPreset,
            OnPresetChosen,
            CompositeDropdownWidthMode.FixedToShell,
            scrollCurrentIntoView: true,
            onEscape: OnPresetEscape);
        _input = new PresetTextInputCoordinator(
            this,
            shell,
            input,
            GetDisplayText,
            TryNormalizeInput,
            normalized => SetCurrentValue(TextProperty, normalized),
            () => RaiseEvent(new RoutedEventArgs(ValueCommittedEvent)),
            _popup.Show,
            _popup.Hide,
            _popup.NotifyContextChanged,
            UpdateOpenPopupContainers,
            onDraftChanged);
    }

    protected void SetPresetItems(IReadOnlyList<string> items) => RequirePopup().SetItems(items);

    protected void HidePopup() => RequirePopup().Hide();

    protected void RestoreDraft() => RequireInput().RestoreDraft();

    protected void UpdateOpenPopupContainers()
    {
        if (_popup is { IsOpen: true } popup)
        {
            popup.UpdateContainers();
        }
    }

    protected virtual string GetDisplayText() => Text ?? "";

    protected abstract bool TryNormalizeInput(string rawText, out string normalized);

    protected abstract string? ResolveCurrentPresetValue();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            _input?.NotifySourceTextChanged();
        }
    }

    protected void OnShellPointerPressed(object? sender, PointerPressedEventArgs e) =>
        _input?.HandleShellPointerPressed(e);

    protected void OnInputKeyDown(object? sender, KeyEventArgs e) =>
        _input?.HandleInputKeyDown(e);

    protected void OnInputLostFocus(object? sender, RoutedEventArgs e) =>
        _input?.HandleInputLostFocus(e);

    protected void OnPresetKeyDown(object? sender, KeyEventArgs e) =>
        _popup?.HandleKeyDown(e);

    private void OnPresetChosen(string value) => _input?.CommitPreset(value);

    private void OnPresetEscape() => _input?.CancelEdit();

    private bool IsCurrentPreset(string? value) =>
        string.Equals(value, ResolveCurrentPresetValue(), StringComparison.Ordinal);

    private PresetTextInputCoordinator RequireInput() =>
        _input ?? throw new InvalidOperationException("Preset controls have not been attached.");

    private CompositeDropdownPopupController<string> RequirePopup() =>
        _popup ?? throw new InvalidOperationException("Preset controls have not been attached.");
}
