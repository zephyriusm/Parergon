using Avalonia;
using Avalonia.Controls;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 底部状态栏三段槽位定义：左侧状态/诊断、中间居中画幅比例、右侧模板/上下文摘要。
/// </summary>
public enum StatusBarSlot
{
    Left,
    Center,
    Right,
}

/// <summary>
/// 底部状态栏三段自适应布局面板：
/// 在保持 27px 单行几何恒定的前提下，空间充足时将中间模块精确居中；
/// 空间受限时为左侧与右侧保留安全预算，并将精确剩余宽度传递给中间自适应控件，绝不重叠或溢出。
/// </summary>
public sealed class StatusBarThreeSlotPanel : Panel
{
    public static readonly AttachedProperty<StatusBarSlot> SlotProperty =
        AvaloniaProperty.RegisterAttached<StatusBarThreeSlotPanel, Control, StatusBarSlot>(
            "Slot",
            StatusBarSlot.Left);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<StatusBarThreeSlotPanel, double>(nameof(ColumnSpacing), 12d);

    public static readonly StyledProperty<double> MinLeftWidthProperty =
        AvaloniaProperty.Register<StatusBarThreeSlotPanel, double>(nameof(MinLeftWidth), 180d);

    private double _lastLeftNaturalWidth;
    private double _lastCenterWidth;
    private double _lastRightWidth;

    static StatusBarThreeSlotPanel()
    {
        AffectsMeasure<StatusBarThreeSlotPanel>(ColumnSpacingProperty, MinLeftWidthProperty);
        AffectsParentMeasure<StatusBarThreeSlotPanel>(SlotProperty);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double MinLeftWidth
    {
        get => GetValue(MinLeftWidthProperty);
        set => SetValue(MinLeftWidthProperty, value);
    }

    public static StatusBarSlot GetSlot(Control element) => element.GetValue(SlotProperty);

    public static void SetSlot(Control element, StatusBarSlot value) => element.SetValue(SlotProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (left, center, right) = ResolveVisibleSlots();
        var spacing = Math.Max(0d, ColumnSpacing);
        var maxH    = 0d;

        if (center is null)
        {
            // 中间模块隐藏时，完全退化为原两列 (Left=*, Right=Auto) 行为。
            var rightW = 0d;
            if (right is not null)
            {
                right.Measure(availableSize);
                rightW = right.DesiredSize.Width;
                maxH   = Math.Max(maxH, right.DesiredSize.Height);
            }

            var leftW = 0d;
            if (left is not null)
            {
                var leftAvail = double.IsFinite(availableSize.Width)
                    ? Math.Max(0d, availableSize.Width - rightW - (right is not null ? spacing : 0d))
                    : availableSize.Width;
                left.Measure(new Size(leftAvail, availableSize.Height));
                leftW = left.DesiredSize.Width;
                maxH  = Math.Max(maxH, left.DesiredSize.Height);
            }

            _lastLeftNaturalWidth = leftW;
            _lastCenterWidth      = 0d;
            _lastRightWidth       = rightW;

            var totalW = leftW + rightW + (left is not null && right is not null ? spacing : 0d);
            return new Size(double.IsFinite(availableSize.Width) ? Math.Min(totalW, availableSize.Width) : totalW, maxH);
        }

        if (!double.IsFinite(availableSize.Width))
        {
            var leftNaturalUnconstrained = MeasureWidth(left, double.PositiveInfinity, availableSize.Height, ref maxH);
            var centerUnconstrained      = MeasureWidth(center, double.PositiveInfinity, availableSize.Height, ref maxH);
            var rightUnconstrained       = MeasureWidth(right, double.PositiveInfinity, availableSize.Height, ref maxH);

            _lastLeftNaturalWidth = leftNaturalUnconstrained;
            _lastCenterWidth      = centerUnconstrained;
            _lastRightWidth       = rightUnconstrained;

            var gaps = (left is not null ? 1 : 0) + (right is not null ? 1 : 0);
            return new Size(leftNaturalUnconstrained + centerUnconstrained + rightUnconstrained + gaps * spacing, maxH);
        }

        var totalAvail = Math.Max(0d, availableSize.Width);
        var gapCount   = (left is not null ? 1 : 0) + (right is not null ? 1 : 0);
        var totalGaps  = gapCount * spacing;

        // 1. 测量右侧摘要（右侧文本有 MaxWidth 保护，先定宽）。
        var rightCap = Math.Max(0d, totalAvail * 0.45d);
        var rightWidth = right is not null
            ? Math.Min(MeasureWidth(right, rightCap, availableSize.Height, ref maxH), rightCap)
            : 0d;

        // 2. 探测左侧自然需求宽度，并为左侧预留合理保护空间（避免挤压报错按钮与导出进度条）。
        var leftNatural = left is not null
            ? MeasureWidth(left, double.PositiveInfinity, availableSize.Height, ref maxH)
            : 0d;
        var leftReserve = left is not null
            ? Math.Min(leftNatural, Math.Max(MinLeftWidth, totalAvail * 0.28d))
            : 0d;

        // 3. 将精确剩余宽度传给中间自适应模块，使其一次性决定展示层级（双侧 / 仅近侧 / 紧凑 / 核心）。
        var centerBudget = Math.Max(0d, totalAvail - rightWidth - leftReserve - totalGaps);
        center.Measure(new Size(centerBudget, availableSize.Height));
        var centerWidth = Math.Min(center.DesiredSize.Width, centerBudget);
        maxH = Math.Max(maxH, center.DesiredSize.Height);

        // 4. 以最终剩余空间重新测量左侧，保证省略号和诊断按钮在最终槽宽内精确排布。
        var leftFinalBudget = Math.Max(0d, totalAvail - rightWidth - centerWidth - totalGaps);
        if (left is not null)
        {
            left.Measure(new Size(leftFinalBudget, availableSize.Height));
            maxH = Math.Max(maxH, left.DesiredSize.Height);
        }

        _lastLeftNaturalWidth = leftNatural;
        _lastCenterWidth      = centerWidth;
        _lastRightWidth       = rightWidth;

        return new Size(totalAvail, maxH);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (left, center, right) = ResolveVisibleSlots();
        var spacing = Math.Max(0d, ColumnSpacing);
        var width   = Math.Max(0d, finalSize.Width);
        var height  = Math.Max(0d, finalSize.Height);

        if (center is null)
        {
            var rightW = right is not null ? Math.Min(right.DesiredSize.Width, width) : 0d;
            var rightX = Math.Max(0d, width - rightW);
            var leftW  = left is not null ? Math.Max(0d, rightX - (right is not null ? spacing : 0d)) : 0d;

            left?.Arrange(new Rect(0d, 0d, leftW, height));
            right?.Arrange(new Rect(rightX, 0d, rightW, height));
            return finalSize;
        }

        var rightWidth  = right is not null ? Math.Min(_lastRightWidth, width) : 0d;
        var rightStartX = Math.Max(0d, width - rightWidth);
        var rightGap    = right is not null ? spacing : 0d;
        var leftGap     = left is not null ? spacing : 0d;

        var maxCenterWidth = Math.Max(0d, rightStartX - rightGap);
        var centerWidth    = Math.Min(_lastCenterWidth, maxCenterWidth);
        var centerMaxX     = Math.Max(0d, rightStartX - rightGap - centerWidth);

        // 优先几何居中；若左侧或右侧需要更多空间则平滑避让，绝不发生重叠。
        var idealCenterX = (width - centerWidth) * 0.5d;
        var leftDesiredEnd = left is not null
            ? Math.Min(_lastLeftNaturalWidth, Math.Max(0d, centerMaxX - leftGap)) + leftGap
            : 0d;
        var minCenterX = Math.Min(leftDesiredEnd, centerMaxX);
        var centerX    = Math.Clamp(idealCenterX, minCenterX, centerMaxX);
        var leftWidth  = left is not null ? Math.Max(0d, centerX - leftGap) : 0d;

        left?.Arrange(new Rect(0d, 0d, leftWidth, height));
        center.Arrange(new Rect(centerX, 0d, centerWidth, height));
        right?.Arrange(new Rect(rightStartX, 0d, rightWidth, height));

        return finalSize;
    }

    private (Control? Left, Control? Center, Control? Right) ResolveVisibleSlots()
    {
        Control? left   = null;
        Control? center = null;
        Control? right  = null;

        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.IsVisible)
            {
                continue;
            }

            switch (GetSlot(child))
            {
                case StatusBarSlot.Left:
                    left ??= child;
                    break;
                case StatusBarSlot.Center:
                    center ??= child;
                    break;
                case StatusBarSlot.Right:
                    right ??= child;
                    break;
            }
        }

        return (left, center, right);
    }

    private static double MeasureWidth(Control? control, double availableWidth, double availableHeight, ref double maxHeight)
    {
        if (control is null)
        {
            return 0d;
        }

        control.Measure(new Size(availableWidth, availableHeight));
        maxHeight = Math.Max(maxHeight, control.DesiredSize.Height);
        return control.DesiredSize.Width;
    }
}
