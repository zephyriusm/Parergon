namespace Parergon.App.Models.Rendering.Containers;

public enum LayoutAxisSizeMode
{
    Fixed,
    Content,
    Fill
}

public enum LayoutLengthReference
{
    Du,
    ParentWidth,
    ParentHeight,
    PhotoWidth,
    PhotoHeight
}

public enum LayoutContainerKind
{
    Stack,
    Grid
}

public enum LayoutStackDirection
{
    Horizontal,
    Vertical
}

public enum LayoutAlignment
{
    Start,
    Center,
    End,
    Stretch,
    SpaceBetween
}

public enum LayoutOverflow
{
    Clip,
    Visible
}

public enum LayoutEmptyBehavior
{
    Collapse,
    Keep
}

public enum LayoutLeafKind
{
    Content,
    Spacer,
    Rule
}

public sealed record LayoutLength(double Value, LayoutLengthReference Reference = LayoutLengthReference.Du);

public sealed record LayoutAxisSize
{
    public LayoutAxisSizeMode Mode
    {
        get;
        init;
    } = LayoutAxisSizeMode.Content;

    public LayoutLength? Length
    {
        get;
        init;
    }

    public double Minimum
    {
        get;
        init;
    }

    public double Maximum
    {
        get;
        init;
    } = double.PositiveInfinity;

    public LayoutLength? MinimumLength
    {
        get;
        init;
    }

    public LayoutLength? MaximumLength
    {
        get;
        init;
    }

    public double Weight
    {
        get;
        init;
    } = 1;

    public static LayoutAxisSize Fixed(double value) => Fixed(new LayoutLength(value));

    public static LayoutAxisSize Fixed(LayoutLength length) =>
        new() { Mode = LayoutAxisSizeMode.Fixed, Length = length };

    public static LayoutAxisSize Content(double min = 0, double max = double.PositiveInfinity) =>
        new() { Mode = LayoutAxisSizeMode.Content, Minimum = min, Maximum = max };

    public static LayoutAxisSize Fill(double weight = 1, double min = 0, double max = double.PositiveInfinity) =>
        new() { Mode = LayoutAxisSizeMode.Fill, Weight = weight, Minimum = min, Maximum = max };
}

/// <summary>
/// Evaluated layout input, separate from the persistent template schema. A root
/// has no size: child sizes belong to slots and the root receives Placement constraints.
/// </summary>
public abstract record LayoutNode(string Id)
{
    public bool Enabled
    {
        get;
        init;
    } = true;

    public bool Visible
    {
        get;
        init;
    } = true;

    public LayoutEmptyBehavior EmptyBehavior
    {
        get;
        init;
    } = LayoutEmptyBehavior.Collapse;
}

public sealed record LayoutLeaf(string Id, LayoutLeafKind Kind = LayoutLeafKind.Content) : LayoutNode(Id)
{
    public double? IntrinsicAspectRatio
    {
        get;
        init;
    }
}

public enum LayoutSeparatorKind
{
    Line,
    Dot,
    Cross,
    Glyph
}

public sealed record LayoutSeparator(double NaturalMainSize, double? CrossSize = null)
{
    public LayoutSeparatorKind Kind
    {
        get;
        init;
    } = LayoutSeparatorKind.Line;

    public LayoutLength? CrossLength
    {
        get;
        init;
    }

    public double? ShortSideRatio
    {
        get;
        init;
    }
}

public sealed record LayoutContainer(string Id) : LayoutNode(Id)
{
    public LayoutContainerKind Kind
    {
        get;
        init;
    } = LayoutContainerKind.Stack;

    public LayoutStackDirection Direction
    {
        get;
        init;
    } = LayoutStackDirection.Horizontal;

    public double Gap
    {
        get;
        init;
    }

    public double? RowGap
    {
        get;
        init;
    }

    public double? ColumnGap
    {
        get;
        init;
    }

    public DuInsets Padding
    {
        get;
        init;
    } = DuInsets.Zero;

    /// <summary>容器内描边宽度（du），与 Padding 一并计入容器内容内缩占位。</summary>
    public double BorderWidth
    {
        get;
        init;
    }

    internal DuInsets ContentInset => BorderWidth > 0
        ? new DuInsets(Padding.Left + BorderWidth, Padding.Top + BorderWidth,
            Padding.Right + BorderWidth, Padding.Bottom + BorderWidth)
        : Padding;

    public LayoutAlignment MainAlignment
    {
        get;
        init;
    } = LayoutAlignment.Start;

    public LayoutAlignment CrossAlignment
    {
        get;
        init;
    } = LayoutAlignment.Center;

    public LayoutOverflow Overflow
    {
        get;
        init;
    } = LayoutOverflow.Clip;

    public IReadOnlyList<LayoutAxisSize> Rows
    {
        get;
        init;
    } = [];

    public IReadOnlyList<LayoutAxisSize> Columns
    {
        get;
        init;
    } = [];

    public IReadOnlyList<LayoutChildSlot> Children
    {
        get;
        init;
    } = [];

    public LayoutSeparator? Separator
    {
        get;
        init;
    }
}

public sealed record LayoutChildSlot(LayoutNode Node)
{
    public LayoutAxisSize Width
    {
        get;
        init;
    } = LayoutAxisSize.Content();

    public LayoutAxisSize Height
    {
        get;
        init;
    } = LayoutAxisSize.Content();

    public int Row
    {
        get;
        init;
    }

    public int Column
    {
        get;
        init;
    }

    public LayoutAlignment? HorizontalAlignment
    {
        get;
        init;
    }

    public LayoutAlignment? VerticalAlignment
    {
        get;
        init;
    }
}

public sealed record LayoutLeafMeasurement(DuSize NaturalSize, bool HasContent = true);

public interface ILayoutLeafMeasurer
{
    LayoutLeafMeasurement Measure(LayoutLeaf leaf);
}

public sealed class ContainerMeasurement
{
    internal ContainerMeasurement(MeasuredLayoutNode root)
    {
        Root = root;
    }

    internal MeasuredLayoutNode Root
    {
        get;
    }

    public DuSize DesiredSize        => Root.Size;
    public bool   HasLayoutContent   => Root.HasLayoutContent;
    public bool   HasSemanticContent => Root.HasSemanticContent;
}

public sealed record LayoutBox(
    string NodeId,
    DuRect Bounds,
    DuRect ContentBounds,
    DuRect Clip,
    IReadOnlyList<LayoutBox> Children,
    IReadOnlyList<DuRect> Separators)
{
    public bool Participates
    {
        get;
        init;
    } = true;

    public double BorderWidth
    {
        get;
        init;
    }

    public DuRect VisibleBounds => Bounds.Intersect(Clip);
    public bool   HasArea       => Participates && VisibleBounds.HasArea;

    /// <summary>
    /// 解析带线框容器的实际外框绘制边界：以内容区（扣除 BorderWidth）受父容器 Clip 裁剪后的范围作为框线内沿下限，
    /// 向外增厚 BorderWidth 并钳位在当前信息栏/画布物理边界 <paramref name="placementClip"/> 内，
    /// 保持内容 Clip 策略不变的同时避免线框被父容器裁切消失。
    /// </summary>
    public DuRect ResolveBorderOuterBounds(DuRect placementClip)
    {
        if (BorderWidth <= 0 || !Bounds.HasArea || !Clip.HasArea || !placementClip.HasArea)
        {
            return VisibleBounds.Intersect(placementClip);
        }

        var inner        = Bounds.Inset(DuInsets.Uniform(BorderWidth));
        var clippedInner = inner.Intersect(Clip);
        if (!clippedInner.HasArea)
        {
            return VisibleBounds.Intersect(placementClip);
        }

        var expanded = new DuRect(
            clippedInner.X - BorderWidth,
            clippedInner.Y - BorderWidth,
            clippedInner.Width + 2 * BorderWidth,
            clippedInner.Height + 2 * BorderWidth);
        return expanded.Intersect(placementClip);
    }
}

internal sealed record MeasuredLayoutNode(
    LayoutNode Node,
    DuSize Size,
    bool Participates,
    bool HasLayoutContent,
    bool HasSemanticContent,
    bool IsSeparatorBarrier,
    IReadOnlyList<MeasuredLayoutChild> Children,
    IReadOnlyList<double> ColumnSizes,
    IReadOnlyList<double> RowSizes,
    IReadOnlyList<double> Gaps);

internal sealed record MeasuredLayoutChild(LayoutChildSlot Slot, MeasuredLayoutNode Node);
