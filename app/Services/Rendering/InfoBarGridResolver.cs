using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Resolves compact logical InfoBar rows entirely in Managed code. Columns are
/// content-width anchors, never horizontal clipping cells; every item receives
/// a full-content-width horizontal clip and its logical row-span vertical clip.
/// </summary>
public sealed class InfoBarGridResolver
{
    public ResolvedInfoBarGridLayout Resolve(
        string infoBarId,
        PixelRect contentBounds,
        double itemGapPx,
        double rowGapPx,
        IReadOnlyList<InfoBarGridItem> items,
        Func<InfoBarGridItem, InfoBarRowSizingContribution> resolveRowSizing,
        Func<InfoBarGridItem, ContentPixelRect, InfoBarIntrinsicSize> resolveVisibleIntrinsicSize,
        Func<InfoBarGridItem, bool>? canShrinkHorizontally = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(infoBarId);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(resolveRowSizing);
        ArgumentNullException.ThrowIfNull(resolveVisibleIntrinsicSize);
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contentBounds), "InfoBar content bounds must be positive.");
        }

        ValidateGap(itemGapPx, nameof(itemGapPx), "Item gap");
        ValidateGap(rowGapPx, nameof(rowGapPx), "Row gap");
        if (items.Count == 0)
        {
            throw new ArgumentException("An InfoBar requires at least one declared item.", nameof(items));
        }

        ValidateItems(infoBarId, items);
        var rowCount = GetRowCount(items);
        if (rowCount > int.MaxValue)
        {
            throw new ArgumentException(
                $"InfoBar '{infoBarId}' rowCount cannot be represented by the Managed resolver.",
                nameof(items));
        }

        var rowAccumulators = BuildRowAccumulators(infoBarId, rowCount, items, resolveRowSizing);
        var content = new ContentPixelRect(
            contentBounds.X,
            contentBounds.Y,
            contentBounds.Width,
            contentBounds.Height);
        var rows = BuildRows(infoBarId, content, rowGapPx, rowAccumulators);
        var visibleItems = MeasureVisibleItems(
            items,
            rows,
            content,
            resolveVisibleIntrinsicSize);
        var resolvedItems = ResolveHorizontalItems(content, itemGapPx, visibleItems, canShrinkHorizontally);

        return new ResolvedInfoBarGridLayout(
            rowCount,
            Array.AsReadOnly(rows.ToArray()),
            Array.AsReadOnly(resolvedItems.ToArray()));
    }

    private static RowSizingAccumulator[] BuildRowAccumulators(
        string infoBarId,
        uint rowCount,
        IReadOnlyList<InfoBarGridItem> items,
        Func<InfoBarGridItem, InfoBarRowSizingContribution> resolveRowSizing)
    {
        var accumulators = Enumerable.Range(0, checked((int)rowCount))
            .Select(_ => new RowSizingAccumulator())
            .ToArray();
        foreach (var item in items)
        {
            if (item.RowSpan != 1)
            {
                continue;
            }

            var contribution = resolveRowSizing(item)
                ?? throw new InvalidOperationException(
                    $"InfoBar '{infoBarId}' item '{item.Id}' returned no row sizing contribution.");
            var accumulator = accumulators[checked((int)item.Row)];
            switch (contribution.Kind)
            {
                case InfoBarRowSizingKind.None:
                    break;

                case InfoBarRowSizingKind.Text:
                    accumulator.AddText(infoBarId, item, contribution);
                    break;

                case InfoBarRowSizingKind.NonText:
                    accumulator.AddNonText(infoBarId, item, contribution);
                    break;

                default:
                    throw new InvalidOperationException(
                        $"InfoBar '{infoBarId}' item '{item.Id}' has an unsupported row sizing kind.");
            }
        }

        for (uint row = 0; row < rowCount; row++)
        {
            if (!accumulators[checked((int)row)].HasSizingContribution)
            {
                throw new InvalidOperationException(
                    $"InfoBar '{infoBarId}' logical row {row} has no rowSpan=1 sizing item.");
            }
        }

        return accumulators;
    }

    private static List<ResolvedInfoBarLogicalRow> BuildRows(
        string infoBarId,
        ContentPixelRect content,
        double rowGapPx,
        IReadOnlyList<RowSizingAccumulator> accumulators)
    {
        var naturalHeights = accumulators
            .Select(accumulator => accumulator.GetNaturalHeight(infoBarId))
            .ToArray();
        var rowsHeight = naturalHeights.Aggregate(
            0d,
            (total, height) => CheckedAdd(total, height, "InfoBar logical row height"));
        var gapsHeight = rowGapPx * Math.Max(accumulators.Count - 1, 0);
        if (!double.IsFinite(gapsHeight))
        {
            throw new InvalidOperationException("InfoBar logical row gaps cannot be represented as final pixels.");
        }

        var groupHeight = CheckedAdd(rowsHeight, gapsHeight, "InfoBar compact content group height");
        var freeSpace = content.Height - groupHeight;
        if (!double.IsFinite(freeSpace))
        {
            throw new InvalidOperationException("InfoBar vertical free space cannot be represented as final pixels.");
        }

        var currentTop = CheckedAdd(
            content.Y,
            Math.Floor(freeSpace / 2d),
            "InfoBar compact content group position");
        var rows = new List<ResolvedInfoBarLogicalRow>(accumulators.Count);
        for (var index = 0; index < accumulators.Count; index++)
        {
            var accumulator = accumulators[index];
            var rowHeight = naturalHeights[index];
            var bounds = new ContentPixelRect(content.X, currentTop, content.Width, rowHeight);
            var textBandHeight = accumulator.TextBandHeightPx;
            double? baseline = null;
            if (textBandHeight > 0d)
            {
                var textBandOffset = Math.Floor((rowHeight - textBandHeight) / 2d);
                baseline = CheckedAdd(
                    CheckedAdd(currentTop, textBandOffset, "InfoBar text band position"),
                    accumulator.MaxTextAscentPx,
                    "InfoBar text baseline position");
            }

            rows.Add(new ResolvedInfoBarLogicalRow(
                checked((uint)index),
                bounds,
                baseline,
                textBandHeight));
            currentTop = CheckedAdd(currentTop, rowHeight, "InfoBar row position");
            if (index < accumulators.Count - 1)
            {
                currentTop = CheckedAdd(currentTop, rowGapPx, "InfoBar row gap position");
            }
        }

        return rows;
    }

    private static List<MeasuredGridItem> MeasureVisibleItems(
        IReadOnlyList<InfoBarGridItem> items,
        IReadOnlyList<ResolvedInfoBarLogicalRow> rows,
        ContentPixelRect content,
        Func<InfoBarGridItem, ContentPixelRect, InfoBarIntrinsicSize> resolveVisibleIntrinsicSize)
    {
        var measured = new List<MeasuredGridItem>();
        foreach (var item in items)
        {
            if (!item.IsVisible)
            {
                continue;
            }

            var spanBounds = GetSpanBounds(rows, content, item);
            var size = ValidateIntrinsicSize(
                resolveVisibleIntrinsicSize(item, spanBounds),
                item.Id);
            var clipBounds = IntersectVertically(content, spanBounds);
            if (clipBounds is null)
            {
                continue;
            }

            measured.Add(new MeasuredGridItem(item, spanBounds, clipBounds.Value, size));
        }

        return measured;
    }

    private static List<ResolvedInfoBarGridItem> ResolveHorizontalItems(
        ContentPixelRect content,
        double itemGapPx,
        IReadOnlyList<MeasuredGridItem> measuredItems,
        Func<InfoBarGridItem, bool>? canShrinkHorizontally)
    {
        var groups = measuredItems
                     .GroupBy(static item => new GroupKey(item.Item.Row, item.Item.RowSpan, item.Item.Column))
                     .OrderBy(static group => group.Key.Row)
                     .ThenBy(static group => group.Key.RowSpan)
                     .ThenBy(static group => group.Key.Column)
                     .Select(group => new MeasuredGridGroup(group.Key,
                         group.OrderBy(static item => item.Item.Order).ToArray()))
                     .ToArray();
        var resolved = new List<ResolvedInfoBarGridItem>(measuredItems.Count);
        foreach (var group in groups)
        {
            var ordered = group.Items;
            var availableWidth = ResolveLogoGroupAvailableWidth(
                content, itemGapPx, group, groups, canShrinkHorizontally);
            FitLogoGroup(ordered, availableWidth, itemGapPx, canShrinkHorizontally);
            var groupWidth = GetGroupWidth(ordered, itemGapPx);
            if (group.Key.Column == InfoBarColumn.Right)
            {
                // A right group is anchored at its physical right edge. Lower
                // order values sit closest to that anchor, then the group grows
                // leftward without changing the group-level Grid geometry.
                var cursor = CheckedAdd(content.X, content.Width, "InfoBar right group anchor");
                for (var index = 0; index < ordered.Length; index++)
                {
                    var item = ordered[index];
                    cursor -= item.Size.WidthPx;
                    if (!double.IsFinite(cursor))
                    {
                        throw new InvalidOperationException("InfoBar right item position cannot be represented as final pixels.");
                    }

                    resolved.Add(new ResolvedInfoBarGridItem(
                        item.Item.Id,
                        cursor,
                        item.Size.WidthPx,
                        item.SpanBounds,
                        item.ClipBounds));
                    if (index < ordered.Length - 1)
                    {
                        cursor -= itemGapPx;
                        if (!double.IsFinite(cursor))
                        {
                            throw new InvalidOperationException("InfoBar right item gap position cannot be represented as final pixels.");
                        }
                    }
                }

                continue;
            }

            var itemX = ResolveGroupX(content, groupWidth, group.Key.Column);
            for (var index = 0; index < ordered.Length; index++)
            {
                var item = ordered[index];
                resolved.Add(new ResolvedInfoBarGridItem(
                    item.Item.Id,
                    itemX,
                    item.Size.WidthPx,
                    item.SpanBounds,
                    item.ClipBounds));
                itemX = CheckedAdd(itemX, item.Size.WidthPx, "InfoBar item position");
                if (index < ordered.Length - 1)
                {
                    itemX = CheckedAdd(itemX, itemGapPx, "InfoBar item gap position");
                }
            }
        }

        return resolved;
    }

    private static double ResolveLogoGroupAvailableWidth(
        ContentPixelRect content,
        double itemGapPx,
        MeasuredGridGroup group,
        IReadOnlyList<MeasuredGridGroup> groups,
        Func<InfoBarGridItem, bool>? canShrink)
    {
        if (canShrink is null || !group.Items.Any(item => canShrink(item.Item)))
        {
            return content.Width;
        }

        var left = content.X;
        var right = content.X + content.Width;
        var span = group.Items[0].SpanBounds;
        foreach (var obstacle in groups)
        {
            // Fixed groups retain their existing anchor and natural width.
            // Only groups that share a vertical range can constrain a logo.
            if (obstacle.Key.Column == group.Key.Column
                || obstacle.Items.Any(item => canShrink(item.Item)))
            {
                continue;
            }
            var obstacleSpan = obstacle.Items[0].SpanBounds;
            if (span.Y >= obstacleSpan.Y + obstacleSpan.Height
                || obstacleSpan.Y >= span.Y + span.Height)
            {
                continue;
            }

            var obstacleWidth = GetGroupWidth(obstacle.Items, itemGapPx);
            var obstacleLeft = ResolveGroupX(content, obstacleWidth, obstacle.Key.Column);
            if (obstacle.Key.Column == InfoBarColumn.Left
                || group.Key.Column == InfoBarColumn.Right)
            {
                left = Math.Max(left, obstacleLeft + obstacleWidth + itemGapPx);
            }
            if (obstacle.Key.Column == InfoBarColumn.Right
                || group.Key.Column == InfoBarColumn.Left)
            {
                right = Math.Min(right, obstacleLeft - itemGapPx);
            }
        }

        // Preserve the original anchor. A centered group must fit equally far
        // on both sides of the content center even when only one side is busy.
        var center = content.X + content.Width / 2d;
        var availableWidth = group.Key.Column switch
        {
            InfoBarColumn.Left => right - content.X,
            InfoBarColumn.Right => content.X + content.Width - left,
            InfoBarColumn.Center => 2d * Math.Min(center - left, right - center),
            _ => throw new ArgumentOutOfRangeException(nameof(group), "Unsupported InfoBar column."),
        };
        return Math.Max(0d, Math.Min(content.Width, availableWidth));
    }

    private static void FitLogoGroup(MeasuredGridItem[] items, double availableWidth,
        double itemGapPx, Func<InfoBarGridItem, bool>? canShrink) {
        if (canShrink is null || GetGroupWidth(items, itemGapPx) <= availableWidth) {
            return;
        }
        var flexibleWidth = items.Where(item => canShrink(item.Item)).Sum(item => item.Size.WidthPx);
        if (flexibleWidth <= 0d) {
            return;
        }
        var fixedWidth = items.Where(item => !canShrink(item.Item)).Sum(item => item.Size.WidthPx)
            + itemGapPx * Math.Max(0, items.Length - 1);
        var remaining = availableWidth - fixedWidth;
        if (remaining <= 0d) {
            return;
        }
        var scale = Math.Min(1d, remaining / flexibleWidth);
        for (var index = 0; index < items.Length; index++) {
            if (canShrink(items[index].Item)) {
                var size = items[index].Size;
                items[index] = items[index] with {
                    Size = new InfoBarIntrinsicSize(size.WidthPx * scale, size.HeightPx * scale),
                };
            }
        }
    }

    private static void ValidateItems(string infoBarId, IReadOnlyList<InfoBarGridItem> items)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var groupOrders = new HashSet<(uint Row, uint RowSpan, InfoBarColumn Column, uint Order)>();
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
            {
                throw new ArgumentException(
                    $"InfoBar '{infoBarId}' item IDs must be non-blank and unique.",
                    nameof(items));
            }

            if (item.RowSpan == 0 || item.Row > uint.MaxValue - item.RowSpan)
            {
                throw new ArgumentException(
                    $"InfoBar '{infoBarId}' item '{item.Id}' has invalid row {item.Row} and rowSpan {item.RowSpan}.",
                    nameof(items));
            }

            if (!Enum.IsDefined(item.Column))
            {
                throw new ArgumentException(
                    $"InfoBar '{infoBarId}' item '{item.Id}' has an unsupported column.",
                    nameof(items));
            }

            if (!groupOrders.Add((item.Row, item.RowSpan, item.Column, item.Order)))
            {
                throw new ArgumentException(
                    $"InfoBar '{infoBarId}' item '{item.Id}' duplicates order {item.Order} in row {item.Row}, rowSpan {item.RowSpan}, column {item.Column}.",
                    nameof(items));
            }
        }
    }

    private static uint GetRowCount(IReadOnlyList<InfoBarGridItem> items)
    {
        uint rowCount = 0;
        foreach (var item in items)
        {
            rowCount = Math.Max(rowCount, checked(item.Row + item.RowSpan));
        }

        return rowCount;
    }

    private static ContentPixelRect GetSpanBounds(
        IReadOnlyList<ResolvedInfoBarLogicalRow> rows,
        ContentPixelRect content,
        InfoBarGridItem item)
    {
        var first = rows[checked((int)item.Row)].Bounds;
        var lastIndex = checked(item.Row + item.RowSpan - 1);
        var last = rows[checked((int)lastIndex)].Bounds;
        var bottom = CheckedAdd(last.Y, last.Height, "InfoBar row-span bottom");
        return new ContentPixelRect(content.X, first.Y, content.Width, bottom - first.Y);
    }

    private static ContentPixelRect? IntersectVertically(
        ContentPixelRect content,
        ContentPixelRect spanBounds)
    {
        var contentBottom = CheckedAdd(content.Y, content.Height, "InfoBar content bottom");
        var spanBottom = CheckedAdd(spanBounds.Y, spanBounds.Height, "InfoBar row-span bottom");
        var top = Math.Max(content.Y, spanBounds.Y);
        var bottom = Math.Min(contentBottom, spanBottom);
        if (bottom <= top)
        {
            return null;
        }

        return new ContentPixelRect(content.X, top, content.Width, bottom - top);
    }

    private static InfoBarIntrinsicSize ValidateIntrinsicSize(InfoBarIntrinsicSize size, string itemId)
    {
        ArgumentNullException.ThrowIfNull(size);
        if (!double.IsFinite(size.WidthPx) || size.WidthPx <= 0
            || !double.IsFinite(size.HeightPx) || size.HeightPx <= 0)
        {
            throw new InvalidOperationException(
                $"InfoBar item '{itemId}' returned a non-positive or non-finite intrinsic size.");
        }

        return size;
    }

    private static double GetGroupWidth(IReadOnlyList<MeasuredGridItem> items, double itemGapPx)
    {
        var width = 0d;
        foreach (var item in items)
        {
            width = CheckedAdd(width, item.Size.WidthPx, "InfoBar group width");
        }

        if (items.Count > 1)
        {
            width = CheckedAdd(
                width,
                itemGapPx * (items.Count - 1),
                "InfoBar group gap width");
        }

        return width;
    }

    private static double ResolveGroupX(ContentPixelRect content, double groupWidth, InfoBarColumn column)
    {
        var x = column switch
        {
            InfoBarColumn.Left => content.X,
            InfoBarColumn.Center => content.X + ((content.Width - groupWidth) / 2d),
            InfoBarColumn.Right => content.X + content.Width - groupWidth,
            _ => throw new ArgumentOutOfRangeException(nameof(column), column, "Unsupported InfoBar column."),
        };
        if (!double.IsFinite(x))
        {
            throw new InvalidOperationException("InfoBar group position cannot be represented as final pixels.");
        }

        return x;
    }

    private static void ValidateGap(double value, string parameterName, string displayName)
    {
        if (!double.IsFinite(value) || value < 0d)
        {
            throw new ArgumentOutOfRangeException(parameterName, $"{displayName} must be finite and non-negative.");
        }
    }

    private static double CheckedAdd(double left, double right, string description)
    {
        var result = left + right;
        if (!double.IsFinite(result))
        {
            throw new InvalidOperationException($"{description} cannot be represented as final pixels.");
        }

        return result;
    }

    private sealed class RowSizingAccumulator
    {
        private double _maxNonTextHeightPx;

        public bool HasSizingContribution { get; private set; }

        public bool HasTextContribution { get; private set; }

        public double MaxTextAscentPx { get; private set; }

        public double MaxTextDescentPx { get; private set; }

        public double TextBandHeightPx => HasTextContribution
            ? MaxTextAscentPx + MaxTextDescentPx
            : 0d;

        public void AddText(
            string infoBarId,
            InfoBarGridItem item,
            InfoBarRowSizingContribution contribution)
        {
            if (!double.IsFinite(contribution.AscentPx) || contribution.AscentPx < 0d
                || !double.IsFinite(contribution.DescentPx) || contribution.DescentPx < 0d
                || !double.IsFinite(contribution.HeightPx) || contribution.HeightPx <= 0d)
            {
                throw new InvalidOperationException(
                    $"InfoBar '{infoBarId}' Text item '{item.Id}' row {item.Row} returned invalid baseline metrics.");
            }

            HasSizingContribution = true;
            HasTextContribution = true;
            MaxTextAscentPx = Math.Max(MaxTextAscentPx, contribution.AscentPx);
            MaxTextDescentPx = Math.Max(MaxTextDescentPx, contribution.DescentPx);
        }

        public void AddNonText(
            string infoBarId,
            InfoBarGridItem item,
            InfoBarRowSizingContribution contribution)
        {
            if (!double.IsFinite(contribution.HeightPx) || contribution.HeightPx <= 0d)
            {
                throw new InvalidOperationException(
                    $"InfoBar '{infoBarId}' item '{item.Id}' row {item.Row} returned an invalid natural height.");
            }

            HasSizingContribution = true;
            _maxNonTextHeightPx = Math.Max(_maxNonTextHeightPx, contribution.HeightPx);
        }

        public double GetNaturalHeight(string infoBarId)
        {
            var height = Math.Max(TextBandHeightPx, _maxNonTextHeightPx);
            if (!double.IsFinite(height) || height <= 0d)
            {
                throw new InvalidOperationException(
                    $"InfoBar '{infoBarId}' has a logical row without a positive natural height.");
            }

            return height;
        }
    }

    private sealed record MeasuredGridItem(
        InfoBarGridItem Item,
        ContentPixelRect SpanBounds,
        ContentPixelRect ClipBounds,
        InfoBarIntrinsicSize Size);

    private sealed record MeasuredGridGroup(GroupKey Key, MeasuredGridItem[] Items);

    private readonly record struct GroupKey(uint Row, uint RowSpan, InfoBarColumn Column);
}
