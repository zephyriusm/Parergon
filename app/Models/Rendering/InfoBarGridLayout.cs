using Watermark.App.Models.Templates;

namespace Watermark.App.Models.Rendering;

/// <summary>
/// Managed-only item placement input. It is intentionally absent from Native
/// Contract v6 after final bounds and clip bounds have been produced.
/// </summary>
public sealed record InfoBarGridItem(
    string Id,
    uint Order,
    uint Row,
    uint RowSpan,
    InfoBarColumn Column,
    bool IsVisible = true);

/// <summary>
/// Final intrinsic display size for a visible InfoBar item after its logical
/// row-span reference bounds are known.
/// </summary>
public sealed record InfoBarIntrinsicSize(double WidthPx, double HeightPx);

/// <summary>
/// Describes whether a rowSpan=1 item can establish a logical row's natural
/// height. Connectors deliberately use <see cref="None"/> because their
/// visual size depends on already-resolved span bounds.
/// </summary>
public enum InfoBarRowSizingKind
{
    None,
    Text,
    NonText,
}

/// <summary>
/// A single item's contribution to its row's natural height. Text uses a
/// baseline envelope; non-text items contribute an independent visual band.
/// </summary>
public sealed record InfoBarRowSizingContribution(
    InfoBarRowSizingKind Kind,
    double HeightPx,
    double AscentPx = 0d,
    double DescentPx = 0d)
{
    public static InfoBarRowSizingContribution None { get; } = new(InfoBarRowSizingKind.None, 0d);

    public static InfoBarRowSizingContribution Text(double ascentPx, double descentPx)
    {
        return new InfoBarRowSizingContribution(
            InfoBarRowSizingKind.Text,
            ascentPx + descentPx,
            ascentPx,
            descentPx);
    }

    public static InfoBarRowSizingContribution NonText(double heightPx)
    {
        return new InfoBarRowSizingContribution(InfoBarRowSizingKind.NonText, heightPx);
    }
}

/// <summary>
/// Final physical geometry for one compact logical row. A baseline exists
/// only when the row contains a rowSpan=1 Text sizing contribution.
/// </summary>
public sealed record ResolvedInfoBarLogicalRow(
    uint Row,
    ContentPixelRect Bounds,
    double? TextBaselineY,
    double TextBandHeightPx);

/// <summary>
/// Managed-only reference geometry for a visible item. Horizontal position
/// and final intrinsic width have been resolved, while item-specific vertical
/// placement remains the responsibility of Text, Logo, or Connector planning.
/// </summary>
public sealed record ResolvedInfoBarGridItem(
    string Id,
    double X,
    double WidthPx,
    ContentPixelRect SpanBounds,
    ContentPixelRect ClipBounds);

public sealed record ResolvedInfoBarGridLayout(
    uint RowCount,
    IReadOnlyList<ResolvedInfoBarLogicalRow> Rows,
    IReadOnlyList<ResolvedInfoBarGridItem> Items)
{
    public ResolvedInfoBarLogicalRow GetRow(uint row)
    {
        if (row >= RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row), "Logical row is outside the resolved InfoBar Grid.");
        }

        return Rows[checked((int)row)];
    }
}
