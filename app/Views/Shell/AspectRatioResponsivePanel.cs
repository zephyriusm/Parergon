using Avalonia;
using Avalonia.Controls;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 画幅比例状态条内部各组成槽位。
/// </summary>
public enum AspectRatioSlot
{
    LowerFull,
    LowerCompact,
    CorePhoto,
    CoreSeparator,
    CoreCanvas,
    UpperFull,
    UpperCompact,
}

/// <summary>
/// 画幅比例状态条根据可用宽度自动选择的展示层级。
/// </summary>
public enum AspectRatioDisplayTier
{
    Full,
    CloserSideFull,
    CloserSideCompact,
    CoreOnly,
    CanvasOnly,
}

/// <summary>
/// 单遍测量/排布的自适应画幅比例行面板：
/// 空间充足时完整展示 `less T &lt; T &lt; greater T`；
/// 空间不足时优先仅保留与当前比例相差更近的一侧（`less T &lt; T` 或 `T &lt; greater T`），
/// 更窄时依次退化为省去小数、仅展示 T、或仅展示主尺寸，全程无二次布局抖动。
/// </summary>
public sealed class AspectRatioResponsivePanel : Panel
{
    public static readonly AttachedProperty<AspectRatioSlot> SlotProperty =
        AvaloniaProperty.RegisterAttached<AspectRatioResponsivePanel, Control, AspectRatioSlot>(
            "Slot",
            AspectRatioSlot.CorePhoto);

    public static readonly StyledProperty<bool> HasLowerProperty =
        AvaloniaProperty.Register<AspectRatioResponsivePanel, bool>(nameof(HasLower));

    public static readonly StyledProperty<bool> HasUpperProperty =
        AvaloniaProperty.Register<AspectRatioResponsivePanel, bool>(nameof(HasUpper));

    public static readonly StyledProperty<bool> HasCanvasProperty =
        AvaloniaProperty.Register<AspectRatioResponsivePanel, bool>(nameof(HasCanvas));

    public static readonly StyledProperty<AspectRatioNeighborSide> CloserSideProperty =
        AvaloniaProperty.Register<AspectRatioResponsivePanel, AspectRatioNeighborSide>(
            nameof(CloserSide),
            AspectRatioNeighborSide.None);

    public static readonly StyledProperty<double> ItemSpacingProperty =
        AvaloniaProperty.Register<AspectRatioResponsivePanel, double>(nameof(ItemSpacing), 6d);

    private readonly List<Control> _activeChildren = new(6);

    static AspectRatioResponsivePanel()
    {
        AffectsMeasure<AspectRatioResponsivePanel>(
            HasLowerProperty,
            HasUpperProperty,
            HasCanvasProperty,
            CloserSideProperty,
            ItemSpacingProperty);
        AffectsParentMeasure<AspectRatioResponsivePanel>(SlotProperty);
    }

    public bool HasLower
    {
        get => GetValue(HasLowerProperty);
        set => SetValue(HasLowerProperty, value);
    }

    public bool HasUpper
    {
        get => GetValue(HasUpperProperty);
        set => SetValue(HasUpperProperty, value);
    }

    public bool HasCanvas
    {
        get => GetValue(HasCanvasProperty);
        set => SetValue(HasCanvasProperty, value);
    }

    public AspectRatioNeighborSide CloserSide
    {
        get => GetValue(CloserSideProperty);
        set => SetValue(CloserSideProperty, value);
    }

    public double ItemSpacing
    {
        get => GetValue(ItemSpacingProperty);
        set => SetValue(ItemSpacingProperty, value);
    }

    /// <summary>当前排布实际生效的展示层级（供自动化测试验证自适应降级行为）。</summary>
    public AspectRatioDisplayTier ActiveDisplayTier
    {
        get;
        private set;
    } = AspectRatioDisplayTier.Full;

    /// <summary>当前排布是否展示了左侧（更窄）邻近比例。</summary>
    public bool IsLowerSlotShown
    {
        get;
        private set;
    }

    /// <summary>当前排布是否展示了右侧（更宽）邻近比例。</summary>
    public bool IsUpperSlotShown
    {
        get;
        private set;
    }

    public static AspectRatioSlot GetSlot(Control element) => element.GetValue(SlotProperty);

    public static void SetSlot(Control element, AspectRatioSlot value) => element.SetValue(SlotProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var slots     = MapSlots();
        var unconstrained = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (var child in Children)
        {
            child.Measure(unconstrained);
        }

        var spacing = Math.Max(0d, ItemSpacing);
        var limit   = double.IsFinite(availableSize.Width) ? availableSize.Width + 0.5d : double.PositiveInfinity;

        Span<AspectRatioSlot> planBuffer = stackalloc AspectRatioSlot[6];

        // 1. 完整双侧：less T (x.xx) < T < greater T (x.xx)
        var count = BuildFullPlan(planBuffer, HasLower, HasUpper, HasCanvas);
        if (TrySelectPlan(planBuffer[..count], slots, spacing, limit, AspectRatioDisplayTier.Full, out var size))
        {
            return ClampToAvailable(size, availableSize);
        }

        // 2. 空间不足时优先仅展示相差更近的一侧（带小数）
        if (HasLower && HasUpper)
        {
            var keepLower = CloserSide != AspectRatioNeighborSide.Upper;
            count = BuildSingleSidePlan(planBuffer, keepLower, compactNeighbor: false, HasCanvas);
            if (TrySelectPlan(planBuffer[..count], slots, spacing, limit, AspectRatioDisplayTier.CloserSideFull, out size))
            {
                return ClampToAvailable(size, availableSize);
            }
        }

        // 3. 进一步压缩：仅保留相差近的一侧且省略邻居小数括号（如 "7:5 < T"）
        if (HasLower || HasUpper)
        {
            var keepLower = HasLower && (CloserSide == AspectRatioNeighborSide.Lower || !HasUpper);
            count = BuildSingleSidePlan(planBuffer, keepLower, compactNeighbor: true, HasCanvas);
            if (TrySelectPlan(planBuffer[..count], slots, spacing, limit, AspectRatioDisplayTier.CloserSideCompact, out size))
            {
                return ClampToAvailable(size, availableSize);
            }
        }

        // 4. 仅展示 T（照片与成片双段）
        count = BuildCorePlan(planBuffer, HasCanvas);
        if (TrySelectPlan(planBuffer[..count], slots, spacing, limit, AspectRatioDisplayTier.CoreOnly, out size))
        {
            return ClampToAvailable(size, availableSize);
        }

        // 5. 极端窄幅兜底：仅保留主尺寸（有成片保留成片，否则保留照片）
        planBuffer[0] = HasCanvas ? AspectRatioSlot.CoreCanvas : AspectRatioSlot.CorePhoto;
        TrySelectPlan(planBuffer[..1], slots, spacing, double.PositiveInfinity, AspectRatioDisplayTier.CanvasOnly, out size);
        return ClampToAvailable(size, availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var spacing = Math.Max(0d, ItemSpacing);
        var height  = Math.Max(0d, finalSize.Height);

        // 先将所有非活动槽位收拢为 0x0（配合 ClipToBounds="True" 保证零绘制、零命中）。
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!_activeChildren.Contains(child))
            {
                child.Arrange(default);
            }
        }

        var x = 0d;
        for (var i = 0; i < _activeChildren.Count; i++)
        {
            var child = _activeChildren[i];
            var w     = Math.Min(child.DesiredSize.Width, Math.Max(0d, finalSize.Width - x));
            var h     = Math.Min(child.DesiredSize.Height, height);
            var y     = (height - h) * 0.5d;
            child.Arrange(new Rect(x, y, w, h));
            x += w + spacing;
        }

        return finalSize;
    }

    private Control?[] MapSlots()
    {
        var map = new Control?[7];
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            var index = (int)GetSlot(child);
            if ((uint)index < (uint)map.Length)
            {
                map[index] = child;
            }
        }

        return map;
    }

    private bool TrySelectPlan(
        ReadOnlySpan<AspectRatioSlot> plan,
        Control?[] slots,
        double spacing,
        double maxWidth,
        AspectRatioDisplayTier tier,
        out Size measuredSize)
    {
        var totalWidth = 0d;
        var maxHeight  = 0d;
        var itemCount  = 0;

        for (var i = 0; i < plan.Length; i++)
        {
            var child = slots[(int)plan[i]];
            if (child is null)
            {
                continue;
            }

            if (itemCount > 0)
            {
                totalWidth += spacing;
            }

            totalWidth += child.DesiredSize.Width;
            maxHeight   = Math.Max(maxHeight, child.DesiredSize.Height);
            itemCount++;
        }

        if (totalWidth > maxWidth)
        {
            measuredSize = default;
            return false;
        }

        _activeChildren.Clear();
        var lowerShown = false;
        var upperShown = false;
        for (var i = 0; i < plan.Length; i++)
        {
            var slot  = plan[i];
            var child = slots[(int)slot];
            if (child is null)
            {
                continue;
            }

            _activeChildren.Add(child);
            if (slot is AspectRatioSlot.LowerFull or AspectRatioSlot.LowerCompact)
            {
                lowerShown = true;
            }
            else if (slot is AspectRatioSlot.UpperFull or AspectRatioSlot.UpperCompact)
            {
                upperShown = true;
            }
        }

        ActiveDisplayTier = tier;
        IsLowerSlotShown  = lowerShown;
        IsUpperSlotShown  = upperShown;
        measuredSize      = new Size(totalWidth, maxHeight);
        return true;
    }

    private static int BuildFullPlan(Span<AspectRatioSlot> buffer, bool hasLower, bool hasUpper, bool hasCanvas)
    {
        var n = 0;
        if (hasLower)
        {
            buffer[n++] = AspectRatioSlot.LowerFull;
        }

        n += WriteCoreSlots(buffer[n..], hasCanvas);
        if (hasUpper)
        {
            buffer[n++] = AspectRatioSlot.UpperFull;
        }

        return n;
    }

    private static int BuildSingleSidePlan(
        Span<AspectRatioSlot> buffer,
        bool keepLower,
        bool compactNeighbor,
        bool hasCanvas)
    {
        var n = 0;
        if (keepLower)
        {
            buffer[n++] = compactNeighbor ? AspectRatioSlot.LowerCompact : AspectRatioSlot.LowerFull;
            n += WriteCoreSlots(buffer[n..], hasCanvas);
        }
        else
        {
            n += WriteCoreSlots(buffer[n..], hasCanvas);
            buffer[n++] = compactNeighbor ? AspectRatioSlot.UpperCompact : AspectRatioSlot.UpperFull;
        }

        return n;
    }

    private static int BuildCorePlan(Span<AspectRatioSlot> buffer, bool hasCanvas) =>
        WriteCoreSlots(buffer, hasCanvas);

    private static int WriteCoreSlots(Span<AspectRatioSlot> buffer, bool hasCanvas)
    {
        var n = 0;
        buffer[n++] = AspectRatioSlot.CorePhoto;
        if (hasCanvas)
        {
            buffer[n++] = AspectRatioSlot.CoreSeparator;
            buffer[n++] = AspectRatioSlot.CoreCanvas;
        }

        return n;
    }

    private static Size ClampToAvailable(Size desired, Size available)
    {
        var w = double.IsFinite(available.Width) ? Math.Min(desired.Width, Math.Max(0d, available.Width)) : desired.Width;
        var h = double.IsFinite(available.Height) ? Math.Min(desired.Height, Math.Max(0d, available.Height)) : desired.Height;
        return new Size(w, h);
    }
}
