using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 尺寸模式一体化控件：非固定态展示模式标签；选择“固定”后优先以布局实际测得的整数 du 回填并全选，
/// 原位展开数值输入框 + du 单位 + 分隔竖线 + 模式下拉（仅列出尺寸模式，不附带数值预设列表）。
/// </summary>
public partial class SizeModeEditor : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<StudioPropertyOption>?> OptionsProperty =
        AvaloniaProperty.Register<SizeModeEditor, IReadOnlyList<StudioPropertyOption>?>(nameof(Options));

    public static readonly StyledProperty<StudioPropertyOption?> SelectedOptionProperty =
        AvaloniaProperty.Register<SizeModeEditor, StudioPropertyOption?>(nameof(SelectedOption),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> ValueTextProperty =
        AvaloniaProperty.Register<SizeModeEditor, string>(nameof(ValueText), "",
            defaultBindingMode: BindingMode.TwoWay);

    /// <summary>切入“固定”且尚无数值时优先回填的建议整数 du 值。</summary>
    public static readonly StyledProperty<string?> SuggestedValueProperty =
        AvaloniaProperty.Register<SizeModeEditor, string?>(nameof(SuggestedValue));

    public static readonly StyledProperty<string> FixedValueProperty =
        AvaloniaProperty.Register<SizeModeEditor, string>(nameof(FixedValue), StudioObjectPanelViewModel.Fixed);

    public static readonly StyledProperty<string> UnitTextProperty =
        AvaloniaProperty.Register<SizeModeEditor, string>(nameof(UnitText), "du");

    public static readonly StyledProperty<bool> AllowZeroProperty =
        AvaloniaProperty.Register<SizeModeEditor, bool>(nameof(AllowZero), true);

    public static readonly StyledProperty<string?> ModeAutomationNameProperty =
        AvaloniaProperty.Register<SizeModeEditor, string?>(nameof(ModeAutomationName));

    public static readonly StyledProperty<string?> ValueAutomationNameProperty =
        AvaloniaProperty.Register<SizeModeEditor, string?>(nameof(ValueAutomationName));

    private readonly CompositeDropdownPopupController<StudioPropertyOption> _popup;
    private          StudioPropertyOption?                                  _pendingFixedOption;
    private          bool                                                   _updatingInput;
    private          bool                                                   _hasDraft;
    private          bool                                                   _committing;

    public SizeModeEditor()
    {
        InitializeComponent();
        _popup = new CompositeDropdownPopupController<StudioPropertyOption>(
            SizeModeShell,
            SizeModeButton,
            (Flyout)SizeModeButton.Flyout!,
            SizeModeList,
            IsCurrentMode,
            OnOptionChosen,
            CompositeDropdownWidthMode.AdaptiveMinToShell);

        SizeModeValueInput.PropertyChanged += OnInputPropertyChanged;
        PropertyChanged                    += OnEditorPropertyChanged;
        DataContextChanged += (_, _) =>
        {
            _pendingFixedOption = null;
            _popup.NotifyContextChanged();
            SyncMode();
            RestoreDraft();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _pendingFixedOption = null;
            CancelEdit();
            _popup.Hide();
        };
        SyncMode();
        RestoreDraft();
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

    public string ValueText
    {
        get => GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public string? SuggestedValue
    {
        get => GetValue(SuggestedValueProperty);
        set => SetValue(SuggestedValueProperty, value);
    }

    public string FixedValue
    {
        get => GetValue(FixedValueProperty);
        set => SetValue(FixedValueProperty, value);
    }

    public string UnitText
    {
        get => GetValue(UnitTextProperty);
        set => SetValue(UnitTextProperty, value);
    }

    public bool AllowZero
    {
        get => GetValue(AllowZeroProperty);
        set => SetValue(AllowZeroProperty, value);
    }

    public string? ModeAutomationName
    {
        get => GetValue(ModeAutomationNameProperty);
        set => SetValue(ModeAutomationNameProperty, value);
    }

    public string? ValueAutomationName
    {
        get => GetValue(ValueAutomationNameProperty);
        set => SetValue(ValueAutomationNameProperty, value);
    }

    public TextBox ValueInput => SizeModeValueInput;

    public Button ModeButton => SizeModeButton;

    public string DraftText
    {
        get => SizeModeValueInput.Text ?? "";
        set => SizeModeValueInput.SetCurrentValue(TextBox.TextProperty, value ?? "");
    }

    private bool IsSelectedFixed => IsFixedOption(SelectedOption);

    private bool IsEffectiveFixed => IsSelectedFixed || _pendingFixedOption is not null;

    private StudioPropertyOption? EffectiveOption => _pendingFixedOption ?? SelectedOption;

    private bool IsFixedOption(StudioPropertyOption? option) =>
        option is not null && string.Equals(option.Value, FixedValue, StringComparison.Ordinal);

    public bool CommitValue()
    {
        if (!IsEffectivelyEnabled || !IsEffectiveFixed)
        {
            CancelEdit();
            return false;
        }

        if (_pendingFixedOption is { } pending)
        {
            // 若无实测建议值并先进入预切入空框态：留空离开直接退回原模式，不产生错误和脏草稿。
            if (string.IsNullOrWhiteSpace(DraftText))
            {
                _pendingFixedOption = null;
                SyncMode();
                RestoreDraft();
                SizeModeShell.Classes.Set("invalid", false);
                return false;
            }

            if (!DuInputPolicy.TryNormalizeWhole(DraftText, out var initialNormalized, AllowZero))
            {
                SizeModeShell.Classes.Set("invalid", true);
                return false;
            }

            _pendingFixedOption = null;
            CommitFixedValueAndMode(initialNormalized, pending);
            return true;
        }

        if (!_hasDraft)
        {
            return false;
        }

        if (!DuInputPolicy.TryNormalizeWhole(DraftText, out var normalized, AllowZero))
        {
            RestoreDraft();
            SizeModeShell.Classes.Set("invalid", true);
            return false;
        }

        CommitFixedValueAndMode(normalized, modeOption: null);
        return true;
    }

    public void FocusValueInput()
    {
        if (!IsEffectiveFixed || !IsEffectivelyEnabled || !SizeModeValueInput.IsEffectivelyVisible)
        {
            return;
        }

        SizeModeValueInput.Focus();
        SizeModeValueInput.SelectAll();
    }

    private void CommitFixedValueAndMode(string normalizedValue, StudioPropertyOption? modeOption)
    {
        _committing = true;
        try
        {
            SetCurrentValue(ValueTextProperty, normalizedValue);
            if (modeOption is not null)
            {
                SetCurrentValue(SelectedOptionProperty, modeOption);
            }
        }
        finally
        {
            _committing = false;
        }

        SyncMode();
        RestoreDraft();
        SizeModeShell.Classes.Set("invalid", false);
    }

    private void CancelEdit()
    {
        _pendingFixedOption = null;
        SyncMode();
        RestoreDraft();
        SizeModeShell.Classes.Set("invalid", false);
    }

    private void OnOptionChosen(StudioPropertyOption option)
    {
        if (!IsFixedOption(option))
        {
            _pendingFixedOption = null;
            _hasDraft           = false;
            SizeModeShell.Classes.Set("invalid", false);
            SetCurrentValue(SelectedOptionProperty, option);
            SyncMode();
            RestoreDraft();
            return;
        }

        if (IsSelectedFixed)
        {
            ScheduleFocusValueInput();
            return;
        }

        // 优先延续已有有效值或布局实际测得的整数 du，同步写入后再聚焦全选，方便用户基于现值增减。
        if (TryResolveFixedInitialValue(out var initial))
        {
            _pendingFixedOption = null;
            CommitFixedValueAndMode(initial, option);
        }
        else
        {
            // 若当前节点被折叠或未出图且无可用正数，先在 UI 预切入空输入框，避免 250ms 实时提交空值误报错。
            _pendingFixedOption = option;
            SyncMode();
            SetInputTextSilently("");
            _hasDraft = false;
            SizeModeShell.Classes.Set("invalid", false);
        }

        ScheduleFocusValueInput();
    }

    private bool TryResolveFixedInitialValue(out string normalized)
    {
        if (DuInputPolicy.TryNormalizeWhole(ValueText, out normalized, AllowZero))
        {
            return true;
        }

        if (DuInputPolicy.TryNormalizeWhole(SuggestedValue, out normalized, AllowZero))
        {
            return true;
        }

        normalized = "";
        return false;
    }

    private void ScheduleFocusValueInput()
    {
        FocusValueInput();
        Dispatcher.UIThread.Post(FocusValueInput, DispatcherPriority.Input);
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == OptionsProperty)
        {
            _popup.SetItems(Options);
            SyncMode();
        }
        else if ((e.Property == SelectedOptionProperty || e.Property == FixedValueProperty) && !_committing)
        {
            _pendingFixedOption = null;
            SyncMode();
            RestoreDraft();
        }
        else if (e.Property == ValueTextProperty && (!_hasDraft || _committing))
        {
            RestoreDraft();
        }
        else if (e.Property == UnitTextProperty)
        {
            SizeModeUnitLabel.Text = string.IsNullOrEmpty(UnitText) ? "du" : UnitText;
        }
        else if (e.Property == ModeAutomationNameProperty || e.Property == ValueAutomationNameProperty)
        {
            UpdateAutomationNames();
        }
        else if ((e.Property == IsEnabledProperty || e.Property == IsEffectivelyEnabledProperty) &&
                 !IsEffectivelyEnabled)
        {
            _popup.Hide();
            CancelEdit();
        }
    }

    private void UpdateAutomationNames()
    {
        if (!string.IsNullOrWhiteSpace(ModeAutomationName))
        {
            AutomationProperties.SetName(SizeModeButton, ModeAutomationName);
        }

        var valueName = !string.IsNullOrWhiteSpace(ValueAutomationName) ? ValueAutomationName : ModeAutomationName;
        if (!string.IsNullOrWhiteSpace(valueName))
        {
            AutomationProperties.SetName(SizeModeValueInput, valueName);
        }
    }

    private void SyncMode()
    {
        var fixedMode = IsEffectiveFixed;
        SizeModeValueInput.IsVisible = fixedMode;
        SizeModeUnitLabel.IsVisible  = fixedMode;
        SizeModeDivider.IsVisible    = fixedMode;
        SizeModeLabel.IsVisible      = !fixedMode;
        SizeModeLabel.Text           = EffectiveOption?.Label ?? "";
        if (!fixedMode)
        {
            SizeModeShell.Classes.Set("invalid", false);
        }

        if (_popup.IsOpen)
        {
            _popup.UpdateContainers();
        }
    }

    private void RestoreDraft()
    {
        SetInputTextSilently(_pendingFixedOption is not null ? "" : (ValueText ?? ""));
        _hasDraft = false;
    }

    private void SetInputTextSilently(string text)
    {
        _updatingInput = true;
        try
        {
            SizeModeValueInput.SetCurrentValue(TextBox.TextProperty, text);
        }
        finally
        {
            _updatingInput = false;
        }
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput)
        {
            return;
        }

        var expected = _pendingFixedOption is not null ? "" : (ValueText ?? "");
        _hasDraft = !string.Equals(DraftText, expected, StringComparison.Ordinal);
        SizeModeShell.Classes.Set("invalid", false);
    }

    private void OnShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !IsEffectivelyEnabled || !e.GetCurrentPoint(SizeModeShell).Properties.IsLeftButtonPressed
            || CompositeDropdownPopupController.IsInteractiveDescendant(e.Source, SizeModeShell))
        {
            return;
        }

        if (IsEffectiveFixed)
        {
            FocusValueInput();
        }
        else
        {
            _popup.Show();
        }

        e.Handled = true;
    }

    private void OnValueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            _popup.Show();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            CommitValue();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            _popup.Hide();
            e.Handled = true;
        }
    }

    private void OnValueLostFocus(object? sender, RoutedEventArgs e) => CommitValue();

    private void OnModeKeyDown(object? sender, KeyEventArgs e) => _popup.HandleKeyDown(e);

    private bool IsCurrentMode(StudioPropertyOption? option) =>
        option is not null && EffectiveOption is { } current
                           && string.Equals(option.Value, current.Value, StringComparison.Ordinal);
}
