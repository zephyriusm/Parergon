using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 复合输入控件下拉弹层宽度对齐策略。
/// </summary>
internal enum CompositeDropdownWidthMode
{
    /// <summary>保持与壳体对齐的固定宽度（适用于预设数值列表）。</summary>
    FixedToShell,

    /// <summary>以壳体宽度为下限自适应展开，允许较长模式名称完整显示。</summary>
    AdaptiveMinToShell
}

/// <summary>
/// 复合输入下拉弹层的非泛型视图辅助工具。
/// </summary>
internal static class CompositeDropdownPopupController
{
    /// <summary>判定交互源是否位于当前壳体内部的独立交互控件（按钮或输入框）上。</summary>
    public static bool IsInteractiveDescendant(object? source, Visual stopAt) =>
        source is Visual visual && visual.GetSelfAndVisualAncestors()
            .TakeWhile(ancestor => !ReferenceEquals(ancestor, stopAt))
            .Any(ancestor => ancestor is Button or TextBox);
}

/// <summary>
/// 通用复合下拉弹层控制器：统一负责宽度对齐、绑定代际防串台、当前项高亮、可选滚动定位与键盘确认/关闭。
/// </summary>
internal sealed class CompositeDropdownPopupController<TItem> where TItem : class
{
    private readonly Border                     _shell;
    private readonly Button                     _triggerButton;
    private readonly Flyout                     _flyout;
    private readonly ListBox                    _listBox;
    private readonly Func<TItem?, bool>         _isCurrentItem;
    private readonly Action<TItem>              _onItemChosen;
    private readonly CompositeDropdownWidthMode _widthMode;
    private readonly bool                       _scrollCurrentIntoView;
    private readonly Action?                    _onEscape;
    private          bool                       _updatingSelection;
    private          long                       _bindingGeneration;
    private          long                       _openedGeneration;

    public CompositeDropdownPopupController(
        Border shell,
        Button triggerButton,
        Flyout flyout,
        ListBox listBox,
        Func<TItem?, bool> isCurrentItem,
        Action<TItem> onItemChosen,
        CompositeDropdownWidthMode widthMode = CompositeDropdownWidthMode.AdaptiveMinToShell,
        bool scrollCurrentIntoView = false,
        Action? onEscape = null)
    {
        _shell                 = shell;
        _triggerButton         = triggerButton;
        _flyout                = flyout;
        _listBox               = listBox;
        _isCurrentItem         = isCurrentItem;
        _onItemChosen          = onItemChosen;
        _widthMode             = widthMode;
        _scrollCurrentIntoView = scrollCurrentIntoView;
        _onEscape              = onEscape;

        _listBox.SelectionChanged  += OnSelectionChanged;
        _listBox.ContainerPrepared += OnContainerPrepared;
        _flyout.Opening += (_, _) =>
        {
            _openedGeneration = _bindingGeneration;
            ApplyWidthPolicy();
            ClearSelection();
            UpdateContainers();
        };
        _flyout.Closed += (_, _) => ClearSelection();
    }

    public bool IsOpen => _flyout.IsOpen;

    public void SetItems(IReadOnlyList<TItem>? items) => _listBox.ItemsSource = items;

    public void Show() => _flyout.ShowAt(_triggerButton);

    public void Hide() => _flyout.Hide();

    public void NotifyContextChanged()
    {
        _bindingGeneration++;
        _flyout.Hide();
    }

    public void HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _onEscape?.Invoke();
            _flyout.Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _listBox.SelectedItem is TItem item)
        {
            _flyout.Hide();
            _onItemChosen(item);
            e.Handled = true;
        }
    }

    public void UpdateContainers()
    {
        TItem? matchedItem = null;
        for (var i = 0; i < _listBox.ItemCount; i++)
        {
            var item      = _listBox.Items[i] as TItem;
            var isCurrent = _isCurrentItem(item);
            if (isCurrent && matchedItem is null && item is not null)
            {
                matchedItem = item;
            }

            if (_listBox.ContainerFromIndex(i) is { } container)
            {
                container.Classes.Set("current", isCurrent);
            }
        }

        if (_scrollCurrentIntoView && matchedItem is not null)
        {
            _listBox.ScrollIntoView(matchedItem);
        }
    }

    private void ApplyWidthPolicy()
    {
        if (_shell.Bounds.Width <= 0)
        {
            return;
        }

        var width = Math.Max(88, Math.Round(_shell.Bounds.Width) - 10);
        if (_widthMode == CompositeDropdownWidthMode.FixedToShell)
        {
            _listBox.Width    = width;
            _listBox.MinWidth = width;
        }
        else
        {
            _listBox.Width    = double.NaN;
            _listBox.MinWidth = width;
            _listBox.MaxWidth = Math.Max(240, width);
        }
    }

    private void ClearSelection()
    {
        _updatingSelection = true;
        try
        {
            _listBox.SelectedItem = null;
        }
        finally
        {
            _updatingSelection = false;
        }
    }

    private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e) =>
        e.Container.Classes.Set("current", _isCurrentItem(e.Container.DataContext as TItem));

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelection || !_flyout.IsOpen || _openedGeneration != _bindingGeneration
            || _listBox.SelectedItem is not TItem item)
        {
            return;
        }

        _flyout.Hide();
        _onItemChosen(item);
    }
}
