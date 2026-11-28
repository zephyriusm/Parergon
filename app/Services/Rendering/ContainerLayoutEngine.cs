using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Managed layout in photo-normalized du. Leaves are evaluated once before
/// measurement; arrangement consumes the captured tree without measuring text,
/// looking up resources, or changing the design to fit the available space.
/// </summary>
public sealed class ContainerLayoutEngine
{
    public ContainerMeasurement Measure(
        LayoutContainer root,
        LayoutMeasureContext context,
        ILayoutLeafMeasurer measurer)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(measurer);
        ValidateSize(context.PhotoSize, "context.photoSize", allowZero: false);
        ValidateConstraint(context.Width, "context.width");
        ValidateConstraint(context.Height, "context.height");
        ValidateTree(root, "root", new HashSet<string>(StringComparer.Ordinal),
            new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance),
            new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance));
        var prepared = Prepare(root, "root", measurer);
        return new ContainerMeasurement(new AxisResolver(prepared, context.PhotoSize,
            width => width ? context.Width : context.Height, "root").BuildMeasurement());
    }

    public LayoutBox Arrange(ContainerMeasurement measurement, DuRect bounds, DuRect hardClip)
    {
        ArgumentNullException.ThrowIfNull(measurement);
        ValidateRect(bounds, "bounds");
        ValidateRect(hardClip, "hardClip");
        return ArrangeNode(measurement.Root, bounds, hardClip);
    }

    private static PreparedNode Prepare(LayoutNode node, string path, ILayoutLeafMeasurer measurer)
    {
        if (!node.Enabled || !node.Visible)
        {
            return new PreparedNode(node, DuSize.Zero, false, false, true, []);
        }

        if (node is LayoutLeaf leaf)
        {
            var value = measurer.Measure(leaf)
                        ?? throw new ContainerLayoutException(path, "Leaf measurement cannot be null.");
            ValidateSize(value.NaturalSize, path + ".naturalSize", allowZero: true);
            var semantic = leaf.Kind == LayoutLeafKind.Content && value.HasContent;
            var participates = semantic || leaf.Kind != LayoutLeafKind.Content
                                        || leaf.EmptyBehavior == LayoutEmptyBehavior.Keep;
            return new PreparedNode(node, value.NaturalSize, participates, semantic, !semantic, []);
        }

        var container = (LayoutContainer)node;
        var children = container.Children.Select((slot, index) => new PreparedChild(slot,
            Prepare(slot.Node, $"{path}.children[{index}].{slot.Node.Id}", measurer))).ToArray();
        var hasSemantic = children.Any(child => child.Node.HasSemanticContent);
        return new PreparedNode(node, DuSize.Zero,
            children.Any(child => child.Node.Participates) || node.EmptyBehavior == LayoutEmptyBehavior.Keep,
            hasSemantic, !hasSemantic, children);
    }

    // Dimension queries form a dependency graph. Each node axis and Grid track
    // is evaluated once; a back edge is diagnosed instead of seeking a fixed point.
    private sealed class AxisResolver
    {
        private readonly PreparedNode               _prepared;
        private readonly DuSize                     _photo;
        private readonly Func<bool, AxisConstraint> _constraint;
        private readonly string                     _path;
        private readonly PreparedChild[]            _children;
        private readonly double[]                   _dimensions            = new double[2];
        private readonly EvaluationState[]          _dimensionStates       = new EvaluationState[2];
        private readonly double[][]                 _tracks                = [[], []];
        private readonly EvaluationState[][]        _trackStates           = [[], []];
        private readonly EvaluationState[]          _trackAllocationStates = new EvaluationState[2];
        private          AxisResolver[]?            _childResolvers;
        private          double[]?                  _mainSizes;
        private          double?                    _resolvedSeparatorMainSize;
        private          EvaluationState            _mainState;

        public AxisResolver(PreparedNode prepared, DuSize photo, Func<bool, AxisConstraint> constraint, string path)
        {
            _prepared   = prepared;
            _photo      = photo;
            _constraint = constraint;
            _path       = path;
            _children   = prepared.Children.Where(child => child.Node.Participates).ToArray();
            if (prepared.Node is LayoutContainer { Kind: LayoutContainerKind.Grid } grid)
            {
                _tracks[0]      = new double[grid.Columns.Count];
                _tracks[1]      = new double[grid.Rows.Count];
                _trackStates[0] = new EvaluationState[grid.Columns.Count];
                _trackStates[1] = new EvaluationState[grid.Rows.Count];
            }
        }

        public MeasuredLayoutNode BuildMeasurement()
        {
            if (!_prepared.Participates)
            {
                return NewMeasurement(_prepared, DuSize.Zero, [], [], [], []);
            }

            var size = new DuSize(Dimension(true), Dimension(false));
            if (_prepared.Node is LayoutLeaf)
            {
                return NewMeasurement(_prepared, size, [], [], [], []);
            }

            var      container = (LayoutContainer)_prepared.Node;
            double[] columns   = container.Kind == LayoutContainerKind.Grid ? TrackSizes(true) : [];
            double[] rows      = container.Kind == LayoutContainerKind.Grid ? TrackSizes(false) : [];
            // Definite axes still validate all participating declarations and
            // natural sums; a finite assigned box cannot conceal an overflow.
            ValidateNonNegative(NaturalDimension(true), _path + ".naturalSize.width");
            ValidateNonNegative(NaturalDimension(false), _path + ".naturalSize.height");
            var measured = Children().Select((resolver, index) =>
            {
                var node = resolver.BuildMeasurement();
                if (_children[index].Node.Node.EmptyBehavior == LayoutEmptyBehavior.Keep && node.Participates
                    && (node.Size.Width > 0 || node.Size.Height > 0))
                {
                    node = node with { HasLayoutContent = true };
                }

                var slot = _children[index].Slot;
                var path = $"{_path}.children[{index}].{slot.Node.Id}";
                return new MeasuredLayoutChild(
                    slot with
                    {
                        Width = ResolveBounds(slot.Width, axis => ParentDimension(index, axis, path),
                            path + ".width"),
                        Height = ResolveBounds(slot.Height, axis => ParentDimension(index, axis, path),
                            path + ".height"),
                    }, node);
            }).ToArray();
            var captured = container with
            {
                Columns = container.Columns.Select((spec, index) => ResolveBounds(spec,
                    axis => InnerDimension(axis, _path), $"{_path}.columns[{index}]")).ToArray(),
                Rows = container.Rows.Select((spec, index) => ResolveBounds(spec,
                    axis => InnerDimension(axis, _path), $"{_path}.rows[{index}]")).ToArray(),
                Separator = ResolveMeasuredSeparator(container),
            };
            return NewMeasurement(_prepared with { Node = captured }, size, measured, columns, rows,
                container.Kind == LayoutContainerKind.Stack ? StackGaps() : []);
        }

        private LayoutSeparator? ResolveMeasuredSeparator(LayoutContainer container)
        {
            if (container.Separator is not { } separator)
            {
                return null;
            }

            if (separator.ShortSideRatio is { } ratio)
            {
                var side = _resolvedSeparatorMainSize ??= ResolveSymmetricSeparatorSize(container, ratio);
                return separator with { NaturalMainSize = side, CrossSize = side, ShortSideRatio = null };
            }

            if (separator.CrossLength is { } crossLength)
            {
                return separator with
                {
                    CrossSize = ResolveLength(crossLength, axis => InnerDimension(axis, _path),
                        _path + ".separator.length"),
                    CrossLength = null
                };
            }

            return separator;
        }

        private double Dimension(bool width, string? requestPath = null)
        {
            var axis = width ? 0 : 1;
            if (_dimensionStates[axis] == EvaluationState.Complete)
            {
                return _dimensions[axis];
            }

            if (_dimensionStates[axis] == EvaluationState.Evaluating)
            {
                throw Dependency(requestPath ?? AxisPath(width));
            }

            _dimensionStates[axis] = EvaluationState.Evaluating;
            var constraint = _constraint(width);
            var value      = 0d;
            if (_prepared.Participates)
            {
                if (constraint.IsDefinite)
                {
                    value = constraint.Value;
                }
                else
                {
                    var natural = _prepared.Node is LayoutLeaf leaf
                        ? leaf.IntrinsicAspectRatio is { } ratio
                            ? width ? Dimension(false) * ratio : Dimension(true) / ratio
                            : width
                                ? _prepared.NaturalSize.Width
                                : _prepared.NaturalSize.Height
                        : NaturalDimension(width);
                    ValidateNonNegative(natural, AxisPath(width) + ".natural");
                    value = Clamp(natural, constraint.Minimum, constraint.Maximum);
                }
            }

            ValidateNonNegative(value, AxisPath(width));
            _dimensions[axis]      = value;
            _dimensionStates[axis] = EvaluationState.Complete;
            return value;
        }

        private double NaturalDimension(bool width)
        {
            var    container = (LayoutContainer)_prepared.Node;
            double natural;
            if (container.Kind == LayoutContainerKind.Grid)
            {
                var specs = width ? container.Columns : container.Rows;
                natural = TrackExtent(TrackSizes(width), specs, GridGap(container, width));
            }
            else if (width == (container.Direction == LayoutStackDirection.Horizontal))
            {
                natural = MainSizes().Sum() + StackGaps().Sum();
            }
            else
            {
                natural = Children().Length == 0 ? 0 : Children().Max(child => child.Dimension(width));
            }

            var inset = container.ContentInset;
            return natural + (width ? inset.Horizontal : inset.Vertical);
        }

        private AxisResolver[] Children() => _childResolvers ??= _children.Select((child, index) =>
            new AxisResolver(child.Node, _photo, width => ChildConstraint(index, width),
                $"{_path}.children[{index}].{child.Slot.Node.Id}")).ToArray();

        private AxisConstraint ChildConstraint(int index, bool width)
        {
            var child = _children[index];
            var path  = $"{_path}.children[{index}].{child.Slot.Node.Id}.{(width ? "width" : "height")}";
            var size = ResolveBounds(width ? child.Slot.Width : child.Slot.Height,
                axis => ParentDimension(index, axis, path), path);
            if (size.Mode == LayoutAxisSizeMode.Content)
            {
                return AxisConstraint.Intrinsic(size.Minimum, size.Maximum);
            }

            if (size.Mode == LayoutAxisSizeMode.Fixed)
            {
                return AxisConstraint.Definite(FixedValue(size, axis => ParentDimension(index, axis, path), path));
            }

            var container = (LayoutContainer)_prepared.Node;
            var value = container.Kind == LayoutContainerKind.Stack
                        && width == (container.Direction == LayoutStackDirection.Horizontal)
                ? MainSizes()[index]
                : Clamp(ParentDimension(index, width, path), size.Minimum, size.Maximum);
            return AxisConstraint.Definite(value);
        }

        private double ParentDimension(int childIndex, bool width, string path)
        {
            var container = (LayoutContainer)_prepared.Node;
            return container.Kind == LayoutContainerKind.Grid
                ? TrackSize(width, width ? _children[childIndex].Slot.Column : _children[childIndex].Slot.Row, path)
                : InnerDimension(width, path);
        }

        private double InnerDimension(bool width, string path)
        {
            var container = (LayoutContainer)_prepared.Node;
            var inset     = container.ContentInset;
            return Math.Max(0,
                Dimension(width, path) - (width ? inset.Horizontal : inset.Vertical));
        }

        private double[] MainSizes()
        {
            if (_mainState == EvaluationState.Complete)
            {
                return _mainSizes!;
            }

            if (_mainState == EvaluationState.Evaluating)
            {
                throw Dependency(_path + ".stackAllocation");
            }

            _mainState = EvaluationState.Evaluating;
            var container = (LayoutContainer)_prepared.Node;
            var width     = container.Direction == LayoutStackDirection.Horizontal;
            var sizes     = new double[_children.Length];
            var fills     = new List<(int Index, LayoutAxisSize Size)>();
            for (var index = 0; index < _children.Length; index++)
            {
                var path = $"{_path}.children[{index}].{_children[index].Slot.Node.Id}";
                var spec = ResolveBounds(width ? _children[index].Slot.Width : _children[index].Slot.Height,
                    axis => ParentDimension(index, axis, path), path);
                if (spec.Mode == LayoutAxisSizeMode.Fill)
                {
                    sizes[index] = spec.Minimum;
                    fills.Add((index, spec));
                }
                else
                {
                    sizes[index] = Children()[index].Dimension(width);
                }
            }

            if (fills.Count > 0)
            {
                var first = _children[fills[0].Index].Slot.Node.Id;
                AllocateFill(InnerDimension(width, $"{_path}.{first}.{(width ? "width" : "height")}"),
                    sizes, fills, StackGaps().Sum());
            }

            _mainSizes = sizes;
            _mainState = EvaluationState.Complete;
            return sizes;
        }

        private double[] StackGaps()
        {
            var     container         = (LayoutContainer)_prepared.Node;
            var     separator         = container.Separator;
            double? separatorMainSize = null;
            return Enumerable.Range(0, Math.Max(0, _children.Length - 1)).Select(index =>
            {
                if (separator is null || !IsSeparatorPair(_children[index].Node, _children[index + 1].Node))
                {
                    return container.Gap;
                }

                separatorMainSize ??= separator.ShortSideRatio is { } ratio
                    ? _resolvedSeparatorMainSize ??= ResolveSymmetricSeparatorSize(container, ratio)
                    : separator.NaturalMainSize;
                // 有可见分隔符时在两侧均保留完整 gap，确保连接符不紧贴内容。
                return separatorMainSize.Value > 0 ? container.Gap * 2 + separatorMainSize.Value : container.Gap;
            }).ToArray();
        }

        private double ResolveSymmetricSeparatorSize(LayoutContainer container, double ratio)
        {
            double basis;
            if (container.Direction == LayoutStackDirection.Horizontal)
            {
                basis = InnerDimension(false, _path + ".separator.scale");
            }
            else
            {
                var innerWidth = InnerDimension(true, _path + ".separator.scale");
                var maxChildH  = 0d;
                var children   = Children();
                for (var index = 0; index < _children.Length; index++)
                {
                    var heightSpec = _children[index].Slot.Height;
                    if (heightSpec.Mode != LayoutAxisSizeMode.Fill && !ReferencesParentHeight(heightSpec))
                    {
                        maxChildH = Math.Max(maxChildH, children[index].Dimension(false));
                    }
                }

                basis = maxChildH > 0 ? Math.Min(innerWidth, maxChildH) : innerWidth;
            }

            return Math.Max(0, basis * ratio);
        }

        private static bool ReferencesParentHeight(LayoutAxisSize size) =>
            size.Length?.Reference == LayoutLengthReference.ParentHeight ||
            size.MinimumLength?.Reference == LayoutLengthReference.ParentHeight ||
            size.MaximumLength?.Reference == LayoutLengthReference.ParentHeight;

        private double[] TrackSizes(bool width)
        {
            var axis = width ? 0 : 1;
            for (var index = 0; index < _tracks[axis].Length; index++)
            {
                _ = TrackSize(width, index);
            }

            return _tracks[axis];
        }

        private double TrackSize(bool width, int index, string? requestPath = null)
        {
            var axis = width ? 0 : 1;
            if (_trackStates[axis][index] == EvaluationState.Complete)
            {
                return _tracks[axis][index];
            }

            var path = $"{_path}.{(width ? "columns" : "rows")}[{index}].{(width ? "width" : "height")}";
            if (_trackStates[axis][index] == EvaluationState.Evaluating)
            {
                throw Dependency(requestPath ?? path);
            }

            var container = (LayoutContainer)_prepared.Node;
            var specs     = width ? container.Columns : container.Rows;
            _trackStates[axis][index] = EvaluationState.Evaluating;
            var spec = ResolveBounds(specs[index], reference => InnerDimension(reference, path), path);
            if (spec.Mode == LayoutAxisSizeMode.Fill)
            {
                AllocateTracks(width);
                return _tracks[axis][index];
            }

            _trackStates[axis][index] = EvaluationState.Evaluating;
            double value;
            if (spec.Mode == LayoutAxisSizeMode.Fixed)
            {
                value = FixedValue(spec, reference => InnerDimension(reference, path), path);
            }
            else
            {
                var natural = 0d;
                for (var child = 0; child < _children.Length; child++)
                {
                    if ((width ? _children[child].Slot.Column : _children[child].Slot.Row) == index)
                    {
                        natural = Math.Max(natural, Children()[child].Dimension(width));
                    }
                }

                ValidateNonNegative(natural, path + ".natural");
                value = Clamp(natural, spec.Minimum, spec.Maximum);
            }

            _tracks[axis][index]      = value;
            _trackStates[axis][index] = EvaluationState.Complete;
            return value;
        }

        private void AllocateTracks(bool width)
        {
            var axis = width ? 0 : 1;
            if (_trackAllocationStates[axis] == EvaluationState.Complete)
            {
                return;
            }

            var path = _path + (width ? ".columns.allocation" : ".rows.allocation");
            if (_trackAllocationStates[axis] == EvaluationState.Evaluating)
            {
                throw Dependency(path);
            }

            _trackAllocationStates[axis] = EvaluationState.Evaluating;
            var container = (LayoutContainer)_prepared.Node;
            var specs     = width ? container.Columns : container.Rows;
            var values    = _tracks[axis];
            var fills     = new List<(int Index, LayoutAxisSize Size)>();
            for (var index = 0; index < specs.Count; index++)
            {
                var spec = ResolveBounds(specs[index], reference => InnerDimension(reference, path), path);
                if (spec.Mode == LayoutAxisSizeMode.Fill)
                {
                    values[index] = spec.Minimum;
                    fills.Add((index, spec));
                }
                else
                {
                    values[index] = TrackSize(width, index);
                }
            }

            var gapCount = Math.Max(0, Enumerable.Range(0, specs.Count).Count(index => IsPotentialTrack(values[index],
                ResolveBounds(specs[index], reference => InnerDimension(reference, path), path))) - 1);
            AllocateFill(InnerDimension(width, path), values, fills, gapCount * GridGap(container, width));
            foreach (var fill in fills)
            {
                _trackStates[axis][fill.Index] = EvaluationState.Complete;
            }

            _trackAllocationStates[axis] = EvaluationState.Complete;
        }

        private double FixedValue(LayoutAxisSize size, Func<bool, double> parent, string path)
        {
            var resolved = ResolveBounds(size, parent, path);
            var value    = ResolveLength(size.Length!, parent, path);
            if (value < resolved.Minimum || value > resolved.Maximum)
            {
                throw new ContainerLayoutException(path, "Fixed size must be finite and within its min/max range.");
            }

            return value;
        }

        private LayoutAxisSize ResolveBounds(LayoutAxisSize size, Func<bool, double> parent, string path)
        {
            var minimum = size.MinimumLength is { } min ? ResolveLength(min, parent, path + ".minimum") : size.Minimum;
            var maximum = size.MaximumLength is { } max ? ResolveLength(max, parent, path + ".maximum") : size.Maximum;
            if (!double.IsFinite(minimum) || minimum < 0 || double.IsNaN(maximum) || maximum < minimum)
            {
                throw new ContainerLayoutException(path, "Resolved axis limits require 0 <= min <= max.");
            }

            return size with { Minimum = minimum, Maximum = maximum, MinimumLength = null, MaximumLength = null };
        }

        private double ResolveLength(LayoutLength length, Func<bool, double> parent, string path)
        {
            var basis = length.Reference switch
            {
                LayoutLengthReference.Du => 1,
                LayoutLengthReference.PhotoWidth => _photo.Width,
                LayoutLengthReference.PhotoHeight => _photo.Height,
                LayoutLengthReference.ParentWidth => parent(true),
                LayoutLengthReference.ParentHeight => parent(false),
                _ => throw new ContainerLayoutException(path, "Unsupported relative length reference."),
            };
            var value = length.Value * basis;
            if (!double.IsFinite(value) || value < 0)
            {
                throw new ContainerLayoutException(path, "Resolved length must be finite and nonnegative.");
            }

            return value;
        }

        private string AxisPath(bool width) => _path + (width ? ".width" : ".height");

        private static ContainerLayoutException Dependency(string path) => new(path,
            "Cyclic layout dependency: parent-relative lengths and fill require a resolved axis; an intrinsic maximum does not make it definite.");
    }

    private enum EvaluationState
    {
        Unvisited,
        Evaluating,
        Complete
    }

    private static LayoutBox ArrangeNode(MeasuredLayoutNode node, DuRect bounds, DuRect inheritedClip)
    {
        ValidateRect(bounds, node.Node.Id + ".bounds");
        if (!node.Participates || node.Node is not LayoutContainer container)
        {
            return new LayoutBox(node.Node.Id, bounds, bounds, inheritedClip, [], [])
            {
                Participates = node.Participates,
            };
        }

        var content = bounds.Inset(container.ContentInset);
        var boxClip =
            container.Overflow == LayoutOverflow.Clip ? bounds.Intersect(inheritedClip) : inheritedClip;
        var childClipBox = container.BorderWidth > 0
            ? bounds.Inset(DuInsets.Uniform(container.BorderWidth))
            : bounds;
        var descendantClip =
            container.Overflow == LayoutOverflow.Clip ? childClipBox.Intersect(inheritedClip) : inheritedClip;
        var arranged   = new List<LayoutBox>();
        var separators = new List<DuRect>();
        if (container.Kind == LayoutContainerKind.Stack)
        {
            ArrangeStack(node, container, content, descendantClip, arranged, separators);
        }
        else
        {
            ArrangeGrid(node, container, content, descendantClip, arranged);
        }

        return new LayoutBox(node.Node.Id, bounds, content, boxClip,
            Array.AsReadOnly(arranged.ToArray()), Array.AsReadOnly(separators.ToArray()))
        {
            BorderWidth = container.BorderWidth,
        };
    }

    private static void ArrangeStack(
        MeasuredLayoutNode node, LayoutContainer container, DuRect content, DuRect clip,
        List<LayoutBox> arranged, List<DuRect> separators)
    {
        var horizontal     = container.Direction == LayoutStackDirection.Horizontal;
        var available      = horizontal ? content.Width : content.Height;
        var crossAvailable = horizontal ? content.Height : content.Width;
        var sizes = node.Children.Select(child => horizontal ? child.Node.Size.Width : child.Node.Size.Height)
            .ToArray();
        var fills = node.Children.Select((child, index) =>
                (Index: index, Size: horizontal ? child.Slot.Width : child.Slot.Height))
            .Where(item => item.Size.Mode == LayoutAxisSizeMode.Fill).ToArray();
        AllocateFill(available, sizes, fills, node.Gaps.Sum());
        var gapsSum  = node.Gaps.Sum();
        var extraGap = 0d;
        if (container.MainAlignment == LayoutAlignment.SpaceBetween)
        {
            var excess = sizes.Sum() + gapsSum - available;
            if (excess > 0 && available >= 0)
            {
                ShrinkOverflowingItems(node, horizontal, sizes, excess);
            }

            var remaining = available - sizes.Sum() - gapsSum;
            if (remaining > 0 && node.Children.Count >= 2)
            {
                extraGap = remaining / (node.Children.Count - 1);
            }
        }

        var cursor = AlignOffset(container.MainAlignment, available - sizes.Sum() - gapsSum);
        for (var index = 0; index < node.Children.Count; index++)
        {
            var child     = node.Children[index];
            var crossSpec = horizontal ? child.Slot.Height : child.Slot.Width;
            var align = (horizontal ? child.Slot.VerticalAlignment : child.Slot.HorizontalAlignment)
                        ?? container.CrossAlignment;
            var cross = horizontal ? child.Node.Size.Height : child.Node.Size.Width;
            if (crossSpec.Mode == LayoutAxisSizeMode.Fill
                || (align == LayoutAlignment.Stretch && crossSpec.Mode != LayoutAxisSizeMode.Fixed))
            {
                cross = Clamp(crossAvailable, crossSpec.Minimum, crossSpec.Maximum);
            }

            var crossOffset = AlignOffset(align, crossAvailable - cross);
            var bounds = horizontal
                ? new DuRect(content.X + cursor, content.Y + crossOffset, sizes[index], cross)
                : new DuRect(content.X + crossOffset, content.Y + cursor, cross, sizes[index]);
            arranged.Add(ArrangeNode(child.Node, bounds, clip));
            cursor += sizes[index];
            if (index >= node.Gaps.Count)
            {
                continue;
            }

            var effectiveGap = node.Gaps[index] + extraGap;
            if (container.Separator is { } separator
                && !child.Node.IsSeparatorBarrier && child.Node.HasSemanticContent
                && !node.Children[index + 1].Node.IsSeparatorBarrier &&
                node.Children[index + 1].Node.HasSemanticContent)
            {
                var mainOffset     = cursor + (effectiveGap - separator.NaturalMainSize) / 2;
                var separatorCross = separator.CrossSize ?? crossAvailable;
                separators.Add(horizontal
                    ? new DuRect(content.X + mainOffset, content.Y + (crossAvailable - separatorCross) / 2,
                        separator.NaturalMainSize, separatorCross)
                    : new DuRect(content.X + (crossAvailable - separatorCross) / 2, content.Y + mainOffset,
                        separatorCross, separator.NaturalMainSize));
            }

            cursor += effectiveGap;
        }
    }

    /// <summary>
    /// Compresses flexible items widest-first when a SpaceBetween stack overflows its main axis,
    /// keeping narrow or fixed siblings inside the container bounds so fitting truncates the widest text first.
    /// </summary>
    private static void ShrinkOverflowingItems(MeasuredLayoutNode node, bool horizontal, double[] sizes, double excess)
    {
        var candidates = new List<(int Index, double Minimum)>();
        for (var index = 0; index < node.Children.Count; index++)
        {
            var min = NonShrinkableExtent(node.Children[index], horizontal);
            if (sizes[index] > min)
            {
                candidates.Add((index, min));
            }
        }

        // 按可压缩文本净宽从大到小优先扣减，避免包含 Logo/分割线的复合信息组因外框更宽而先被截断。
        foreach (var (index, min) in candidates.OrderByDescending(item => sizes[item.Index] - item.Minimum))
        {
            if (excess <= 0)
            {
                break;
            }

            var take = Math.Min(excess, sizes[index] - min);
            sizes[index] -= take;
            excess       -= take;
        }
    }

    private static double NonShrinkableExtent(MeasuredLayoutChild item, bool horizontal)
    {
        var spec = horizontal ? item.Slot.Width : item.Slot.Height;
        var size = horizontal ? item.Node.Size.Width : item.Node.Size.Height;
        if (spec.Mode == LayoutAxisSizeMode.Fixed)
        {
            return size;
        }

        var declaredMin = Math.Min(size, Math.Max(0, spec.Minimum));
        if (item.Node.Node is LayoutLeaf leaf)
        {
            return leaf.Kind is LayoutLeafKind.Rule or LayoutLeafKind.Spacer || leaf.IntrinsicAspectRatio.HasValue
                ? size
                : declaredMin;
        }

        if (item.Node.Node is not LayoutContainer container)
        {
            return declaredMin;
        }

        var inset   = container.ContentInset;
        var padding = horizontal ? inset.Horizontal : inset.Vertical;
        double structural;
        if (container.Kind == LayoutContainerKind.Stack)
        {
            structural = (container.Direction == LayoutStackDirection.Horizontal) == horizontal
                ? padding + item.Node.Gaps.Sum() +
                  item.Node.Children.Sum(child => NonShrinkableExtent(child, horizontal))
                : padding + (item.Node.Children.Count == 0
                    ? 0
                    : item.Node.Children.Max(child => NonShrinkableExtent(child, horizontal)));
        }
        else
        {
            structural = size;
        }

        return Math.Clamp(Math.Max(declaredMin, structural), 0, size);
    }

    private static void ArrangeGrid(
        MeasuredLayoutNode node, LayoutContainer container, DuRect content, DuRect clip, List<LayoutBox> arranged)
    {
        var columns = node.ColumnSizes.ToArray();
        var rows    = node.RowSizes.ToArray();
        AllocateTracks(columns, container.Columns, content.Width, GridGap(container, true));
        AllocateTracks(rows, container.Rows, content.Height, GridGap(container, false));
        var columnOffsets = TrackOffsets(columns, container.Columns, GridGap(container, true));
        var rowOffsets    = TrackOffsets(rows, container.Rows, GridGap(container, false));
        var horizontalOffset = AlignOffset(container.MainAlignment,
            content.Width - TrackExtent(columns, container.Columns, GridGap(container, true)));
        var verticalOffset = AlignOffset(container.CrossAlignment,
            content.Height - TrackExtent(rows, container.Rows, GridGap(container, false)));
        foreach (var child in node.Children)
        {
            var cell = new DuRect(content.X + horizontalOffset + columnOffsets[child.Slot.Column],
                content.Y + verticalOffset + rowOffsets[child.Slot.Row], columns[child.Slot.Column],
                rows[child.Slot.Row]);
            var horizontalAlign = child.Slot.HorizontalAlignment ?? LayoutAlignment.Start;
            var verticalAlign = child.Slot.VerticalAlignment ?? LayoutAlignment.Center;
            var width = ArrangeCellAxis(child.Node.Size.Width, child.Slot.Width, cell.Width, horizontalAlign);
            var height = ArrangeCellAxis(child.Node.Size.Height, child.Slot.Height, cell.Height, verticalAlign);
            var bounds = new DuRect(cell.X + AlignOffset(horizontalAlign, cell.Width - width),
                cell.Y + AlignOffset(verticalAlign, cell.Height - height), width, height);
            arranged.Add(ArrangeNode(child.Node, bounds, clip));
        }

        void AllocateTracks(double[] sizes, IReadOnlyList<LayoutAxisSize> specs, double available, double gap)
        {
            var fill = specs.Select((size, index) => (Index: index, Size: size))
                .Where(item => item.Size.Mode == LayoutAxisSizeMode.Fill).ToArray();
            var count = Math.Max(0,
                Enumerable.Range(0, sizes.Length).Count(index => IsPotentialTrack(sizes[index], specs[index])) - 1);
            AllocateFill(available, sizes, fill, count * gap);
        }
    }

    private static double GridGap(LayoutContainer container, bool width) =>
        (width ? container.ColumnGap : container.RowGap) ?? container.Gap;

    private static double ArrangeCellAxis(double measured, LayoutAxisSize spec, double available,
        LayoutAlignment alignment) =>
        spec.Mode == LayoutAxisSizeMode.Fill ||
        (alignment == LayoutAlignment.Stretch && spec.Mode != LayoutAxisSizeMode.Fixed)
            ? Clamp(available, spec.Minimum, spec.Maximum)
            : measured;

    private static void AllocateFill(
        double available, double[] sizes, IReadOnlyList<(int Index, LayoutAxisSize Size)> fill, double gapTotal)
    {
        if (fill.Count == 0)
        {
            return;
        }

        foreach (var item in fill)
        {
            sizes[item.Index] = item.Size.Minimum;
        }

        var remaining = Math.Max(0, available - gapTotal - sizes.Sum());
        var active    = fill.Where(item => item.Size.Maximum > item.Size.Minimum).ToList();
        while (remaining > 0 && active.Count > 0)
        {
            var maximumWeight = active.Max(item => item.Size.Weight);
            var totalWeight   = active.Sum(item => item.Size.Weight / maximumWeight);
            var frozen = active.Where(item => remaining * (item.Size.Weight / maximumWeight) / totalWeight
                                              >= item.Size.Maximum - sizes[item.Index]).ToArray();
            if (frozen.Length == 0)
            {
                foreach (var item in active)
                {
                    sizes[item.Index] += remaining * (item.Size.Weight / maximumWeight) / totalWeight;
                }

                break;
            }

            foreach (var item in frozen)
            {
                remaining         = Math.Max(0, remaining - (item.Size.Maximum - sizes[item.Index]));
                sizes[item.Index] = item.Size.Maximum;
                active.Remove(item);
            }
        }
    }

    private static double[] TrackOffsets(double[] sizes, IReadOnlyList<LayoutAxisSize> tracks, double gap)
    {
        var offsets  = new double[sizes.Length];
        var cursor   = 0d;
        var previous = false;
        for (var index = 0; index < sizes.Length; index++)
        {
            var active = sizes[index] > 0;
            if (active && previous)
            {
                cursor += gap;
            }

            offsets[index] =  cursor;
            cursor         += sizes[index];
            previous       |= active;
        }

        return offsets;
    }

    private static double TrackExtent(IReadOnlyList<double> sizes, IReadOnlyList<LayoutAxisSize> tracks, double gap) =>
        sizes.Sum() + Math.Max(0, sizes.Count(value => value > 0) - 1) * gap;

    // A fill track needs room for its adjoining gaps before it can become
    // positive. Reserve that cost during allocation, but omit the gaps if the
    // resulting track remains zero. Measure and Arrange use the same rule.
    private static bool IsPotentialTrack(double size, LayoutAxisSize spec) =>
        size > 0 || spec.Mode == LayoutAxisSizeMode.Fill && spec.Maximum > 0;

    private static MeasuredLayoutNode NewMeasurement(
        PreparedNode prepared, DuSize size, IReadOnlyList<MeasuredLayoutChild> children,
        IReadOnlyList<double> columns, IReadOnlyList<double> rows, IReadOnlyList<double> gaps)
    {
        ValidateSize(size, prepared.Node.Id + ".desiredSize", allowZero: true);
        var hasOwnLayout = prepared.Node is LayoutLeaf
            ? size.Width > 0 || size.Height > 0
            : prepared.Node is LayoutContainer container
              && (container.ContentInset.Horizontal > 0 || container.ContentInset.Vertical > 0
                                                   || columns.Any(value => value > 0) || rows.Any(value => value > 0) ||
                                                   gaps.Any(value => value > 0));
        var capturedNode = prepared.Node is LayoutContainer capturedContainer
            ? capturedContainer with
            {
                Children =
                Array.AsReadOnly(children.Select(child => child.Slot with { Node = child.Node.Node }).ToArray()),
                Columns = Array.AsReadOnly(capturedContainer.Columns.ToArray()),
                Rows = Array.AsReadOnly(capturedContainer.Rows.ToArray()),
            }
            : prepared.Node;
        return new MeasuredLayoutNode(capturedNode, size, prepared.Participates,
            prepared.Participates && (prepared.HasSemanticContent || hasOwnLayout
                                                                  || children.Any(child =>
                                                                      child.Node.HasLayoutContent)),
            prepared.HasSemanticContent, prepared.IsSeparatorBarrier,
            Array.AsReadOnly(children.ToArray()), Array.AsReadOnly(columns.ToArray()),
            Array.AsReadOnly(rows.ToArray()), Array.AsReadOnly(gaps.ToArray()));
    }

    private static bool IsSeparatorPair(PreparedNode first, PreparedNode second) =>
        first.HasSemanticContent && second.HasSemanticContent && !first.IsSeparatorBarrier &&
        !second.IsSeparatorBarrier;

    private static double AlignOffset(LayoutAlignment alignment, double remaining) => alignment switch
    {
        LayoutAlignment.Center => remaining / 2,
        LayoutAlignment.End => remaining,
        _ => 0,
    };

    private static double ApplyConstraint(double natural, AxisConstraint constraint) =>
        constraint.IsDefinite ? constraint.Value : Clamp(natural, constraint.Minimum, constraint.Maximum);

    private static double Clamp(double value, double minimum, double maximum) => Math.Clamp(value, minimum, maximum);

    private static void ValidateTree(LayoutNode node, string path, HashSet<string> ids,
        HashSet<LayoutNode> owned, HashSet<LayoutNode> ancestors)
    {
        if (node is null)
        {
            throw new ContainerLayoutException(path, "A child node cannot be null.");
        }

        if (ancestors.Contains(node))
        {
            throw new ContainerLayoutException(path, "Container ownership contains a cycle.");
        }

        if (!owned.Add(node))
        {
            throw new ContainerLayoutException(path, "A node cannot be owned by more than one child slot.");
        }

        if (string.IsNullOrWhiteSpace(node.Id) || node.Id.Any(char.IsControl) || !ids.Add(node.Id))
        {
            throw new ContainerLayoutException(path,
                "Node IDs must be non-empty, unique Ordinal identities without control characters.");
        }

        if (!Enum.IsDefined(node.EmptyBehavior))
        {
            throw new ContainerLayoutException(path, "Unsupported empty behavior.");
        }

        if (node is LayoutLeaf leaf)
        {
            if (!Enum.IsDefined(leaf.Kind))
            {
                throw new ContainerLayoutException(path, "Unsupported leaf kind.");
            }

            if (leaf.IntrinsicAspectRatio is { } ratio && (!double.IsFinite(ratio) || ratio <= 0))
            {
                throw new ContainerLayoutException(path, "Graphic aspect ratio must be positive and finite.");
            }

            return;
        }

        if (node is not LayoutContainer container)
        {
            throw new ContainerLayoutException(path, "Unsupported layout node kind.");
        }

        if (!Enum.IsDefined(container.Kind) || !Enum.IsDefined(container.Direction)
                                            || !Enum.IsDefined(container.MainAlignment) ||
                                            container.MainAlignment == LayoutAlignment.Stretch
                                            || !Enum.IsDefined(container.CrossAlignment) ||
                                            container.CrossAlignment == LayoutAlignment.SpaceBetween
                                            || !Enum.IsDefined(container.Overflow))
        {
            throw new ContainerLayoutException(path, "Unsupported container layout or alignment.");
        }

        ValidateNonNegative(container.Gap, path + ".gap");
        if (container.RowGap is { } rowGap)
        {
            ValidateNonNegative(rowGap, path + ".rowGap");
        }

        if (container.ColumnGap is { } columnGap)
        {
            ValidateNonNegative(columnGap, path + ".columnGap");
        }

        ValidateInsets(container.Padding, path + ".padding");
        ValidateNonNegative(container.BorderWidth, path + ".borderWidth");
        if (container.Separator is { } separator)
        {
            ValidateNonNegative(separator.NaturalMainSize, path + ".separator.mainSize");
            if (separator.CrossLength is { } crossLength)
            {
                ValidateLength(crossLength, path + ".separator.crossLength");
            }

            if (separator.ShortSideRatio is { } ratio && (!double.IsFinite(ratio) || ratio <= 0 || ratio > 1))
            {
                throw new ContainerLayoutException(path + ".separator.shortSideRatio",
                    "Separator short-side ratio must be finite and between 0 and 1.");
            }

            if (separator.CrossSize is { } crossSize)
            {
                ValidateNonNegative(crossSize, path + ".separator.crossSize");
            }
        }

        if (container.Children is null || container.Rows is null || container.Columns is null)
        {
            throw new ContainerLayoutException(path, "Layout collections cannot be null.");
        }

        if (container.Kind == LayoutContainerKind.Grid && (container.Rows.Count == 0 || container.Columns.Count == 0))
        {
            throw new ContainerLayoutException(path, "Grid requires explicit non-empty rows and columns.");
        }

        for (var index = 0; index < container.Rows.Count; index++)
        {
            ValidateAxisSize(container.Rows[index], $"{path}.rows[{index}]");
        }

        for (var index = 0; index < container.Columns.Count; index++)
        {
            ValidateAxisSize(container.Columns[index], $"{path}.columns[{index}]");
        }

        var cells = new HashSet<(int Row, int Column)>();
        ancestors.Add(node);
        for (var index = 0; index < container.Children.Count; index++)
        {
            var slot      = container.Children[index];
            var childPath = $"{path}.children[{index}]";
            if (slot is null)
            {
                throw new ContainerLayoutException(childPath, "A child slot cannot be null.");
            }

            ValidateAxisSize(slot.Width, childPath + ".width");
            ValidateAxisSize(slot.Height, childPath + ".height");
            if ((slot.HorizontalAlignment is { } horizontal &&
                 (!Enum.IsDefined(horizontal) || horizontal == LayoutAlignment.SpaceBetween))
                || (slot.VerticalAlignment is { } vertical &&
                    (!Enum.IsDefined(vertical) || vertical == LayoutAlignment.SpaceBetween)))
            {
                throw new ContainerLayoutException(childPath, "Unsupported child alignment.");
            }

            if (container.Kind == LayoutContainerKind.Grid
                && (slot.Row < 0 || slot.Row >= container.Rows.Count || slot.Column < 0 ||
                    slot.Column >= container.Columns.Count
                    || !cells.Add((slot.Row, slot.Column))))
            {
                throw new ContainerLayoutException(childPath,
                    "Grid child cells must be in range and have at most one child.");
            }

            ValidateTree(slot.Node, childPath, ids, owned, ancestors);
        }

        ancestors.Remove(node);
    }

    private static void ValidateAxisSize(LayoutAxisSize size, string path)
    {
        if (size is null || !Enum.IsDefined(size.Mode))
        {
            throw new ContainerLayoutException(path, "An axis size requires a supported mode.");
        }

        if (size.MinimumLength is null)
        {
            ValidateNonNegative(size.Minimum, path + ".minimum");
        }

        if (size.MinimumLength is { } min)
        {
            ValidateLength(min, path + ".minimum");
        }

        if (size.MaximumLength is { } max)
        {
            ValidateLength(max, path + ".maximum");
        }

        if (size.MaximumLength is null && (double.IsNaN(size.Maximum) || size.Maximum < 0
                                                                      || size.MinimumLength is null &&
                                                                      size.Maximum < size.Minimum))
        {
            throw new ContainerLayoutException(path, "Axis maximum must be at least the minimum.");
        }

        if (size.Mode == LayoutAxisSizeMode.Fixed)
        {
            if (size.Length is not { } length || !Enum.IsDefined(length.Reference))
            {
                throw new ContainerLayoutException(path, "A fixed axis requires a typed length.");
            }

            ValidateNonNegative(length.Value, path + ".length");
        }
        else if (size.Length is not null)
        {
            throw new ContainerLayoutException(path, "Only fixed axes carry a length.");
        }

        if (size.Mode == LayoutAxisSizeMode.Fill && (!double.IsFinite(size.Weight) || size.Weight <= 0))
        {
            throw new ContainerLayoutException(path, "Fill weight must be positive and finite.");
        }
    }

    private static void ValidateLength(LayoutLength length, string path)
    {
        ValidateNonNegative(length.Value, path);
        if (!Enum.IsDefined(length.Reference))
        {
            throw new ContainerLayoutException(path, "Unsupported length reference.");
        }
    }

    private static void ValidateConstraint(AxisConstraint constraint, string path)
    {
        ValidateNonNegative(constraint.Minimum, path + ".minimum");
        if (double.IsNaN(constraint.Maximum) || constraint.Maximum < constraint.Minimum
                                             || constraint.IsDefinite && (!double.IsFinite(constraint.Maximum) ||
                                                                          constraint.Minimum != constraint.Maximum))
        {
            throw new ContainerLayoutException(path, "Invalid axis constraint.");
        }
    }

    private static void ValidateSize(DuSize size, string path, bool allowZero)
    {
        ValidateNonNegative(size.Width, path + ".width");
        ValidateNonNegative(size.Height, path + ".height");
        if (!allowZero && (size.Width == 0 || size.Height == 0))
        {
            throw new ContainerLayoutException(path, "Photo dimensions must be positive.");
        }
    }

    private static void ValidateRect(DuRect rect, string path)
    {
        ValidateSize(new DuSize(rect.Width, rect.Height), path, allowZero: true);
        if (!double.IsFinite(rect.X) || !double.IsFinite(rect.Y)
                                     || !double.IsFinite(rect.Right) || !double.IsFinite(rect.Bottom))
        {
            throw new ContainerLayoutException(path, "Rectangle coordinates must be finite.");
        }
    }

    private static void ValidateInsets(DuInsets insets, string path)
    {
        ValidateNonNegative(insets.Left, path + ".left");
        ValidateNonNegative(insets.Top, path + ".top");
        ValidateNonNegative(insets.Right, path + ".right");
        ValidateNonNegative(insets.Bottom, path + ".bottom");
        ValidateNonNegative(insets.Horizontal, path + ".horizontal");
        ValidateNonNegative(insets.Vertical, path + ".vertical");
    }

    private static void ValidateNonNegative(double value, string path)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ContainerLayoutException(path, "Value must be non-negative and finite.");
        }
    }

    private sealed record PreparedNode(
        LayoutNode Node,
        DuSize NaturalSize,
        bool Participates,
        bool HasSemanticContent,
        bool IsSeparatorBarrier,
        IReadOnlyList<PreparedChild> Children);

    private sealed record PreparedChild(LayoutChildSlot Slot, PreparedNode Node);
}
