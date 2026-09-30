using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>Reanchors a fixed InfoBar after the ordinary Grid has measured its content.</summary>
internal static class FixedInfoBarLayoutResolver {
    public static ResolvedInfoBarGridLayout Apply(
        ResolvedInfoBarGridLayout grid,
        PixelRect contentBounds,
        double rowGapPx,
        IReadOnlyList<InfoBarGridItem> sourceItems,
        Func<InfoBarGridItem, ContentPixelRect, InfoBarIntrinsicSize> resolveSize,
        FixedInfoLayout options) {
        var start = checked((int)options.ParameterStartRow);
        var firstParameterRow = grid.Rows[start];
        var lastParameterRow = grid.Rows[^1];
        var parameterTop = firstParameterRow.Bounds.Y;
        var parameterBottom = lastParameterRow.Bounds.Y + lastParameterRow.Bounds.Height;
        var contentCenter = contentBounds.Y + (contentBounds.Height / 2d);
        var parameterShift = contentCenter - ((parameterTop + parameterBottom) / 2d);
        var leadingBottom = grid.Rows[start - 1].Bounds.Y + grid.Rows[start - 1].Bounds.Height;
        var logoItem = sourceItems.FirstOrDefault(item => item.IsVisible
            && item.Row == options.ParameterStartRow - 1 && item.Order == 0);
        if (logoItem is not null) {
            var logoLayout = grid.Items.Single(item => item.Id == logoItem.Id);
            var logoHeight = resolveSize(logoItem, logoLayout.SpanBounds).HeightPx;
            leadingBottom = CenterTop(logoLayout.SpanBounds, logoHeight)
                + logoHeight * (1d - (double)options.LogoBottomInsetPercent / 100d);
        }
        var firstParameterTop = parameterTop;
        var parameterGap = rowGapPx;
        var parameterIcons = sourceItems
            .Where(item => item.IsVisible && item.Row >= options.ParameterStartRow && item.Order == 0)
            .OrderBy(item => item.Row)
            .Take(2)
            .ToArray();
        if (parameterIcons.Length == 2) {
            var first = grid.Items.Single(item => item.Id == parameterIcons[0].Id);
            var second = grid.Items.Single(item => item.Id == parameterIcons[1].Id);
            var firstHeight = resolveSize(parameterIcons[0], first.SpanBounds).HeightPx;
            var secondHeight = resolveSize(parameterIcons[1], second.SpanBounds).HeightPx;
            firstParameterTop = CenterTop(first.SpanBounds, firstHeight);
            parameterGap = CenterTop(second.SpanBounds, secondHeight)
                - (firstParameterTop + firstHeight);
        }
        var leadingShift = firstParameterTop + parameterShift
            - (parameterGap * (double)options.LogoGapMultiplier) - leadingBottom;
        var iconX = contentBounds.X + contentBounds.Width * (double)options.IconColumnXPercent / 100d;
        var valueCenterX = contentBounds.X + contentBounds.Width * (double)options.ValueColumnCenterXPercent / 100d;
        var sourceById = sourceItems.ToDictionary(item => item.Id, StringComparer.Ordinal);

        var rows = grid.Rows.Select(row => {
            var shift = row.Row < options.ParameterStartRow ? leadingShift : parameterShift;
            return row with {
                Bounds = Shift(row.Bounds, shift),
                TextBaselineY = row.TextBaselineY + shift,
            };
        }).ToArray();
        var items = grid.Items.Select(item => {
            var source = sourceById[item.Id];
            var shift = source.Row < options.ParameterStartRow ? leadingShift : parameterShift;
            var span = Shift(item.SpanBounds, shift);
            var top = Math.Max(contentBounds.Y, span.Y);
            var bottom = Math.Min(contentBounds.Y + contentBounds.Height, span.Y + span.Height);
            if (bottom <= top) {
                throw new InvalidOperationException($"Fixed information item '{item.Id}' is outside infoBounds.");
            }
            var x = source.Row < options.ParameterStartRow && options.LogoCenterXPercent is { } logoCenterPercent
                ? contentBounds.X + contentBounds.Width * (double)logoCenterPercent / 100d - item.WidthPx / 2d
                : source.Row < options.ParameterStartRow || source.Order == 0
                ? iconX
                : source.Order == 1
                    ? valueCenterX - item.WidthPx / 2d
                    : item.X;
            return item with {
                X = x,
                SpanBounds = span,
                ClipBounds = new ContentPixelRect(contentBounds.X, top, contentBounds.Width, bottom - top),
            };
        }).ToArray();

        return new ResolvedInfoBarGridLayout(grid.RowCount, rows, items);
    }

    private static ContentPixelRect Shift(ContentPixelRect rect, double y) =>
        new(rect.X, rect.Y + y, rect.Width, rect.Height);

    private static double CenterTop(ContentPixelRect row, double itemHeight) =>
        row.Y + Math.Floor((row.Height - itemHeight) / 2d);
}
