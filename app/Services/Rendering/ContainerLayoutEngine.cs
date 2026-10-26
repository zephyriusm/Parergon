using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Managed layout in photo-normalized du. Leaves are evaluated once before
/// measurement; arrangement consumes the captured tree without measuring text,
/// looking up resources, or changing the design to fit the available space.
/// </summary>
public sealed class ContainerLayoutEngine {
    public ContainerMeasurement Measure(
        LayoutContainer root,
        LayoutMeasureContext context,
        ILayoutLeafMeasurer measurer) {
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
        try {
            return new ContainerMeasurement(MeasureNode(prepared, context, "root"));
        }
        catch (UndeterminedAxisException exception) {
            throw exception.Diagnostic;
        }
    }

    public LayoutBox Arrange(ContainerMeasurement measurement, DuRect bounds, DuRect hardClip) {
        ArgumentNullException.ThrowIfNull(measurement);
        ValidateRect(bounds, "bounds");
        ValidateRect(hardClip, "hardClip");
        return ArrangeNode(measurement.Root, bounds, hardClip);
    }

    private static PreparedNode Prepare(LayoutNode node, string path, ILayoutLeafMeasurer measurer) {
        if (!node.Enabled || !node.Visible) {
            return new PreparedNode(node, DuSize.Zero, false, false, true, []);
        }
        if (node is LayoutLeaf leaf) {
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

    private static MeasuredLayoutNode MeasureNode(PreparedNode prepared, LayoutMeasureContext context, string path) {
        if (!prepared.Participates) {
            return NewMeasurement(prepared, DuSize.Zero, [], [], [], []);
        }
        if (prepared.Node is LayoutLeaf) {
            return NewMeasurement(prepared, new DuSize(
                ApplyConstraint(prepared.NaturalSize.Width, context.Width),
                ApplyConstraint(prepared.NaturalSize.Height, context.Height)), [], [], [], []);
        }
        var container = (LayoutContainer)prepared.Node;
        var inner = context with {
            Width = InsetConstraint(context.Width, container.Padding.Horizontal),
            Height = InsetConstraint(context.Height, container.Padding.Vertical),
        };
        return container.Kind == LayoutContainerKind.Stack
            ? MeasureStack(prepared, context, inner, path)
            : MeasureGrid(prepared, context, inner, path);
    }

    private static MeasuredLayoutNode MeasureStack(
        PreparedNode prepared, LayoutMeasureContext outer, LayoutMeasureContext inner, string path) {
        var container = (LayoutContainer)prepared.Node;
        var horizontal = container.Direction == LayoutStackDirection.Horizontal;
        var children = prepared.Children.Where(child => child.Node.Participates).ToArray();
        var measured = new MeasuredLayoutChild[children.Length];
        var mainSizes = new double[children.Length];
        var gaps = new double[Math.Max(0, children.Length - 1)];
        for (var index = 0; index < gaps.Length; index++) {
            gaps[index] = IsSeparatorPair(children[index].Node, children[index + 1].Node)
                && container.Separator is { } separator
                ? Math.Max(container.Gap, separator.NaturalMainSize) : container.Gap;
        }
        var mainConstraint = horizontal ? inner.Width : inner.Height;
        var fill = new List<(int Index, LayoutAxisSize Size)>();
        for (var index = 0; index < children.Length; index++) {
            var child = children[index];
            var main = horizontal ? child.Slot.Width : child.Slot.Height;
            var childPath = $"{path}.children[{index}].{child.Slot.Node.Id}";
            if (main.Mode == LayoutAxisSizeMode.Fill) {
                RequireDefinite(mainConstraint, childPath + (horizontal ? ".width" : ".height"));
                fill.Add((index, main));
                mainSizes[index] = main.Minimum;
                continue;
            }
            var value = MeasureChild(child, inner, childPath);
            measured[index] = value;
            mainSizes[index] = horizontal ? value.Node.Size.Width : value.Node.Size.Height;
        }
        if (fill.Count > 0) {
            AllocateFill(mainConstraint.Value, mainSizes, fill, gaps.Sum());
            foreach (var item in fill) {
                var child = children[item.Index];
                var childPath = $"{path}.children[{item.Index}].{child.Slot.Node.Id}";
                measured[item.Index] = MeasureChild(child, inner, childPath,
                    horizontal ? AxisConstraint.Definite(mainSizes[item.Index]) : null,
                    horizontal ? null : AxisConstraint.Definite(mainSizes[item.Index]));
            }
        }
        var mainNatural = mainSizes.Sum() + gaps.Sum();
        var crossNatural = measured.Length == 0 ? 0 : measured.Max(child =>
            horizontal ? child.Node.Size.Height : child.Node.Size.Width);
        var natural = horizontal
            ? new DuSize(mainNatural + container.Padding.Horizontal, crossNatural + container.Padding.Vertical)
            : new DuSize(crossNatural + container.Padding.Horizontal, mainNatural + container.Padding.Vertical);
        ValidateSize(natural, path + ".naturalSize", allowZero: true);
        return NewMeasurement(prepared, new DuSize(ApplyConstraint(natural.Width, outer.Width),
            ApplyConstraint(natural.Height, outer.Height)), measured, [], [], gaps);
    }

    private static MeasuredLayoutNode MeasureGrid(
        PreparedNode prepared, LayoutMeasureContext outer, LayoutMeasureContext inner, string path) {
        var container = (LayoutContainer)prepared.Node;
        var children = prepared.Children.Where(child => child.Node.Participates).ToArray();
        double[]? columns = null;
        double[]? rows = null;
        UndeterminedAxisException? columnDependency = null;
        try {
            columns = MeasureTracks(container.Columns, true, null);
        }
        catch (UndeterminedAxisException exception) {
            columnDependency = exception;
        }
        try {
            rows = MeasureTracks(container.Rows, false, columns);
        }
        catch (UndeterminedAxisException) when (columnDependency is not null) {
            throw columnDependency;
        }
        columns ??= MeasureTracks(container.Columns, true, rows);
        var measured = children.Select((child, index) => MeasureChild(child,
            inner with {
                Width = AxisConstraint.Definite(columns[child.Slot.Column]),
                Height = AxisConstraint.Definite(rows[child.Slot.Row]),
            }, $"{path}.children[{index}].{child.Slot.Node.Id}")).ToArray();
        var natural = new DuSize(TrackExtent(columns, container.Columns, container.Gap) + container.Padding.Horizontal,
            TrackExtent(rows, container.Rows, container.Gap) + container.Padding.Vertical);
        ValidateSize(natural, path + ".naturalSize", allowZero: true);
        return NewMeasurement(prepared, new DuSize(ApplyConstraint(natural.Width, outer.Width),
            ApplyConstraint(natural.Height, outer.Height)), measured, columns, rows, []);

        double[] MeasureTracks(IReadOnlyList<LayoutAxisSize> tracks, bool width, double[]? otherTracks) {
            var values = new double[tracks.Count];
            var fills = new List<(int Index, LayoutAxisSize Size)>();
            var available = width ? inner.Width : inner.Height;
            for (var index = 0; index < tracks.Count; index++) {
                var track = tracks[index];
                var trackPath = $"{path}.{(width ? "columns" : "rows")}[{index}].{(width ? "width" : "height")}";
                if (track.Mode == LayoutAxisSizeMode.Fill) {
                    RequireDefinite(available, trackPath);
                    values[index] = track.Minimum;
                    fills.Add((index, track));
                    continue;
                }
                if (track.Mode == LayoutAxisSizeMode.Fixed) {
                    values[index] = FixedValue(track, inner, trackPath);
                    continue;
                }
                var natural = 0d;
                foreach (var child in children.Where(child => (width ? child.Slot.Column : child.Slot.Row) == index)) {
                    var otherIndex = width ? child.Slot.Row : child.Slot.Column;
                    var otherDefinition = width ? container.Rows[otherIndex] : container.Columns[otherIndex];
                    var other = otherTracks is not null ? AxisConstraint.Definite(otherTracks[otherIndex])
                        : otherDefinition.Mode == LayoutAxisSizeMode.Fixed
                            ? AxisConstraint.Definite(FixedValue(otherDefinition, inner, trackPath))
                            : AxisConstraint.Intrinsic(otherDefinition.Minimum, otherDefinition.Maximum);
                    var cellAxis = AxisConstraint.Intrinsic(track.Minimum, track.Maximum);
                    var cell = inner with {
                        Width = width ? cellAxis : other,
                        Height = width ? other : cellAxis,
                    };
                    var childPath = $"{path}.children.{child.Slot.Node.Id}.{(width ? "width" : "height")}";
                    double contribution;
                    if (child.Node.Node is LayoutLeaf) {
                        var requested = width ? child.Slot.Width : child.Slot.Height;
                        var constraint = ChildConstraint(requested, cell, width, childPath);
                        contribution = ApplyConstraint(width ? child.Node.NaturalSize.Width : child.Node.NaturalSize.Height,
                            constraint);
                    }
                    else {
                        var value = MeasureChild(child, cell, childPath);
                        contribution = width ? value.Node.Size.Width : value.Node.Size.Height;
                    }
                    natural = Math.Max(natural, contribution);
                }
                values[index] = Clamp(natural, track.Minimum, track.Maximum);
            }
            var gapCount = Math.Max(0, Enumerable.Range(0, tracks.Count).Count(index =>
                IsPotentialTrack(values[index], tracks[index])) - 1);
            if (fills.Count > 0) {
                AllocateFill(available.Value, values, fills, gapCount * container.Gap);
            }
            return values;
        }
    }

    private static MeasuredLayoutChild MeasureChild(
        PreparedChild child, LayoutMeasureContext parent, string path,
        AxisConstraint? widthOverride = null, AxisConstraint? heightOverride = null) {
        var context = parent with {
            Width = widthOverride ?? ChildConstraint(child.Slot.Width, parent, true, path + ".width"),
            Height = heightOverride ?? ChildConstraint(child.Slot.Height, parent, false, path + ".height"),
        };
        var measured = MeasureNode(child.Node, context, path);
        if (child.Node.Node.EmptyBehavior == LayoutEmptyBehavior.Keep && measured.Participates
            && (measured.Size.Width > 0 || measured.Size.Height > 0)) {
            measured = measured with { HasLayoutContent = true };
        }
        return new MeasuredLayoutChild(child.Slot, measured);
    }

    private static AxisConstraint ChildConstraint(
        LayoutAxisSize requested, LayoutMeasureContext parent, bool width, string path) {
        return requested.Mode switch {
            LayoutAxisSizeMode.Fixed => AxisConstraint.Definite(FixedValue(requested, parent, path)),
            LayoutAxisSizeMode.Content => AxisConstraint.Intrinsic(requested.Minimum, requested.Maximum),
            LayoutAxisSizeMode.Fill => AxisConstraint.Definite(Clamp(
                RequireDefinite(width ? parent.Width : parent.Height, path), requested.Minimum, requested.Maximum)),
            _ => throw new ContainerLayoutException(path, "Unsupported axis size mode."),
        };
    }

    private static double FixedValue(LayoutAxisSize size, LayoutMeasureContext parent, string path) {
        var length = size.Length!;
        var basis = length.Reference switch {
            LayoutLengthReference.Du => 1,
            LayoutLengthReference.PhotoWidth => parent.PhotoSize.Width,
            LayoutLengthReference.PhotoHeight => parent.PhotoSize.Height,
            LayoutLengthReference.ParentWidth => RequireDefinite(parent.Width, path),
            LayoutLengthReference.ParentHeight => RequireDefinite(parent.Height, path),
            _ => throw new ContainerLayoutException(path, "Unsupported relative length reference."),
        };
        var value = length.Value * basis;
        if (!double.IsFinite(value) || value < size.Minimum || value > size.Maximum) {
            throw new ContainerLayoutException(path, "Fixed size must be finite and within its min/max range.");
        }
        return value;
    }

    private static LayoutBox ArrangeNode(MeasuredLayoutNode node, DuRect bounds, DuRect inheritedClip) {
        ValidateRect(bounds, node.Node.Id + ".bounds");
        if (!node.Participates || node.Node is not LayoutContainer container) {
            return new LayoutBox(node.Node.Id, bounds, bounds, inheritedClip, [], []) {
                Participates = node.Participates,
            };
        }
        var content = bounds.Inset(container.Padding);
        var descendantClip = container.Overflow == LayoutOverflow.Clip ? bounds.Intersect(inheritedClip) : inheritedClip;
        var arranged = new List<LayoutBox>();
        var separators = new List<DuRect>();
        if (container.Kind == LayoutContainerKind.Stack) {
            ArrangeStack(node, container, content, descendantClip, arranged, separators);
        }
        else {
            ArrangeGrid(node, container, content, descendantClip, arranged);
        }
        return new LayoutBox(node.Node.Id, bounds, content, descendantClip,
            Array.AsReadOnly(arranged.ToArray()), Array.AsReadOnly(separators.ToArray()));
    }

    private static void ArrangeStack(
        MeasuredLayoutNode node, LayoutContainer container, DuRect content, DuRect clip,
        List<LayoutBox> arranged, List<DuRect> separators) {
        var horizontal = container.Direction == LayoutStackDirection.Horizontal;
        var available = horizontal ? content.Width : content.Height;
        var crossAvailable = horizontal ? content.Height : content.Width;
        var sizes = node.Children.Select(child => horizontal ? child.Node.Size.Width : child.Node.Size.Height).ToArray();
        var fills = node.Children.Select((child, index) => (Index: index, Size: horizontal ? child.Slot.Width : child.Slot.Height))
            .Where(item => item.Size.Mode == LayoutAxisSizeMode.Fill).ToArray();
        AllocateFill(available, sizes, fills, node.Gaps.Sum());
        var cursor = AlignOffset(container.MainAlignment, available - sizes.Sum() - node.Gaps.Sum());
        for (var index = 0; index < node.Children.Count; index++) {
            var child = node.Children[index];
            var crossSpec = horizontal ? child.Slot.Height : child.Slot.Width;
            var align = (horizontal ? child.Slot.VerticalAlignment : child.Slot.HorizontalAlignment)
                ?? container.CrossAlignment;
            var cross = horizontal ? child.Node.Size.Height : child.Node.Size.Width;
            if (crossSpec.Mode == LayoutAxisSizeMode.Fill
                || (align == LayoutAlignment.Stretch && crossSpec.Mode != LayoutAxisSizeMode.Fixed)) {
                cross = Clamp(crossAvailable, crossSpec.Minimum, crossSpec.Maximum);
            }
            var crossOffset = AlignOffset(align, crossAvailable - cross);
            var bounds = horizontal
                ? new DuRect(content.X + cursor, content.Y + crossOffset, sizes[index], cross)
                : new DuRect(content.X + crossOffset, content.Y + cursor, cross, sizes[index]);
            arranged.Add(ArrangeNode(child.Node, bounds, clip));
            cursor += sizes[index];
            if (index >= node.Gaps.Count) {
                continue;
            }
            if (container.Separator is { } separator
                && !child.Node.IsSeparatorBarrier && child.Node.HasSemanticContent
                && !node.Children[index + 1].Node.IsSeparatorBarrier && node.Children[index + 1].Node.HasSemanticContent) {
                var mainOffset = cursor + (node.Gaps[index] - separator.NaturalMainSize) / 2;
                var separatorCross = separator.CrossSize ?? crossAvailable;
                separators.Add(horizontal
                    ? new DuRect(content.X + mainOffset, content.Y + (crossAvailable - separatorCross) / 2, separator.NaturalMainSize, separatorCross)
                    : new DuRect(content.X + (crossAvailable - separatorCross) / 2, content.Y + mainOffset, separatorCross, separator.NaturalMainSize));
            }
            cursor += node.Gaps[index];
        }
    }

    private static void ArrangeGrid(
        MeasuredLayoutNode node, LayoutContainer container, DuRect content, DuRect clip, List<LayoutBox> arranged) {
        var columns = node.ColumnSizes.ToArray();
        var rows = node.RowSizes.ToArray();
        AllocateTracks(columns, container.Columns, content.Width);
        AllocateTracks(rows, container.Rows, content.Height);
        var columnOffsets = TrackOffsets(columns, container.Columns, container.Gap);
        var rowOffsets = TrackOffsets(rows, container.Rows, container.Gap);
        var horizontalOffset = AlignOffset(container.MainAlignment,
            content.Width - TrackExtent(columns, container.Columns, container.Gap));
        var verticalOffset = AlignOffset(container.CrossAlignment,
            content.Height - TrackExtent(rows, container.Rows, container.Gap));
        foreach (var child in node.Children) {
            var cell = new DuRect(content.X + horizontalOffset + columnOffsets[child.Slot.Column],
                content.Y + verticalOffset + rowOffsets[child.Slot.Row], columns[child.Slot.Column], rows[child.Slot.Row]);
            var horizontalAlign = child.Slot.HorizontalAlignment ?? LayoutAlignment.Start;
            var verticalAlign = child.Slot.VerticalAlignment ?? LayoutAlignment.Center;
            var width = ArrangeCellAxis(child.Node.Size.Width, child.Slot.Width, cell.Width, horizontalAlign);
            var height = ArrangeCellAxis(child.Node.Size.Height, child.Slot.Height, cell.Height, verticalAlign);
            var bounds = new DuRect(cell.X + AlignOffset(horizontalAlign, cell.Width - width),
                cell.Y + AlignOffset(verticalAlign, cell.Height - height), width, height);
            arranged.Add(ArrangeNode(child.Node, bounds, clip));
        }

        void AllocateTracks(double[] sizes, IReadOnlyList<LayoutAxisSize> specs, double available) {
            var fill = specs.Select((size, index) => (Index: index, Size: size))
                .Where(item => item.Size.Mode == LayoutAxisSizeMode.Fill).ToArray();
            var count = Math.Max(0, Enumerable.Range(0, sizes.Length).Count(index => IsPotentialTrack(sizes[index], specs[index])) - 1);
            AllocateFill(available, sizes, fill, count * container.Gap);
        }
    }

    private static double ArrangeCellAxis(double measured, LayoutAxisSize spec, double available, LayoutAlignment alignment) =>
        spec.Mode == LayoutAxisSizeMode.Fill || (alignment == LayoutAlignment.Stretch && spec.Mode != LayoutAxisSizeMode.Fixed)
            ? Clamp(available, spec.Minimum, spec.Maximum) : measured;

    private static void AllocateFill(
        double available, double[] sizes, IReadOnlyList<(int Index, LayoutAxisSize Size)> fill, double gapTotal) {
        if (fill.Count == 0) {
            return;
        }
        foreach (var item in fill) {
            sizes[item.Index] = item.Size.Minimum;
        }
        var remaining = Math.Max(0, available - gapTotal - sizes.Sum());
        var active = fill.Where(item => item.Size.Maximum > item.Size.Minimum).ToList();
        while (remaining > 0 && active.Count > 0) {
            var maximumWeight = active.Max(item => item.Size.Weight);
            var totalWeight = active.Sum(item => item.Size.Weight / maximumWeight);
            var frozen = active.Where(item => remaining * (item.Size.Weight / maximumWeight) / totalWeight
                >= item.Size.Maximum - sizes[item.Index]).ToArray();
            if (frozen.Length == 0) {
                foreach (var item in active) {
                    sizes[item.Index] += remaining * (item.Size.Weight / maximumWeight) / totalWeight;
                }
                break;
            }
            foreach (var item in frozen) {
                remaining = Math.Max(0, remaining - (item.Size.Maximum - sizes[item.Index]));
                sizes[item.Index] = item.Size.Maximum;
                active.Remove(item);
            }
        }
    }

    private static double[] TrackOffsets(double[] sizes, IReadOnlyList<LayoutAxisSize> tracks, double gap) {
        var offsets = new double[sizes.Length];
        var cursor = 0d;
        var previous = false;
        for (var index = 0; index < sizes.Length; index++) {
            var active = sizes[index] > 0;
            if (active && previous) {
                cursor += gap;
            }
            offsets[index] = cursor;
            cursor += sizes[index];
            previous |= active;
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
        IReadOnlyList<double> columns, IReadOnlyList<double> rows, IReadOnlyList<double> gaps) {
        ValidateSize(size, prepared.Node.Id + ".desiredSize", allowZero: true);
        var hasOwnLayout = prepared.Node is LayoutLeaf
            ? size.Width > 0 || size.Height > 0
            : prepared.Node is LayoutContainer container
                && (container.Padding.Horizontal > 0 || container.Padding.Vertical > 0
                    || columns.Any(value => value > 0) || rows.Any(value => value > 0) || gaps.Any(value => value > 0));
        var capturedNode = prepared.Node is LayoutContainer capturedContainer ? capturedContainer with {
            Children = Array.AsReadOnly(children.Select(child => child.Slot with { Node = child.Node.Node }).ToArray()),
            Columns = Array.AsReadOnly(capturedContainer.Columns.ToArray()),
            Rows = Array.AsReadOnly(capturedContainer.Rows.ToArray()),
        } : prepared.Node;
        return new MeasuredLayoutNode(capturedNode, size, prepared.Participates,
            prepared.Participates && (prepared.HasSemanticContent || hasOwnLayout
                || children.Any(child => child.Node.HasLayoutContent)),
            prepared.HasSemanticContent, prepared.IsSeparatorBarrier,
            Array.AsReadOnly(children.ToArray()), Array.AsReadOnly(columns.ToArray()),
            Array.AsReadOnly(rows.ToArray()), Array.AsReadOnly(gaps.ToArray()));
    }

    private static bool IsSeparatorPair(PreparedNode first, PreparedNode second) =>
        first.HasSemanticContent && second.HasSemanticContent && !first.IsSeparatorBarrier && !second.IsSeparatorBarrier;

    private static double AlignOffset(LayoutAlignment alignment, double remaining) => alignment switch {
        LayoutAlignment.Center => remaining / 2,
        LayoutAlignment.End => remaining,
        _ => 0,
    };

    private static double ApplyConstraint(double natural, AxisConstraint constraint) =>
        constraint.IsDefinite ? constraint.Value : Clamp(natural, constraint.Minimum, constraint.Maximum);

    private static AxisConstraint InsetConstraint(AxisConstraint constraint, double inset) => constraint.IsDefinite
        ? AxisConstraint.Definite(Math.Max(0, constraint.Value - inset))
        : AxisConstraint.Intrinsic(Math.Max(0, constraint.Minimum - inset), Math.Max(0, constraint.Maximum - inset));

    private static double Clamp(double value, double minimum, double maximum) => Math.Clamp(value, minimum, maximum);

    private static double RequireDefinite(AxisConstraint axis, string path) => axis.IsDefinite ? axis.Value
        : throw new UndeterminedAxisException(new ContainerLayoutException(path,
            "A parent-relative length or fill requires a definite axis; an intrinsic maximum does not make it definite."));

    private static void ValidateTree(LayoutNode node, string path, HashSet<string> ids,
        HashSet<LayoutNode> owned, HashSet<LayoutNode> ancestors) {
        if (node is null) {
            throw new ContainerLayoutException(path, "A child node cannot be null.");
        }
        if (ancestors.Contains(node)) {
            throw new ContainerLayoutException(path, "Container ownership contains a cycle.");
        }
        if (!owned.Add(node)) {
            throw new ContainerLayoutException(path, "A node cannot be owned by more than one child slot.");
        }
        if (string.IsNullOrWhiteSpace(node.Id) || node.Id.Any(char.IsControl) || !ids.Add(node.Id)) {
            throw new ContainerLayoutException(path, "Node IDs must be non-empty, unique Ordinal identities without control characters.");
        }
        if (!Enum.IsDefined(node.EmptyBehavior)) {
            throw new ContainerLayoutException(path, "Unsupported empty behavior.");
        }
        if (node is LayoutLeaf leaf) {
            if (!Enum.IsDefined(leaf.Kind)) {
                throw new ContainerLayoutException(path, "Unsupported leaf kind.");
            }
            return;
        }
        if (node is not LayoutContainer container) {
            throw new ContainerLayoutException(path, "Unsupported layout node kind.");
        }
        if (!Enum.IsDefined(container.Kind) || !Enum.IsDefined(container.Direction)
            || !Enum.IsDefined(container.MainAlignment) || container.MainAlignment == LayoutAlignment.Stretch
            || !Enum.IsDefined(container.CrossAlignment) || !Enum.IsDefined(container.Overflow)) {
            throw new ContainerLayoutException(path, "Unsupported container layout or alignment.");
        }
        ValidateNonNegative(container.Gap, path + ".gap");
        ValidateInsets(container.Padding, path + ".padding");
        if (container.Separator is { } separator) {
            ValidateNonNegative(separator.NaturalMainSize, path + ".separator.mainSize");
            if (separator.CrossSize is { } crossSize) {
                ValidateNonNegative(crossSize, path + ".separator.crossSize");
            }
        }
        if (container.Children is null || container.Rows is null || container.Columns is null) {
            throw new ContainerLayoutException(path, "Layout collections cannot be null.");
        }
        if (container.Kind == LayoutContainerKind.Grid && (container.Rows.Count == 0 || container.Columns.Count == 0)) {
            throw new ContainerLayoutException(path, "Grid requires explicit non-empty rows and columns.");
        }
        for (var index = 0; index < container.Rows.Count; index++) {
            ValidateAxisSize(container.Rows[index], $"{path}.rows[{index}]");
        }
        for (var index = 0; index < container.Columns.Count; index++) {
            ValidateAxisSize(container.Columns[index], $"{path}.columns[{index}]");
        }
        var cells = new HashSet<(int Row, int Column)>();
        ancestors.Add(node);
        for (var index = 0; index < container.Children.Count; index++) {
            var slot = container.Children[index];
            var childPath = $"{path}.children[{index}]";
            if (slot is null) {
                throw new ContainerLayoutException(childPath, "A child slot cannot be null.");
            }
            ValidateAxisSize(slot.Width, childPath + ".width");
            ValidateAxisSize(slot.Height, childPath + ".height");
            if ((slot.HorizontalAlignment is { } horizontal && !Enum.IsDefined(horizontal))
                || (slot.VerticalAlignment is { } vertical && !Enum.IsDefined(vertical))) {
                throw new ContainerLayoutException(childPath, "Unsupported child alignment.");
            }
            if (container.Kind == LayoutContainerKind.Grid
                && (slot.Row < 0 || slot.Row >= container.Rows.Count || slot.Column < 0 || slot.Column >= container.Columns.Count
                    || !cells.Add((slot.Row, slot.Column)))) {
                throw new ContainerLayoutException(childPath, "Grid child cells must be in range and have at most one child.");
            }
            ValidateTree(slot.Node, childPath, ids, owned, ancestors);
        }
        ancestors.Remove(node);
    }

    private static void ValidateAxisSize(LayoutAxisSize size, string path) {
        if (size is null || !Enum.IsDefined(size.Mode)) {
            throw new ContainerLayoutException(path, "An axis size requires a supported mode.");
        }
        ValidateNonNegative(size.Minimum, path + ".minimum");
        if (double.IsNaN(size.Maximum) || size.Maximum < size.Minimum || double.IsNegativeInfinity(size.Maximum)) {
            throw new ContainerLayoutException(path, "Axis maximum must be at least the minimum.");
        }
        if (size.Mode == LayoutAxisSizeMode.Fixed) {
            if (size.Length is not { } length || !Enum.IsDefined(length.Reference)) {
                throw new ContainerLayoutException(path, "A fixed axis requires a typed length.");
            }
            ValidateNonNegative(length.Value, path + ".length");
        }
        else if (size.Length is not null) {
            throw new ContainerLayoutException(path, "Only fixed axes carry a length.");
        }
        if (size.Mode == LayoutAxisSizeMode.Fill && (!double.IsFinite(size.Weight) || size.Weight <= 0)) {
            throw new ContainerLayoutException(path, "Fill weight must be positive and finite.");
        }
    }

    private static void ValidateConstraint(AxisConstraint constraint, string path) {
        ValidateNonNegative(constraint.Minimum, path + ".minimum");
        if (double.IsNaN(constraint.Maximum) || constraint.Maximum < constraint.Minimum
            || constraint.IsDefinite && (!double.IsFinite(constraint.Maximum) || constraint.Minimum != constraint.Maximum)) {
            throw new ContainerLayoutException(path, "Invalid axis constraint.");
        }
    }

    private static void ValidateSize(DuSize size, string path, bool allowZero) {
        ValidateNonNegative(size.Width, path + ".width");
        ValidateNonNegative(size.Height, path + ".height");
        if (!allowZero && (size.Width == 0 || size.Height == 0)) {
            throw new ContainerLayoutException(path, "Photo dimensions must be positive.");
        }
    }

    private static void ValidateRect(DuRect rect, string path) {
        ValidateSize(new DuSize(rect.Width, rect.Height), path, allowZero: true);
        if (!double.IsFinite(rect.X) || !double.IsFinite(rect.Y)
            || !double.IsFinite(rect.Right) || !double.IsFinite(rect.Bottom)) {
            throw new ContainerLayoutException(path, "Rectangle coordinates must be finite.");
        }
    }

    private static void ValidateInsets(DuInsets insets, string path) {
        ValidateNonNegative(insets.Left, path + ".left");
        ValidateNonNegative(insets.Top, path + ".top");
        ValidateNonNegative(insets.Right, path + ".right");
        ValidateNonNegative(insets.Bottom, path + ".bottom");
        ValidateNonNegative(insets.Horizontal, path + ".horizontal");
        ValidateNonNegative(insets.Vertical, path + ".vertical");
    }

    private static void ValidateNonNegative(double value, string path) {
        if (!double.IsFinite(value) || value < 0) {
            throw new ContainerLayoutException(path, "Value must be non-negative and finite.");
        }
    }

    private sealed record PreparedNode(LayoutNode Node, DuSize NaturalSize, bool Participates,
        bool HasSemanticContent, bool IsSeparatorBarrier, IReadOnlyList<PreparedChild> Children);
    private sealed record PreparedChild(LayoutChildSlot Slot, PreparedNode Node);
    private sealed class UndeterminedAxisException(ContainerLayoutException diagnostic) : Exception {
        public ContainerLayoutException Diagnostic { get; } = diagnostic;
    }
}
