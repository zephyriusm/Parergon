using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 为工作区侧栏 <see cref="GridSplitter"/> 提供双击复位默认宽度行为；
/// 在 Tunnel 阶段拦截第二次左键按下，避免触发多余拖拽。
/// </summary>
public sealed class GridSplitterResetBehavior : AvaloniaObject
{
    public static readonly AttachedProperty<int> TargetColumnIndexProperty =
        AvaloniaProperty.RegisterAttached<GridSplitterResetBehavior, GridSplitter, int>("TargetColumnIndex", -1);

    public static readonly AttachedProperty<double> DefaultWidthProperty =
        AvaloniaProperty.RegisterAttached<GridSplitterResetBehavior, GridSplitter, double>("DefaultWidth", double.NaN);

    static GridSplitterResetBehavior()
    {
        DefaultWidthProperty.Changed.AddClassHandler<GridSplitter>((splitter, _) => UpdateSubscription(splitter));
        TargetColumnIndexProperty.Changed.AddClassHandler<GridSplitter>((splitter, _) => UpdateSubscription(splitter));
    }

    public static int GetTargetColumnIndex(GridSplitter splitter) => splitter.GetValue(TargetColumnIndexProperty);

    public static void SetTargetColumnIndex(GridSplitter splitter, int value) =>
        splitter.SetValue(TargetColumnIndexProperty, value);

    public static double GetDefaultWidth(GridSplitter splitter) => splitter.GetValue(DefaultWidthProperty);

    public static void SetDefaultWidth(GridSplitter splitter, double value) =>
        splitter.SetValue(DefaultWidthProperty, value);

    private static void UpdateSubscription(GridSplitter splitter)
    {
        splitter.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        var defaultWidth = GetDefaultWidth(splitter);
        if (GetTargetColumnIndex(splitter) >= 0 && double.IsFinite(defaultWidth) && defaultWidth > 0d)
        {
            splitter.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        }
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not GridSplitter { IsEffectivelyEnabled: true, Parent: Grid grid } splitter
            || e.ClickCount != 2
            || !e.GetCurrentPoint(splitter).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var columnIndex  = GetTargetColumnIndex(splitter);
        var defaultWidth = GetDefaultWidth(splitter);
        if (columnIndex < 0 || columnIndex >= grid.ColumnDefinitions.Count
                            || !double.IsFinite(defaultWidth) || defaultWidth <= 0d)
        {
            return;
        }

        var column  = grid.ColumnDefinitions[columnIndex];
        var clamped = Math.Clamp(defaultWidth, column.MinWidth, column.MaxWidth);
        column.Width = new GridLength(clamped, GridUnitType.Pixel);
        e.Handled    = true;
    }
}
