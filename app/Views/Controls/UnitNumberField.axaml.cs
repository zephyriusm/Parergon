using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Views.Controls;

/// <summary>
/// <see cref="UnitNumberField"/> 提交时的前端归一化模式。
/// </summary>
public enum UnitNumberNormalizationMode
{
    /// <summary>仅同步文本，不做前端数值归一化。</summary>
    None,

    /// <summary>整数 du 归一化。</summary>
    WholeDu,

    /// <summary>描边线宽 du 归一化（最多保留 1 位小数）。</summary>
    StrokeDu,

    /// <summary>百分比（0–100，最多保留 2 位小数）。</summary>
    Percentage
}

/// <summary>
/// 单值带单位输入控件：左数值输入 + 右侧内嵌只读单位，实时同步绑定并在 Enter/失焦时按策略归一化与显示错误态。
/// </summary>
public partial class UnitNumberField : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<UnitNumberField, string>(nameof(Text), "",
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> PrefixTextProperty =
        AvaloniaProperty.Register<UnitNumberField, string?>(nameof(PrefixText));

    public static readonly StyledProperty<Geometry?> PrefixIconProperty =
        AvaloniaProperty.Register<UnitNumberField, Geometry?>(nameof(PrefixIcon));

    public static readonly StyledProperty<string> UnitProperty =
        AvaloniaProperty.Register<UnitNumberField, string>(nameof(Unit), "du");

    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        AvaloniaProperty.Register<UnitNumberField, string?>(nameof(PlaceholderText));

    public static readonly StyledProperty<bool> AllowEmptyProperty =
        AvaloniaProperty.Register<UnitNumberField, bool>(nameof(AllowEmpty));

    public static readonly StyledProperty<bool> AllowZeroProperty =
        AvaloniaProperty.Register<UnitNumberField, bool>(nameof(AllowZero), true);

    public static readonly StyledProperty<UnitNumberNormalizationMode> NormalizationModeProperty =
        AvaloniaProperty.Register<UnitNumberField, UnitNumberNormalizationMode>(
            nameof(NormalizationMode), UnitNumberNormalizationMode.None);

    public static readonly StyledProperty<object?> TrailingContentProperty =
        AvaloniaProperty.Register<UnitNumberField, object?>(nameof(TrailingContent));

    private bool    _syncing;
    private bool    _hasUncommittedEdit;
    private string  _lastValidText = "";
    private Visual? _observedTrailingVisual;

    public UnitNumberField()
    {
        InitializeComponent();
        UnitNumberInput.PropertyChanged += OnInputPropertyChanged;
        DataContextChanged              += (_, _) => OnDataContextSwitched();
        DetachedFromVisualTree          += (_, _) => OnDetached();

        SyncPrefix();
        SyncUnit();
        SyncTrailing();
        SyncPlaceholder();
        SyncAutomationName();
        SyncFromExternalText();
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? PrefixText
    {
        get => GetValue(PrefixTextProperty);
        set => SetValue(PrefixTextProperty, value);
    }

    public Geometry? PrefixIcon
    {
        get => GetValue(PrefixIconProperty);
        set => SetValue(PrefixIconProperty, value);
    }

    public string Unit
    {
        get => GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool AllowEmpty
    {
        get => GetValue(AllowEmptyProperty);
        set => SetValue(AllowEmptyProperty, value);
    }

    public bool AllowZero
    {
        get => GetValue(AllowZeroProperty);
        set => SetValue(AllowZeroProperty, value);
    }

    public UnitNumberNormalizationMode NormalizationMode
    {
        get => GetValue(NormalizationModeProperty);
        set => SetValue(NormalizationModeProperty, value);
    }

    public object? TrailingContent
    {
        get => GetValue(TrailingContentProperty);
        set => SetValue(TrailingContentProperty, value);
    }

    public TextBox ValueInput => UnitNumberInput;

    public Border Shell => UnitNumberShell;

    public TextBlock UnitLabel => UnitNumberUnitLabel;

    public Border TrailingDivider => UnitNumberTrailingDivider;

    public Panel PrefixHost => UnitNumberPrefixHost;

    public PathIcon PrefixIconView => UnitNumberPrefixIcon;

    public TextBlock PrefixLabel => UnitNumberPrefixLabel;

    public void FocusValueInput()
    {
        if (!IsEffectivelyEnabled || !UnitNumberInput.IsEffectivelyVisible)
        {
            return;
        }

        UnitNumberInput.Focus();
        UnitNumberInput.SelectAll();
    }

    public bool CommitEdit()
    {
        if (!IsEffectivelyEnabled)
        {
            CancelEdit();
            return false;
        }

        if (NormalizationMode == UnitNumberNormalizationMode.None)
        {
            _lastValidText      = UnitNumberInput.Text ?? "";
            _hasUncommittedEdit = false;
            UnitNumberShell.Classes.Set("invalid", false);
            return true;
        }

        if (!TryNormalize(UnitNumberInput.Text, out var normalized))
        {
            // 先恢复最近有效文本，再设置 invalid 红框状态，防止内部同步清除错误样式。
            RestoreLastValid();
            UnitNumberShell.Classes.Set("invalid", true);
            return false;
        }

        _lastValidText      = normalized;
        _hasUncommittedEdit = false;
        _syncing            = true;
        try
        {
            UnitNumberInput.SetCurrentValue(TextBox.TextProperty, normalized);
            SetCurrentValue(TextProperty, normalized);
        }
        finally
        {
            _syncing = false;
        }

        UnitNumberShell.Classes.Set("invalid", false);
        return true;
    }

    public void CancelEdit()
    {
        RestoreLastValid();
        UnitNumberShell.Classes.Set("invalid", false);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty && !_syncing)
        {
            SyncFromExternalText();
        }
        else if (change.Property == PrefixIconProperty || change.Property == PrefixTextProperty)
        {
            SyncPrefix();
        }
        else if (change.Property == UnitProperty)
        {
            SyncUnit();
        }
        else if (change.Property == TrailingContentProperty)
        {
            SyncTrailing();
        }
        else if (change.Property == PlaceholderTextProperty)
        {
            SyncPlaceholder();
        }
        else if (change.Property == AutomationProperties.NameProperty)
        {
            SyncAutomationName();
        }
        else if ((change.Property == IsEnabledProperty || change.Property == IsEffectivelyEnabledProperty)
                 && !IsEffectivelyEnabled)
        {
            ClearOrCancelPendingEdit();
        }
    }

    private bool TryNormalize(string? rawText, out string normalized)
    {
        if (NormalizationMode == UnitNumberNormalizationMode.None)
        {
            normalized = rawText ?? "";
            return true;
        }

        if (string.IsNullOrWhiteSpace(rawText))
        {
            normalized = "";
            return AllowEmpty;
        }

        return NormalizationMode switch
        {
            UnitNumberNormalizationMode.WholeDu => DuInputPolicy.TryNormalizeWhole(rawText, out normalized, AllowZero),
            UnitNumberNormalizationMode.StrokeDu => DuInputPolicy.TryNormalizeStroke(rawText, out normalized, AllowZero),
            UnitNumberNormalizationMode.Percentage => DuInputPolicy.TryNormalizePercentage(rawText, out normalized, AllowZero),
            _ => PassThrough(rawText, out normalized)
        };
    }

    private static bool PassThrough(string? rawText, out string normalized)
    {
        normalized = rawText ?? "";
        return true;
    }

    private void SyncFromExternalText()
    {
        var next = Text ?? "";
        _syncing = true;
        try
        {
            UnitNumberInput.SetCurrentValue(TextBox.TextProperty, next);
        }
        finally
        {
            _syncing = false;
        }

        if (NormalizationMode == UnitNumberNormalizationMode.None || !IsEffectivelyEnabled || TryNormalize(next, out _))
        {
            _lastValidText = next;
            UnitNumberShell.Classes.Set("invalid", false);
        }

        _hasUncommittedEdit = false;
    }

    private void OnDataContextSwitched()
    {
        _hasUncommittedEdit = false;
        UnitNumberShell.Classes.Set("invalid", false);
        var current = Text ?? "";
        _syncing = true;
        try
        {
            UnitNumberInput.SetCurrentValue(TextBox.TextProperty, current);
        }
        finally
        {
            _syncing = false;
        }

        _lastValidText = current;
    }

    private void OnDetached() => ClearOrCancelPendingEdit();

    private void ClearOrCancelPendingEdit()
    {
        if (_hasUncommittedEdit)
        {
            CancelEdit();
        }
        else
        {
            UnitNumberShell.Classes.Set("invalid", false);
        }
    }

    private void RestoreLastValid()
    {
        var valid = _lastValidText;
        _syncing = true;
        try
        {
            UnitNumberInput.SetCurrentValue(TextBox.TextProperty, valid);
            SetCurrentValue(TextProperty, valid);
        }
        finally
        {
            _syncing = false;
        }

        _hasUncommittedEdit = false;
    }

    private void SyncPrefix()
    {
        var icon          = PrefixIcon;
        var hasIcon       = icon is not null;
        var prefixText    = PrefixText ?? "";
        var hasPrefixText = !hasIcon && !string.IsNullOrWhiteSpace(prefixText);
        UnitNumberPrefixHost.IsVisible  = hasIcon || hasPrefixText;
        UnitNumberPrefixIcon.Data       = icon;
        UnitNumberPrefixIcon.IsVisible  = hasIcon;
        UnitNumberPrefixLabel.Text      = hasPrefixText ? prefixText : "";
        UnitNumberPrefixLabel.IsVisible = hasPrefixText;
        SyncInputPadding();
    }

    private void SyncUnit()
    {
        var unit    = Unit ?? "";
        var hasUnit = !string.IsNullOrWhiteSpace(unit);
        UnitNumberUnitLabel.Text      = unit;
        UnitNumberUnitLabel.IsVisible = hasUnit;
        SyncUnitMargin();
        SyncInputPadding();
        AutomationProperties.SetHelpText(this, hasUnit ? unit : null);
    }

    private void SyncTrailing()
    {
        var content = TrailingContent;
        var visual  = content as Visual;
        if (!ReferenceEquals(_observedTrailingVisual, visual))
        {
            if (_observedTrailingVisual is not null)
            {
                _observedTrailingVisual.PropertyChanged -= OnTrailingVisualPropertyChanged;
            }

            _observedTrailingVisual = visual;
            if (_observedTrailingVisual is not null)
            {
                _observedTrailingVisual.PropertyChanged += OnTrailingVisualPropertyChanged;
            }
        }

        UnitNumberTrailingHost.Content = content;
        SyncTrailingVisibility();
    }

    private void OnTrailingVisualPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            SyncTrailingVisibility();
        }
    }

    private void SyncTrailingVisibility()
    {
        var visible = TrailingContent is not null && (TrailingContent is not Visual visual || visual.IsVisible);
        UnitNumberTrailingDivider.IsVisible = visible;
        UnitNumberTrailingHost.IsVisible    = visible;
        SyncUnitMargin();
        SyncInputPadding();
    }

    private void SyncUnitMargin()
    {
        var hasTrailing = UnitNumberTrailingHost.IsVisible;
        UnitNumberUnitLabel.Margin = new Thickness(2, 0, hasTrailing ? 6 : 8, 0);
    }

    private void SyncInputPadding()
    {
        var hasPrefix   = PrefixIcon is not null || !string.IsNullOrWhiteSpace(PrefixText);
        var hasUnit     = !string.IsNullOrWhiteSpace(Unit);
        var hasTrailing = UnitNumberTrailingHost.IsVisible;
        var rightPad    = hasUnit ? 2 : hasTrailing ? 4 : 8;
        UnitNumberInput.Padding = new Thickness(hasPrefix ? 4 : 8, 0, rightPad, 0);
    }

    private void SyncPlaceholder() => UnitNumberInput.PlaceholderText = PlaceholderText;

    private void SyncAutomationName()
    {
        var name = AutomationProperties.GetName(this);
        if (!string.IsNullOrWhiteSpace(name))
        {
            AutomationProperties.SetName(UnitNumberInput, name);
        }
        else
        {
            UnitNumberInput.ClearValue(AutomationProperties.NameProperty);
        }
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _syncing)
        {
            return;
        }

        var next = UnitNumberInput.Text ?? "";
        _hasUncommittedEdit = true;
        _syncing            = true;
        try
        {
            SetCurrentValue(TextProperty, next);
        }
        finally
        {
            _syncing = false;
        }

        UnitNumberShell.Classes.Set("invalid", false);
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(UnitNumberShell).Properties.IsLeftButtonPressed
            || CompositeDropdownPopupController.IsInteractiveDescendant(e.Source, UnitNumberShell))
        {
            return;
        }

        FocusValueInput();
        e.Handled = true;
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            e.Handled = true;
        }
    }

    // 刻意不设置 e.Handled = true，使 LostFocus 正常冒泡到 StudioView 触发 CompleteTyping()。
    private void OnInputLostFocus(object? sender, RoutedEventArgs e) => CommitEdit();
}
