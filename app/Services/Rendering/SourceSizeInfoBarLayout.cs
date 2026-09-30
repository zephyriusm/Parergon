using Watermark.App.Models.Fonts;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>Measured once at the frozen design scale, then placed without shrinking.</summary>
public sealed record SourceSizeInfoBarMeasurement(
    double MinimumWidthPx,
    double MinimumHeightPx,
    Func<PixelRect, ResolvedInfoBarRenderPlan> Arrange,
    IReadOnlyList<FontRegistryWarning> Warnings);

internal sealed record SourceSizeInfoBarContent(
    uint Row,
    uint Order,
    bool IsValue,
    bool IsLogo,
    IReadOnlyList<ResolvedInfoBarItem> Items,
    ContentPixelRect Bounds,
    ContentPixelRect VisualBounds);

internal static class SourceSizeInfoBarLayout {
    public static SourceSizeInfoBarMeasurement Measure(
        string placementId,
        ArgbColor? backgroundColor,
        IReadOnlyList<SourceSizeInfoBarContent> content,
        FixedInfoLayout infoLayout,
        SourceSizeLayout options,
        VisualScale designScale,
        int photoHeightPx,
        IReadOnlyList<FontRegistryWarning> warnings) {
        var padding = Math.Max(1d, photoHeightPx * (double)options.InfoPaddingPercent / 100d);
        var itemGap = photoHeightPx * (double)options.ItemGapPercent / 100d;
        var rowPitch = Math.Max(1d, designScale.LongEdgePx * (double)options.RowPitchPercent / 100d);
        var minimumWidth = Math.Max(1d, photoHeightPx * (double)options.MinimumInfoWidthPercent / 100d);
        if (content.Count == 0) {
            return new SourceSizeInfoBarMeasurement(minimumWidth, 2d * padding,
                _ => new ResolvedInfoBarRenderPlan(placementId, backgroundColor, []), warnings);
        }

        var parameters = content.Where(item => item.Row >= infoLayout.ParameterStartRow).ToArray();
        var leading = content.Where(item => item.Row < infoLayout.ParameterStartRow)
            .OrderBy(item => item.Row).ThenBy(item => item.Order).ToArray();
        var iconWidth = parameters.Where(item => !item.IsValue)
            .Select(item => item.Bounds.Width).DefaultIfEmpty(0d).Max();
        var valueWidth = parameters.Where(item => item.IsValue)
            .Select(item => item.VisualBounds.Width).DefaultIfEmpty(0d).Max();
        var valueCenterX = iconWidth + (iconWidth > 0 && valueWidth > 0 ? itemGap : 0d) + valueWidth / 2d;
        var positioned = new List<PositionedContent>();
        PositionedContent[] previousRow = [];
        var centerY = 0d;
        var parameterGap = rowPitch;
        foreach (var row in parameters.GroupBy(item => item.Row).OrderBy(group => group.Key)) {
            var entries = row.OrderBy(item => item.Order).Select(item => new PositionedContent(
                item,
                item.IsValue ? valueCenterX - CenterX(item.VisualBounds) : -item.Bounds.X,
                -CenterY(item.VisualBounds))).ToArray();
            if (previousRow.Length > 0) {
                var previousBottom = previousRow.Max(item => item.Content.Bounds.Y + item.Content.Bounds.Height + item.Y);
                var currentTop = entries.Min(item => item.Content.Bounds.Y + item.Y);
                centerY = Math.Max(centerY + rowPitch, previousBottom - currentTop + 1d);
            }
            entries = entries.Select(item => item with { Y = item.Y + centerY }).ToArray();
            if (previousRow.Length > 0) {
                parameterGap = Math.Min(parameterGap,
                    entries.Min(VisualTop) - previousRow.Max(VisualBottom));
            } else {
                parameterGap = Math.Max(1d, rowPitch - entries.Max(item => item.Content.VisualBounds.Height));
            }
            positioned.AddRange(entries);
            previousRow = entries;
        }

        if (positioned.Count > 0) {
            // Only the actual parameter glyphs establish the vertical center.
            // Icons become the fallback if all parameter values are hidden.
            var centering = positioned.Where(item => item.Content.IsValue).ToArray();
            if (centering.Length == 0) {
                centering = positioned.ToArray();
            }
            var shift = -(centering.Min(VisualTop) + centering.Max(VisualBottom)) / 2d;
            positioned = positioned.Select(item => item with { Y = item.Y + shift }).ToList();
        }

        if (leading.Length > 0) {
            var bottom = positioned.Count > 0
                ? positioned.Min(VisualTop) - Math.Max(1d, parameterGap) * (double)infoLayout.LogoGapMultiplier
                : 0d;
            var leadingPositions = new List<PositionedContent>();
            foreach (var item in leading.Reverse()) {
                var inset = item.IsLogo
                    ? item.Bounds.Height * (double)infoLayout.LogoBottomInsetPercent / 100d
                    : 0d;
                var y = bottom - item.Bounds.Y - item.Bounds.Height + inset;
                leadingPositions.Add(new PositionedContent(item, -item.Bounds.X, y));
                bottom = item.Bounds.Y + y - Math.Max(1d, parameterGap);
            }
            if (positioned.Count == 0) {
                var shift = -(leadingPositions.Min(ExtentTop) + leadingPositions.Max(ExtentBottom)) / 2d;
                leadingPositions = leadingPositions.Select(item => item with { Y = item.Y + shift }).ToList();
            }
            positioned.AddRange(leadingPositions);
        }

        // An independently anchored logo does not participate in the parameter
        // group's horizontal centering, so moving it cannot pull the icons along.
        var centeredGroup = positioned.Where(item => !HasIndependentLogoAnchor(item)).ToArray();
        var left = centeredGroup.Select(item => item.Content.Bounds.X + item.X).DefaultIfEmpty(0d).Min();
        var right = centeredGroup.Select(item => item.Content.Bounds.X + item.Content.Bounds.Width + item.X)
            .DefaultIfEmpty(0d).Max();
        var top = positioned.Min(ExtentTop);
        var bottomExtent = positioned.Max(ExtentBottom);
        var groupWidth = right - left;
        minimumWidth = Math.Max(minimumWidth, groupWidth + 2d * padding);
        if (infoLayout.LogoCenterXPercent is { } logoCenterPercent) {
            var nearestEdgeFraction = (double)(Math.Min(logoCenterPercent, 100m - logoCenterPercent) / 100m);
            foreach (var logo in positioned.Where(HasIndependentLogoAnchor)) {
                // Both logo edges, including transparent asset padding, must
                // remain inside the measured InfoBar at the requested anchor.
                minimumWidth = Math.Max(minimumWidth,
                    (logo.Content.Bounds.Width / 2d + padding) / nearestEdgeFraction);
            }
        }
        var minimumHeight = 2d * (Math.Max(-top, bottomExtent) + padding);
        return new SourceSizeInfoBarMeasurement(minimumWidth, minimumHeight, Arrange, warnings);

        bool HasIndependentLogoAnchor(PositionedContent item) =>
            item.Content.IsLogo && infoLayout.LogoCenterXPercent.HasValue;

        ResolvedInfoBarRenderPlan Arrange(PixelRect bounds) {
            if (bounds.Width + 0.001d < minimumWidth || bounds.Height + 0.001d < minimumHeight) {
                throw new ArgumentException("Source-size information bounds are smaller than the measured content.", nameof(bounds));
            }
            var x = bounds.X + (bounds.Width - groupWidth) / 2d - left;
            var y = bounds.Y + bounds.Height / 2d;
            var clip = new ContentPixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            var items = positioned.SelectMany(item => {
                var itemX = HasIndependentLogoAnchor(item)
                    ? bounds.X + bounds.Width * (double)infoLayout.LogoCenterXPercent!.Value / 100d
                        - CenterX(item.Content.Bounds)
                    : item.X + x;
                return item.Content.Items.Select(renderItem => renderItem with {
                    Bounds = new ContentPixelRect(renderItem.Bounds.X + itemX,
                        renderItem.Bounds.Y + item.Y + y, renderItem.Bounds.Width, renderItem.Bounds.Height),
                    ClipBounds = clip,
                });
            }).ToArray();
            return new ResolvedInfoBarRenderPlan(placementId, backgroundColor, Array.AsReadOnly(items));
        }
    }

    internal static ContentPixelRect Union(IEnumerable<ContentPixelRect> rectangles) {
        var values = rectangles.ToArray();
        var left = values.Min(item => item.X);
        var top = values.Min(item => item.Y);
        return new ContentPixelRect(left, top,
            values.Max(item => item.X + item.Width) - left,
            values.Max(item => item.Y + item.Height) - top);
    }

    private static double CenterX(ContentPixelRect bounds) => bounds.X + bounds.Width / 2d;
    private static double CenterY(ContentPixelRect bounds) => bounds.Y + bounds.Height / 2d;
    private static double VisualTop(PositionedContent item) => item.Content.VisualBounds.Y + item.Y;
    private static double VisualBottom(PositionedContent item) => VisualTop(item) + item.Content.VisualBounds.Height;
    private static double ExtentTop(PositionedContent item) => item.Content.Bounds.Y + item.Y;
    private static double ExtentBottom(PositionedContent item) => ExtentTop(item) + item.Content.Bounds.Height;
    private sealed record PositionedContent(SourceSizeInfoBarContent Content, double X, double Y);
}
