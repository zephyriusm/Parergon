using Watermark.App.Models.Fonts;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>Content measured at a fixed visual scale, ready for a content-sized frame.</summary>
public sealed record LabelValueInfoBarMeasurement(
    double MinimumWidthPx,
    double MinimumHeightPx,
    Func<string, PixelRect, ResolvedInfoBarRenderPlan> Arrange,
    IReadOnlyList<FontRegistryWarning> Warnings);

internal sealed record LabelValueInfoBarContent(
    string Id,
    uint Row,
    uint Order,
    InfoBarColumn Column,
    IReadOnlyList<ResolvedInfoBarItem> Items,
    ContentPixelRect Bounds,
    ContentPixelRect VisualBounds);

internal static class LabelValueInfoBarLayout {
    public static LabelValueInfoBarMeasurement Measure(
        ArgbColor? backgroundColor,
        IReadOnlyList<LabelValueInfoBarContent> content,
        InfoBarLayout layout,
        double padding,
        double headerGap,
        double itemGap,
        double rowGap,
        IReadOnlyList<FontRegistryWarning> warnings) {
        if (content.Count == 0) {
            var minimum = Math.Max(1d, 2d * padding);
            return new LabelValueInfoBarMeasurement(minimum, minimum,
                (placementId, _) => new ResolvedInfoBarRenderPlan(placementId, backgroundColor, []), warnings);
        }

        var header = content.SingleOrDefault(item => item.Id == layout.HeaderItemId);
        var body = content.Where(item => item != header).ToArray();
        var labelWidth = body.Where(item => item.Column == InfoBarColumn.Left)
            .Select(item => item.VisualBounds.Width).DefaultIfEmpty(0d).Max();
        var valueWidth = body.Where(item => item.Column == InfoBarColumn.Right)
            .Select(item => item.VisualBounds.Width).DefaultIfEmpty(0d).Max();
        var valueStart = labelWidth + (labelWidth > 0d && valueWidth > 0d ? itemGap : 0d);
        var groupWidth = valueStart + valueWidth;
        var positioned = new List<PositionedContent>();
        PositionedContent[] previousRow = [];

        foreach (var row in body.GroupBy(item => item.Row).OrderBy(group => group.Key)) {
            var entries = row.OrderBy(item => item.Order).Select(item => {
                var isValue = item.Column == InfoBarColumn.Right;
                var columnWidth = isValue ? valueWidth : labelWidth;
                var alignment = isValue ? layout.ValueAlignment : layout.LabelAlignment;
                var x = (isValue ? valueStart : 0d)
                    + (columnWidth - item.VisualBounds.Width) * AlignmentFraction(alignment)
                    - item.VisualBounds.X;
                return new PositionedContent(item, x, -CenterY(item.VisualBounds));
            }).ToArray();
            if (previousRow.Length > 0) {
                // The configured gap separates actual visible content, rather
                // than describing a distance between row centers.
                var shift = previousRow.Max(VisualBottom) + rowGap - entries.Min(VisualTop);
                entries = entries.Select(item => item with { Y = item.Y + shift }).ToArray();
            }
            positioned.AddRange(entries);
            previousRow = entries;
        }

        if (positioned.Count > 0) {
            // Values establish the group's vertical center. Labels are the
            // fallback when no visible value remains after metadata resolution.
            var centering = positioned.Where(item => item.Content.Column == InfoBarColumn.Right).ToArray();
            if (centering.Length == 0) {
                centering = positioned.ToArray();
            }
            var shift = -(centering.Min(VisualTop) + centering.Max(VisualBottom)) / 2d;
            positioned = positioned.Select(item => item with { Y = item.Y + shift }).ToList();
        }

        var leftExtent = positioned.Select(item => item.Content.Bounds.X + item.X).DefaultIfEmpty(0d).Min();
        var rightExtent = positioned.Select(item => item.Content.Bounds.X + item.Content.Bounds.Width + item.X)
            .DefaultIfEmpty(0d).Max();
        var horizontalExtent = Math.Max(groupWidth / 2d - leftExtent, rightExtent - groupWidth / 2d);
        var minimumWidth = Math.Max(1d, 2d * (horizontalExtent + padding));
        var headerPadding = padding;
        if (header is not null) {
            var headerY = positioned.Count > 0
                ? positioned.Min(VisualTop) - headerGap - header.VisualBounds.Y - header.VisualBounds.Height
                : -CenterY(header.VisualBounds);
            positioned.Add(new PositionedContent(header, 0d, headerY));
            // Align header glyphs by ink, while reserving enough room for the
            // full line box even with zero padding or italic overhangs.
            headerPadding = Math.Max(padding, Math.Max(header.VisualBounds.X - header.Bounds.X,
                header.Bounds.X + header.Bounds.Width - header.VisualBounds.X - header.VisualBounds.Width));
            minimumWidth = Math.Max(minimumWidth, header.VisualBounds.Width + 2d * headerPadding);
        }

        var top = positioned.Min(item => item.Content.Bounds.Y + item.Y);
        var bottom = positioned.Max(item => item.Content.Bounds.Y + item.Content.Bounds.Height + item.Y);
        var minimumHeight = Math.Max(1d, 2d * (Math.Max(-top, bottom) + padding));
        return new LabelValueInfoBarMeasurement(minimumWidth, minimumHeight, Arrange, warnings);

        ResolvedInfoBarRenderPlan Arrange(string placementId, PixelRect bounds) {
            ArgumentException.ThrowIfNullOrWhiteSpace(placementId);
            if (bounds.Width + 0.001d < minimumWidth || bounds.Height + 0.001d < minimumHeight) {
                throw new ArgumentException("Label/value information bounds are smaller than the measured content.", nameof(bounds));
            }
            var groupX = bounds.X + (bounds.Width - groupWidth) / 2d;
            var centerY = bounds.Y + bounds.Height / 2d;
            var clip = new ContentPixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var items = positioned.SelectMany(item => {
                var x = item.Content == header
                    ? bounds.X + headerPadding
                        + (bounds.Width - 2d * headerPadding - item.Content.VisualBounds.Width)
                            * AlignmentFraction(layout.HeaderAlignment)
                        - item.Content.VisualBounds.X
                    : item.X + groupX;
                return item.Content.Items.Select(renderItem => renderItem with {
                    Bounds = new ContentPixelRect(renderItem.Bounds.X + x,
                        renderItem.Bounds.Y + item.Y + centerY, renderItem.Bounds.Width, renderItem.Bounds.Height),
                    ClipBounds = clip,
                });
            }).ToArray();
            return new ResolvedInfoBarRenderPlan(placementId, backgroundColor, Array.AsReadOnly(items));
        }
    }

    internal static double AlignmentFraction(CombinationHorizontalAlignment alignment) => alignment switch {
        CombinationHorizontalAlignment.Start => 0d,
        CombinationHorizontalAlignment.Center => 0.5d,
        CombinationHorizontalAlignment.End => 1d,
        _ => throw new ArgumentOutOfRangeException(nameof(alignment)),
    };

    internal static ContentPixelRect Union(IEnumerable<ContentPixelRect> rectangles) {
        var values = rectangles.ToArray();
        var left = values.Min(item => item.X);
        var top = values.Min(item => item.Y);
        return new ContentPixelRect(left, top,
            values.Max(item => item.X + item.Width) - left,
            values.Max(item => item.Y + item.Height) - top);
    }

    private static double CenterY(ContentPixelRect bounds) => bounds.Y + bounds.Height / 2d;
    private static double VisualTop(PositionedContent item) => item.Content.VisualBounds.Y + item.Y;
    private static double VisualBottom(PositionedContent item) => VisualTop(item) + item.Content.VisualBounds.Height;
    private sealed record PositionedContent(LabelValueInfoBarContent Content, double X, double Y);
}
