using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>
/// 复用型模式切换下拉弹层控制器：统一负责弹层宽度对齐、防异步绑定串台、当前项高亮与键盘关闭/确认。
/// </summary>
internal sealed class ModeDropdownPopupController
{
    private readonly Border                          _shell;
    private readonly Button                          _triggerButton;
    private readonly Flyout                          _flyout;
    private readonly ListBox                         _listBox;
    private readonly Func<StudioPropertyOption?, bool> _isCurrentOption;
    private readonly Action<StudioPropertyOption>    _onOptionChosen;
    private          bool                            _updatingSelection;
    private          long                            _bindingGeneration;
    private          long                            _openedGeneration;

    public ModeDropdownPopupController(
        Border shell,
        Button triggerButton,
        Flyout flyout,
        ListBox listBox,
        Func<StudioPropertyOption?, bool> isCurrentOption,
        Action<StudioPropertyOption> onOptionChosen)
    {
        _shell           = shell;
        _triggerButton   = triggerButton;
        _flyout          = flyout;
        _listBox         = listBox;
        _isCurrentOption = isCurrentOption;
        _onOptionChosen  = onOptionChosen;

        _listBox.SelectionChanged  += OnSelectionChanged;
        _listBox.ContainerPrepared += OnContainerPrepared;
        _flyout.Opening += (_, _) =>
        {
            _openedGeneration = _bindingGeneration;
            if (_shell.Bounds.Width > 0)
            {
                var minWidth = Math.Max(88, Math.Round(_shell.Bounds.Width) - 10);
                _listBox.Width    = double.NaN;
                _listBox.MinWidth = minWidth;
                _listBox.MaxWidth = Math.Max(240, minWidth);
            }

            ClearSelection();
            UpdateContainers();
        };
        _flyout.Closed += (_, _) => ClearSelection();
    }

    public bool IsOpen => _flyout.IsOpen;

    public void SetItems(IReadOnlyList<StudioPropertyOption>? items) => _listBox.ItemsSource = items;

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
            _flyout.Hide();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _listBox.SelectedItem is StudioPropertyOption option)
        {
            _flyout.Hide();
            _onOptionChosen(option);
            e.Handled = true;
        }
    }

    public void UpdateContainers()
    {
        for (var i = 0; i < _listBox.ItemCount; i++)
        {
            if (_listBox.ContainerFromIndex(i) is { } container)
            {
                container.Classes.Set("current", _isCurrentOption(_listBox.Items[i] as StudioPropertyOption));
            }
        }
    }

    public static bool IsInteractiveDescendant(object? source, Visual stopAt) =>
        source is Visual visual && visual.GetSelfAndVisualAncestors()
            .TakeWhile(ancestor => !ReferenceEquals(ancestor, stopAt))
            .Any(ancestor => ancestor is Button or TextBox);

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
        e.Container.Classes.Set("current", _isCurrentOption(e.Container.DataContext as StudioPropertyOption));

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelection || !_flyout.IsOpen || _openedGeneration != _bindingGeneration
            || _listBox.SelectedItem is not StudioPropertyOption option)
        {
            return;
        }

        _flyout.Hide();
        _onOptionChosen(option);
    }
}
