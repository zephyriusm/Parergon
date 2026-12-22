using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// 容器布局与绘制校验观测探针：未开启作用域时仅执行一次空引用判断，对生产路径零分配、零锁。
/// </summary>
internal static class ContainerLayoutValidationObserver
{
    private static readonly AsyncLocal<Session?> Current = new();

    public static Session BeginScope()
    {
        var previous = Current.Value;
        var session  = new Session(previous);
        Current.Value = session;
        return session;
    }

    public static void RecordDocumentValidation() => Current.Value?.IncrementDocumentValidation();

    public static void RecordTreeValidation() => Current.Value?.IncrementTreeValidation();

    public static void RecordPaintTargetValidation() => Current.Value?.IncrementPaintTargetValidation();

    internal sealed class Session : IDisposable
    {
        private readonly Session? _previous;
        private          int      _documentValidations;
        private          int      _treeValidations;
        private          int      _paintTargetValidations;
        private          int      _disposed;

        public Session(Session? previous)
        {
            _previous = previous;
        }

        public int DocumentValidations    => Volatile.Read(ref _documentValidations);
        public int TreeValidations        => Volatile.Read(ref _treeValidations);
        public int PaintTargetValidations => Volatile.Read(ref _paintTargetValidations);

        public void Reset()
        {
            Interlocked.Exchange(ref _documentValidations, 0);
            Interlocked.Exchange(ref _treeValidations, 0);
            Interlocked.Exchange(ref _paintTargetValidations, 0);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = _previous;
            }
        }

        internal void IncrementDocumentValidation() => Interlocked.Increment(ref _documentValidations);

        internal void IncrementTreeValidation() => Interlocked.Increment(ref _treeValidations);

        internal void IncrementPaintTargetValidation() => Interlocked.Increment(ref _paintTargetValidations);
    }
}

/// <summary>已通过结构完整性与数值契约校验的容器树凭证。</summary>
public sealed class ValidatedLayoutTree
{
    private ValidatedLayoutTree(LayoutContainer root)
    {
        Root = root;
    }

    public LayoutContainer Root
    {
        get;
    }

    public static ValidatedLayoutTree Validate(LayoutContainer root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return ValidateCore(
            root,
            "root",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance),
            new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance),
            leafIds: null,
            containerIds: null,
            separatorIds: null);
    }

    internal static ValidatedLayoutTree ValidateCore(
        LayoutContainer root,
        string rootPath,
        HashSet<string> ids,
        HashSet<LayoutNode> owned,
        HashSet<LayoutNode> ancestors,
        HashSet<string>? leafIds,
        HashSet<string>? containerIds,
        HashSet<string>? separatorIds)
    {
        ContainerLayoutValidationObserver.RecordTreeValidation();
        ContainerLayoutValidation.ValidateNode(root, rootPath, ids, owned, ancestors, leafIds, containerIds,
            separatorIds);
        return new ValidatedLayoutTree(root);
    }
}

/// <summary>已通过全文档结构、放置约束与索引构建校验的容器布局文档凭证。</summary>
public sealed class ValidatedLayoutDocument
{
    private ValidatedLayoutDocument(
        ContainerLayoutDocument document,
        IReadOnlyDictionary<string, ValidatedLayoutTree> infoBars,
        IReadOnlyDictionary<string, ContainerPlacement> placements,
        IReadOnlyList<OverlayContainerPlacement> overlays,
        IReadOnlySet<string> leafIds,
        IReadOnlySet<string> containerIds,
        IReadOnlySet<string> separatorIds)
    {
        Document     = document;
        InfoBars     = infoBars;
        Placements   = placements;
        Overlays     = overlays;
        LeafIds      = leafIds;
        ContainerIds = containerIds;
        SeparatorIds = separatorIds;
    }

    public ContainerLayoutDocument Document
    {
        get;
    }

    internal IReadOnlyDictionary<string, ValidatedLayoutTree> InfoBars
    {
        get;
    }

    internal IReadOnlyDictionary<string, ContainerPlacement> Placements
    {
        get;
    }

    internal IReadOnlyList<OverlayContainerPlacement> Overlays
    {
        get;
    }

    internal IReadOnlySet<string> LeafIds
    {
        get;
    }

    internal IReadOnlySet<string> ContainerIds
    {
        get;
    }

    internal IReadOnlySet<string> SeparatorIds
    {
        get;
    }

    public static ValidatedLayoutDocument Validate(ContainerLayoutDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ContainerLayoutValidationObserver.RecordDocumentValidation();

        if (document.Canvas is null)
        {
            throw new ContainerLayoutException("canvas", "Canvas composition policy is required.");
        }

        if (document.Canvas.MinimumAspectRatio is { } ratio && (!double.IsFinite(ratio) || ratio <= 0))
        {
            throw new ContainerLayoutException("canvas.minimumAspectRatio",
                "Minimum aspect ratio must be positive and finite.");
        }

        if (document.Canvas.WidthExpansionSide is not (CanvasSide.Left or CanvasSide.Right))
        {
            throw new ContainerLayoutException("canvas.widthExpansionSide",
                "Canvas width can expand only into a left or right content placement.");
        }

        if (document.InfoBars is null)
        {
            throw new ContainerLayoutException("infoBars", "InfoBars collection cannot be null.");
        }

        if (document.Placements is null)
        {
            throw new ContainerLayoutException("placements", "Placements collection cannot be null.");
        }

        if (document.Frame is null)
        {
            throw new ContainerLayoutException("frame", "Frame definition is required.");
        }

        var infoBars     = new Dictionary<string, ValidatedLayoutTree>(StringComparer.Ordinal);
        var nodeIds      = new HashSet<string>(StringComparer.Ordinal);
        var nodes        = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
        var ancestors    = new HashSet<LayoutNode>(ReferenceEqualityComparer.Instance);
        var leafIds      = new HashSet<string>(StringComparer.Ordinal);
        var containerIds = new HashSet<string>(StringComparer.Ordinal);
        var separatorIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var bar in document.InfoBars)
        {
            if (bar is null)
            {
                throw new ContainerLayoutException("infoBars", "InfoBar entry cannot be null.");
            }

            ContainerLayoutValidation.ValidateIdentity(bar.Id, "infoBars");
            if (infoBars.ContainsKey(bar.Id))
            {
                throw new ContainerLayoutException("infoBars", "Duplicate InfoBar identity.");
            }

            if (bar.Root is null)
            {
                throw new ContainerLayoutException($"infoBars[{bar.Id}].root", "InfoBar root cannot be null.");
            }

            var validatedTree = ValidatedLayoutTree.ValidateCore(
                bar.Root,
                $"infoBars[{bar.Id}].root",
                nodeIds,
                nodes,
                ancestors,
                leafIds,
                containerIds,
                separatorIds);
            infoBars.Add(bar.Id, validatedTree);
        }

        var placements = new Dictionary<string, ContainerPlacement>(StringComparer.Ordinal);
        var overlays   = new List<OverlayContainerPlacement>();
        foreach (var placement in document.Placements)
        {
            if (placement is null)
            {
                throw new ContainerLayoutException("placements", "Placement entry cannot be null.");
            }

            var path = $"placements[{placement.Id}]";
            ContainerLayoutValidation.ValidateIdentity(placement.Id, path);
            if (!placements.TryAdd(placement.Id, placement) || !infoBars.ContainsKey(placement.InfoBarId))
            {
                throw new ContainerLayoutException(path, "Duplicate placement or unknown InfoBar.");
            }

            ContainerLayoutValidation.ValidateInsets(placement.Inset, path);
            if (!Enum.IsDefined(placement.EmptyBehavior))
            {
                throw new ContainerLayoutException(path, "Unknown placement empty policy.");
            }

            if (placement is FrameContainerPlacement frame)
            {
                if (!Enum.IsDefined(frame.Span))
                {
                    throw new ContainerLayoutException(path + ".span", "Unknown structural placement span.");
                }

                ContainerLayoutValidation.ValidateAxisSize(frame.Thickness, path + ".thickness",
                    enforceStaticDuFixedRange: true);
                if (frame.Thickness.Mode == LayoutAxisSizeMode.Fill
                    || HasParentRelativeReference(frame.Thickness.Length)
                    || HasParentRelativeReference(frame.Thickness.MinimumLength)
                    || HasParentRelativeReference(frame.Thickness.MaximumLength))
                {
                    throw new ContainerLayoutException(path,
                        "Frame thickness cannot use fill or parent-relative lengths.");
                }
            }
            else if (placement is OverlayContainerPlacement overlay)
            {
                ContainerLayoutValidation.ValidateAxisSize(overlay.Width, path + ".width",
                    enforceStaticDuFixedRange: true);
                ContainerLayoutValidation.ValidateAxisSize(overlay.Height, path + ".height",
                    enforceStaticDuFixedRange: true);
                if (overlay.Reference is null
                    || !double.IsFinite(overlay.OffsetX) || !double.IsFinite(overlay.OffsetY)
                    || !Enum.IsDefined(overlay.Anchor) || !Enum.IsDefined(overlay.Clip)
                    || !Enum.IsDefined(overlay.Reference.Kind))
                {
                    throw new ContainerLayoutException(path, "Invalid overlay positioning policy.");
                }

                if (overlay.OffsetXLength is { } x)
                {
                    ContainerLayoutValidation.ValidateOffsetLength(x, path + ".offset.x");
                }

                if (overlay.OffsetYLength is { } y)
                {
                    ContainerLayoutValidation.ValidateOffsetLength(y, path + ".offset.y");
                }

                if (overlay.Reference.Kind != LayoutOverlayReferenceKind.FramePlacement &&
                    overlay.Reference.PlacementId is not null)
                {
                    throw new ContainerLayoutException(path,
                        "Only a structural reference accepts a placement identity.");
                }

                overlays.Add(overlay);
            }
            else
            {
                throw new ContainerLayoutException(path, "Unknown placement kind.");
            }
        }

        var uses = placements.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (var side in ContainerLayoutValidation.AllCanvasSides)
        {
            var edge = document.Frame.GetSide(side);
            var path = $"frame.{side}";
            if (edge is null)
            {
                throw new ContainerLayoutException(path, "Frame side cannot be null.");
            }

            if (edge.Kind == FrameSideType.InfoBar)
            {
                if (edge.Thickness is not null || edge.PlacementId is null
                                               || !placements.TryGetValue(edge.PlacementId, out var placement)
                                               || placement is not FrameContainerPlacement)
                {
                    throw new ContainerLayoutException(path, "Frame side must reference a structural placement only.");
                }

                if (placement is FrameContainerPlacement { Span: LayoutFrameSpan.Canvas }
                    && side is CanvasSide.Top or CanvasSide.Bottom)
                {
                    throw new ContainerLayoutException($"placements[{placement.Id}].span",
                        "Canvas span is supported only for left and right placements.");
                }

                uses[edge.PlacementId]++;
            }
            else if (edge.Kind == FrameSideType.Border)
            {
                if (edge.Thickness is null || edge.PlacementId is not null)
                {
                    throw new ContainerLayoutException(path, "Border requires only a thickness.");
                }

                ContainerLayoutValidation.ValidateNonParentLength(edge.Thickness, path);
            }
            else if (edge.Kind != FrameSideType.None || edge.Thickness is not null || edge.PlacementId is not null)
            {
                throw new ContainerLayoutException(path, "Invalid empty frame side.");
            }
        }

        foreach (var placement in document.Placements)
        {
            var path = $"placements[{placement.Id}]";
            if (placement is FrameContainerPlacement && uses[placement.Id] != 1)
            {
                throw new ContainerLayoutException(path,
                    "A structural placement must be owned by exactly one frame side.");
            }

            if (placement is OverlayContainerPlacement
                {
                    Reference.Kind: LayoutOverlayReferenceKind.FramePlacement
                } overlay
                && (overlay.Reference.PlacementId is null
                    || !placements.TryGetValue(overlay.Reference.PlacementId, out var target)
                    || target is not FrameContainerPlacement))
            {
                throw new ContainerLayoutException(path, "Overlay reference must identify a structural placement.");
            }
        }

        if (document.Canvas.MinimumAspectRatio is not null)
        {
            var target = document.Frame.GetSide(document.Canvas.WidthExpansionSide);
            if (target.Kind != FrameSideType.InfoBar || target.PlacementId is null
                                                     || placements[target.PlacementId] is not FrameContainerPlacement
                                                     {
                                                         Thickness.Mode: LayoutAxisSizeMode.Content
                                                     })
            {
                throw new ContainerLayoutException("canvas.widthExpansionSide",
                    "Minimum aspect ratio requires a content-sized structural placement on the selected side.");
            }
        }

        return new ValidatedLayoutDocument(
            document,
            infoBars,
            placements,
            overlays.AsReadOnly(),
            leafIds,
            containerIds,
            separatorIds);
    }

    private static bool HasParentRelativeReference(LayoutLength? length) =>
        length?.Reference is LayoutLengthReference.ParentWidth or LayoutLengthReference.ParentHeight;
}

/// <summary>已通过布局与绘制目标归属校验的容器绘制文档凭证。</summary>
public sealed class ValidatedPaintDocument
{
    private ValidatedPaintDocument(ContainerPaintDocument document, ValidatedLayoutDocument layout)
    {
        Document = document;
        Layout   = layout;
    }

    public ContainerPaintDocument Document
    {
        get;
    }

    public ValidatedLayoutDocument Layout
    {
        get;
    }

    public static ValidatedPaintDocument Validate(ContainerPaintDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        ValidatePhotoCornerRadius(document);
        if (document.Layout is null)
        {
            throw new ContainerLayoutException("layout", "Container layout document is required.");
        }

        var validatedLayout = ValidatedLayoutDocument.Validate(document.Layout);
        return ValidatePaintDocumentCore(document, validatedLayout);
    }

    public static ValidatedPaintDocument Validate(
        ContainerPaintDocument document,
        ValidatedLayoutDocument validatedLayout)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(validatedLayout);
        if (!ReferenceEquals(document.Layout, validatedLayout.Document))
        {
            throw new ArgumentException(
                "Validated layout document does not match the supplied paint document.",
                nameof(validatedLayout));
        }

        ValidatePhotoCornerRadius(document);
        return ValidatePaintDocumentCore(document, validatedLayout);
    }

    private static void ValidatePhotoCornerRadius(ContainerPaintDocument document)
    {
        if (!double.IsFinite(document.PhotoCornerRadiusDu) || document.PhotoCornerRadiusDu < 0)
        {
            throw new ContainerLayoutException("photo.cornerRadius", "Photo radius must be non-negative and finite.");
        }

        if (!double.IsFinite(document.PhotoShadowDu) || document.PhotoShadowDu < 0)
        {
            throw new ContainerLayoutException("photo.shadow", "Photo shadow must be non-negative and finite.");
        }
    }

    private static ValidatedPaintDocument ValidatePaintDocumentCore(
        ContainerPaintDocument document,
        ValidatedLayoutDocument validatedLayout)
    {
        ArgumentNullException.ThrowIfNull(document.Leaves);
        ArgumentNullException.ThrowIfNull(document.Decorations);
        ArgumentNullException.ThrowIfNull(document.SeparatorColors);
        ArgumentNullException.ThrowIfNull(document.GlyphSeparators);
        ArgumentNullException.ThrowIfNull(document.SeparatorKinds);

        ContainerLayoutValidationObserver.RecordPaintTargetValidation();

        CheckTargets(document.Leaves.Keys, validatedLayout.LeafIds, "leaves");
        CheckTargets(document.Decorations.Keys, validatedLayout.ContainerIds, "decorations");
        CheckTargets(document.SeparatorColors.Keys, validatedLayout.SeparatorIds, "separators");
        CheckTargets(document.GlyphSeparators.Keys, validatedLayout.SeparatorIds, "separators");
        CheckTargets(document.SeparatorKinds.Keys, validatedLayout.SeparatorIds, "separators");

        return new ValidatedPaintDocument(document, validatedLayout);
    }

    private static void CheckTargets(IEnumerable<string> supplied, IReadOnlySet<string> supported, string path)
    {
        foreach (var id in supplied)
        {
            if (!supported.Contains(id))
            {
                throw new ContainerLayoutException($"paint.{path}[{id}]",
                    "Paint target does not exist or has the wrong node kind.");
            }
        }
    }
}

/// <summary>容器布局树、放置参数与数值边界的单一权威校验原语。</summary>
internal static class ContainerLayoutValidation
{
    internal static readonly CanvasSide[] AllCanvasSides =
    [
        CanvasSide.Top, CanvasSide.Right, CanvasSide.Bottom, CanvasSide.Left,
    ];

    internal static void ValidateNode(
        LayoutNode node,
        string path,
        HashSet<string> ids,
        HashSet<LayoutNode> owned,
        HashSet<LayoutNode> ancestors,
        HashSet<string>? leafIds = null,
        HashSet<string>? containerIds = null,
        HashSet<string>? separatorIds = null)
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

            leafIds?.Add(leaf.Id);
            return;
        }

        if (node is not LayoutContainer container)
        {
            throw new ContainerLayoutException(path, "Unsupported layout node kind.");
        }

        if (!Enum.IsDefined(container.Kind) || !Enum.IsDefined(container.Direction)
                                            || !Enum.IsDefined(container.MainAlignment)
                                            || container.MainAlignment == LayoutAlignment.Stretch
                                            || !Enum.IsDefined(container.CrossAlignment)
                                            || container.CrossAlignment == LayoutAlignment.SpaceBetween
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
            ValidateAxisSize(container.Rows[index], $"{path}.rows[{index}]", enforceStaticDuFixedRange: false);
        }

        for (var index = 0; index < container.Columns.Count; index++)
        {
            ValidateAxisSize(container.Columns[index], $"{path}.columns[{index}]", enforceStaticDuFixedRange: false);
        }

        containerIds?.Add(container.Id);
        if (container.Separator is not null)
        {
            separatorIds?.Add(container.Id);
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

            ValidateAxisSize(slot.Width, childPath + ".width", enforceStaticDuFixedRange: false);
            ValidateAxisSize(slot.Height, childPath + ".height", enforceStaticDuFixedRange: false);
            if ((slot.HorizontalAlignment is { } horizontal
                 && (!Enum.IsDefined(horizontal) || horizontal == LayoutAlignment.SpaceBetween))
                || (slot.VerticalAlignment is { } vertical
                    && (!Enum.IsDefined(vertical) || vertical == LayoutAlignment.SpaceBetween)))
            {
                throw new ContainerLayoutException(childPath, "Unsupported child alignment.");
            }

            if (container.Kind == LayoutContainerKind.Grid
                && (slot.Row < 0 || slot.Row >= container.Rows.Count
                                 || slot.Column < 0 || slot.Column >= container.Columns.Count
                                 || !cells.Add((slot.Row, slot.Column))))
            {
                throw new ContainerLayoutException(childPath,
                    "Grid child cells must be in range and have at most one child.");
            }

            ValidateNode(slot.Node, childPath, ids, owned, ancestors, leafIds, containerIds, separatorIds);
        }

        ancestors.Remove(node);
    }

    internal static void ValidateAxisSize(LayoutAxisSize size, string path, bool enforceStaticDuFixedRange)
    {
        if (size is null || !Enum.IsDefined(size.Mode))
        {
            throw new ContainerLayoutException(path, "An axis size requires a supported mode.");
        }

        if (size.MinimumLength is null)
        {
            ValidateNonNegative(size.Minimum, path + ".minimum");
        }
        else
        {
            ValidateLength(size.MinimumLength, path + ".minimum");
        }

        if (size.MaximumLength is { } max)
        {
            ValidateLength(max, path + ".maximum");
        }
        else if (double.IsNaN(size.Maximum) || size.Maximum < 0
                                            || size.MinimumLength is null && size.Maximum < size.Minimum)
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
            if (enforceStaticDuFixedRange
                && length.Reference == LayoutLengthReference.Du
                && size.MinimumLength is null && size.MaximumLength is null
                && (length.Value < size.Minimum || length.Value > size.Maximum))
            {
                throw new ContainerLayoutException(path, "Fixed extent must satisfy its limits.");
            }
        }
        else if (size.Length is not null)
        {
            throw new ContainerLayoutException(path, "Only fixed axes carry a length.");
        }

        if ((size.Mode == LayoutAxisSizeMode.Fill || enforceStaticDuFixedRange)
            && (!double.IsFinite(size.Weight) || size.Weight <= 0))
        {
            throw new ContainerLayoutException(path, "Fill weight must be positive and finite.");
        }
    }

    internal static void ValidateLength(LayoutLength length, string path)
    {
        ValidateNonNegative(length.Value, path);
        if (!Enum.IsDefined(length.Reference))
        {
            throw new ContainerLayoutException(path, "Unsupported length reference.");
        }
    }

    internal static void ValidateNonParentLength(LayoutLength length, string path)
    {
        ValidateNonNegative(length.Value, path);
        if (length.Reference is not (LayoutLengthReference.Du
            or LayoutLengthReference.PhotoWidth
            or LayoutLengthReference.PhotoHeight))
        {
            throw new ContainerLayoutException(path, "This length cannot depend on the parent or final canvas.");
        }
    }

    internal static void ValidateOffsetLength(LayoutLength length, string path)
    {
        if (!double.IsFinite(length.Value) || !Enum.IsDefined(length.Reference))
        {
            throw new ContainerLayoutException(path, "Offset must be finite with a supported reference.");
        }
    }

    internal static void ValidateConstraint(AxisConstraint constraint, string path)
    {
        ValidateNonNegative(constraint.Minimum, path + ".minimum");
        if (double.IsNaN(constraint.Maximum) || constraint.Maximum < constraint.Minimum
                                             || constraint.IsDefinite && (!double.IsFinite(constraint.Maximum) ||
                                                                          constraint.Minimum != constraint.Maximum))
        {
            throw new ContainerLayoutException(path, "Invalid axis constraint.");
        }
    }

    internal static void ValidateSize(DuSize size, string path, bool allowZero)
    {
        ValidateNonNegative(size.Width, path + ".width");
        ValidateNonNegative(size.Height, path + ".height");
        if (!allowZero && (size.Width == 0 || size.Height == 0))
        {
            throw new ContainerLayoutException(path, "Photo dimensions must be positive.");
        }
    }

    internal static void ValidateRect(DuRect rect, string path)
    {
        ValidateSize(new DuSize(rect.Width, rect.Height), path, allowZero: true);
        if (!double.IsFinite(rect.X) || !double.IsFinite(rect.Y)
                                     || !double.IsFinite(rect.Right) || !double.IsFinite(rect.Bottom))
        {
            throw new ContainerLayoutException(path, "Rectangle coordinates must be finite.");
        }
    }

    internal static void ValidateInsets(DuInsets insets, string path)
    {
        ValidateNonNegative(insets.Left, path + ".left");
        ValidateNonNegative(insets.Top, path + ".top");
        ValidateNonNegative(insets.Right, path + ".right");
        ValidateNonNegative(insets.Bottom, path + ".bottom");
        ValidateNonNegative(insets.Horizontal, path + ".horizontal");
        ValidateNonNegative(insets.Vertical, path + ".vertical");
    }

    internal static void ValidateNonNegative(double value, string path)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ContainerLayoutException(path, "Value must be non-negative and finite.");
        }
    }

    internal static void ValidateIdentity(string id, string path)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl))
        {
            throw new ContainerLayoutException(path, "Identity must be non-empty and contain no control characters.");
        }
    }
}
