using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 预设输入文本归一化委托：校验并转换为目标单位/标记字符串。
/// </summary>
internal delegate bool PresetInputNormalizer(string rawText, out string normalized);

/// <summary>
/// 预设数值输入控件通用交互协调器：统一封装壳体点击聚焦、草稿跟踪、提交归一化、回退复原、失活取消与 invalid 样式切换。
/// </summary>
internal sealed class PresetTextInputCoordinator
{
    private readonly Control               _owner;
    private readonly Border                _shell;
    private readonly TextBox               _input;
    private readonly Func<string>          _getDisplayText;
    private readonly PresetInputNormalizer _tryNormalize;
    private readonly Action<string>        _applyNormalizedValue;
    private readonly Action                _onCommitted;
    private readonly Action                _showPopup;
    private readonly Action                _hidePopup;
    private readonly Action                _notifyContextChanged;
    private readonly Action?               _updateOpenPopupContainers;
    private readonly Action<string>?       _onDraftChanged;
    private          bool                  _updatingInput;
    private          bool                  _hasDraft;
    private          bool                  _committing;

    public PresetTextInputCoordinator(
        Control owner,
        Border shell,
        TextBox input,
        Func<string> getDisplayText,
        PresetInputNormalizer tryNormalize,
        Action<string> applyNormalizedValue,
        Action onCommitted,
        Action showPopup,
        Action hidePopup,
        Action notifyContextChanged,
        Action? updateOpenPopupContainers = null,
        Action<string>? onDraftChanged = null)
    {
        _owner                     = owner;
        _shell                     = shell;
        _input                     = input;
        _getDisplayText            = getDisplayText;
        _tryNormalize              = tryNormalize;
        _applyNormalizedValue      = applyNormalizedValue;
        _onCommitted               = onCommitted;
        _showPopup                 = showPopup;
        _hidePopup                 = hidePopup;
        _notifyContextChanged      = notifyContextChanged;
        _updateOpenPopupContainers = updateOpenPopupContainers;
        _onDraftChanged            = onDraftChanged;

        _input.PropertyChanged += OnInputPropertyChanged;
        _owner.PropertyChanged += OnOwnerPropertyChanged;
        _owner.DataContextChanged += (_, _) =>
        {
            _notifyContextChanged();
            CancelEdit();
        };
        _owner.DetachedFromVisualTree += (_, _) =>
        {
            CancelEdit();
            _hidePopup();
        };
    }

    public bool HasDraft => _hasDraft;

    public string DraftText
    {
        get => _input.Text ?? "";
        set => _input.SetCurrentValue(TextBox.TextProperty, value ?? "");
    }

    public bool CommitEdit()
    {
        if (!_owner.IsEffectivelyEnabled)
        {
            CancelEdit();
            return false;
        }

        if (!_hasDraft)
        {
            return false;
        }

        if (!_tryNormalize(DraftText, out var normalized))
        {
            // 先恢复合法显示值再标红，避免 RestoreDraft 中的中间文本变更覆盖 invalid 状态。
            RestoreDraft();
            _shell.Classes.Set("invalid", true);
            return false;
        }

        _committing = true;
        try
        {
            _applyNormalizedValue(normalized);
        }
        finally
        {
            _committing = false;
        }

        RestoreDraft();
        _shell.Classes.Set("invalid", false);
        _onCommitted();
        return true;
    }

    public bool CommitPreset(string presetValue)
    {
        DraftText = presetValue;
        // 即使选中了与当前文本相同的预设，也强制视为一次显式提交以触发 ValueCommitted。
        _hasDraft = true;
        return CommitEdit();
    }

    public void CancelEdit()
    {
        RestoreDraft();
        _shell.Classes.Set("invalid", false);
    }

    public void RestoreDraft()
    {
        var display = _getDisplayText();
        _updatingInput = true;
        try
        {
            _input.SetCurrentValue(TextBox.TextProperty, display);
        }
        finally
        {
            _updatingInput = false;
        }

        _hasDraft = false;
        _onDraftChanged?.Invoke(display);
    }

    public void NotifySourceTextChanged()
    {
        if (!_hasDraft || _committing)
        {
            RestoreDraft();
            _updateOpenPopupContainers?.Invoke();
        }
    }

    public void HandleShellPointerPressed(PointerPressedEventArgs e)
    {
        if (e.Handled || !_owner.IsEffectivelyEnabled || !e.GetCurrentPoint(_shell).Properties.IsLeftButtonPressed
            || CompositeDropdownPopupController.IsInteractiveDescendant(e.Source, _shell))
        {
            return;
        }

        _input.Focus();
        _input.SelectAll();
        e.Handled = true;
    }

    public void HandleInputKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            _showPopup();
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
            _hidePopup();
            e.Handled = true;
        }
    }

    public void HandleInputLostFocus(RoutedEventArgs e) => CommitEdit();

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _updatingInput)
        {
            return;
        }

        var draft = DraftText;
        _hasDraft = !string.Equals(draft, _getDisplayText(), StringComparison.Ordinal);
        _onDraftChanged?.Invoke(draft);
        _shell.Classes.Set("invalid", false);
    }

    private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == InputElement.IsEnabledProperty || e.Property == InputElement.IsEffectivelyEnabledProperty)
            && !_owner.IsEffectivelyEnabled)
        {
            CancelEdit();
            _hidePopup();
        }
    }
}
