using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class InfoBarGridResolverTests
{
    [Fact]
    public void Resolve_uses_compact_natural_rows_row_gap_and_content_width_anchors()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("left-a", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("left-b", 1, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("center", 0, 0, 2, InfoBarColumn.Center),
            new InfoBarGridItem("right", 0, 1, 1, InfoBarColumn.Right),
        };
        var sizes = new Dictionary<string, InfoBarIntrinsicSize>(StringComparer.Ordinal)
        {
            ["left-a"] = new(10d, 10d),
            ["left-b"] = new(20d, 12d),
            ["center"] = new(30d, 90d),
            ["right"] = new(10d, 20d),
        };

        var contributions = new Dictionary<string, InfoBarRowSizingContribution>(StringComparer.Ordinal)
        {
            ["left-a"] = InfoBarRowSizingContribution.Text(7d, 3d),
            ["left-b"] = InfoBarRowSizingContribution.Text(8d, 4d),
            ["center"] = InfoBarRowSizingContribution.None,
            ["right"] = InfoBarRowSizingContribution.NonText(20d),
        };

        var layout = resolver.Resolve(
            "test-info-bar",
            new PixelRect(0, 0, 100, 120),
            5d,
            5d,
            items,
            item => contributions[item.Id],
            (item, _) => sizes[item.Id]);

        Assert.Equal(2u, layout.RowCount);
        var firstRow = layout.GetRow(0);
        Assert.Equal(new ContentPixelRect(0d, 41d, 100d, 12d), firstRow.Bounds);
        Assert.Equal(49d, firstRow.TextBaselineY);
        Assert.Equal(12d, firstRow.TextBandHeightPx);
        Assert.Equal(new ContentPixelRect(0d, 58d, 100d, 20d), layout.GetRow(1).Bounds);
        Assert.Equal(0d, Item(layout, "left-a").X);
        Assert.Equal(10d, Item(layout, "left-a").WidthPx);
        Assert.Equal(15d, Item(layout, "left-b").X);
        Assert.Equal(35d, Item(layout, "center").X);
        Assert.Equal(90d, Item(layout, "right").X);
        Assert.Equal(new ContentPixelRect(0d, 41d, 100d, 12d), Item(layout, "left-a").SpanBounds);
        Assert.Equal(new ContentPixelRect(0d, 41d, 100d, 37d), Item(layout, "center").SpanBounds);
        Assert.Equal(new ContentPixelRect(0d, 41d, 100d, 37d), Item(layout, "center").ClipBounds);
        Assert.Equal(new ContentPixelRect(0d, 58d, 100d, 20d), Item(layout, "right").ClipBounds);
    }

    [Fact]
    public void Resolve_rejects_duplicate_order_only_inside_the_same_group()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("one", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("two", 0, 0, 1, InfoBarColumn.Left),
        };

        var exception = Assert.Throws<ArgumentException>(() => resolver.Resolve(
            "test-info-bar",
            new PixelRect(0, 0, 100, 20),
            0d,
            0d,
            items,
            _ => InfoBarRowSizingContribution.Text(1d, 1d),
            (_, _) => new InfoBarIntrinsicSize(1d, 1d)));

        Assert.Contains("order", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Resolve_places_lower_right_order_closest_to_the_right_anchor_and_grows_left()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("metadata", 0, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("divider", 1, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("primary", 2, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("secondary", 3, 0, 1, InfoBarColumn.Right),
        };
        var widths = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["metadata"] = 30d,
            ["divider"] = 2d,
            ["primary"] = 20d,
            ["secondary"] = 16d,
        };

        var layout = resolver.Resolve(
            "right-anchor",
            new PixelRect(10, 0, 100, 20),
            5d,
            0d,
            items,
            _ => InfoBarRowSizingContribution.Text(8d, 2d),
            (item, _) => new InfoBarIntrinsicSize(widths[item.Id], 10d));

        Assert.Equal(80d, Item(layout, "metadata").X);
        Assert.Equal(73d, Item(layout, "divider").X);
        Assert.Equal(48d, Item(layout, "primary").X);
        Assert.Equal(27d, Item(layout, "secondary").X);
    }

    [Fact]
    public void Resolve_does_not_allocate_a_group_gap_for_an_invisible_item()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("primary", 100, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("disabled-connector", 200, 0, 1, InfoBarColumn.Left, IsVisible: false),
            new InfoBarGridItem("metadata", 300, 0, 1, InfoBarColumn.Left),
        };
        var widths = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["primary"] = 20d,
            ["disabled-connector"] = 14d,
            ["metadata"] = 30d,
        };

        var layout = resolver.Resolve(
            "inactive-gap",
            new PixelRect(0, 0, 100, 20),
            5d,
            0d,
            items,
            _ => InfoBarRowSizingContribution.Text(8d, 2d),
            (item, _) => new InfoBarIntrinsicSize(widths[item.Id], 10d));

        Assert.Equal(2, layout.Items.Count);
        Assert.Equal(0d, Item(layout, "primary").X);
        Assert.Equal(25d, Item(layout, "metadata").X);
        Assert.DoesNotContain(layout.Items, item => item.Id == "disabled-connector");
    }

    [Fact]
    public void Resolve_assigns_an_odd_centering_remainder_to_the_bottom()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("top", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("bottom", 0, 1, 1, InfoBarColumn.Left),
        };

        var layout = resolver.Resolve(
            "test-info-bar",
            new PixelRect(0, 0, 100, 26),
            0d,
            5d,
            items,
            _ => InfoBarRowSizingContribution.Text(8d, 2d),
            (_, _) => new InfoBarIntrinsicSize(1d, 10d));

        Assert.Equal(0d, layout.GetRow(0).Bounds.Y);
        Assert.Equal(15d, layout.GetRow(1).Bounds.Y);
        Assert.Equal(26d, layout.GetRow(1).Bounds.Y + layout.GetRow(1).Bounds.Height + 1d);
    }

    [Fact]
    public void Resolve_rejects_a_logical_row_without_a_sizing_item()
    {
        var resolver = new InfoBarGridResolver();
        var items = new[]
        {
            new InfoBarGridItem("connector", 0, 0, 1, InfoBarColumn.Center),
        };

        var exception = Assert.Throws<InvalidOperationException>(() => resolver.Resolve(
            "test-info-bar",
            new PixelRect(0, 0, 100, 20),
            0d,
            0d,
            items,
            _ => InfoBarRowSizingContribution.None,
            (_, _) => new InfoBarIntrinsicSize(1d, 1d)));

        Assert.Contains("rowSpan=1 sizing item", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(InfoBarColumn.Left, 0d)]
    [InlineData(InfoBarColumn.Right, 0d)]
    [InlineData(InfoBarColumn.Left, 10d)]
    [InlineData(InfoBarColumn.Right, 10d)]
    public void Resolve_shrinks_logo_group_to_leave_room_for_opposite_fixed_text(
        InfoBarColumn logoColumn, double contentLeft)
    {
        var textColumn = logoColumn == InfoBarColumn.Left ? InfoBarColumn.Right : InfoBarColumn.Left;
        var items = new[]
        {
            new InfoBarGridItem("text", 0, 0, 1, textColumn),
            new InfoBarGridItem("metadata", 0, 0, 1, logoColumn),
            new InfoBarGridItem("logo-one", 1, 0, 1, logoColumn),
            new InfoBarGridItem("logo-two", 2, 0, 1, logoColumn),
        };
        var widths = new Dictionary<string, double>
        {
            ["text"] = 40d,
            ["metadata"] = 30d,
            ["logo-one"] = 20d,
            ["logo-two"] = 20d,
        };

        var singleLogoLayout = ResolveLogoSizing(
            items.Where(item => item.Id != "logo-two").ToArray(), widths, contentLeft: contentLeft);
        var layout = ResolveLogoSizing(items, widths, contentLeft: contentLeft);
        var text = Item(layout, "text");
        var metadata = Item(layout, "metadata");
        var firstLogo = Item(layout, "logo-one");
        var secondLogo = Item(layout, "logo-two");

        Assert.Equal(40d, text.WidthPx);
        Assert.Equal(30d, metadata.WidthPx);
        Assert.Equal(20d, Item(singleLogoLayout, "logo-one").WidthPx);
        Assert.Equal(7.5d, firstLogo.WidthPx);
        Assert.Equal(7.5d, secondLogo.WidthPx);
        if (logoColumn == InfoBarColumn.Right)
        {
            Assert.Equal(contentLeft, text.X);
            Assert.Equal(contentLeft + 70d, metadata.X);
            Assert.Equal(text.X + text.WidthPx + 5d, secondLogo.X);
            Assert.Equal(firstLogo.X + firstLogo.WidthPx + 5d, metadata.X);
        }
        else
        {
            Assert.Equal(contentLeft, metadata.X);
            Assert.Equal(contentLeft + 60d, text.X);
            Assert.Equal(secondLogo.X + secondLogo.WidthPx + 5d, text.X);
            Assert.Equal(metadata.X + metadata.WidthPx + 5d, firstLogo.X);
        }
    }

    [Fact]
    public void Resolve_keeps_logo_group_centered_between_fixed_anchors()
    {
        var items = new[]
        {
            new InfoBarGridItem("left-text", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("right-text", 0, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("logo", 0, 0, 1, InfoBarColumn.Center),
        };
        var widths = new Dictionary<string, double>
        {
            ["left-text"] = 30d,
            ["right-text"] = 20d,
            ["logo"] = 60d,
        };

        var layout = ResolveLogoSizing(items, widths);
        var logo = Item(layout, "logo");

        Assert.Equal(35d, logo.X);
        Assert.Equal(30d, logo.WidthPx);
        Assert.Equal(50d, logo.X + logo.WidthPx / 2d);
        Assert.Equal(0d, Item(layout, "left-text").X);
        Assert.Equal(80d, Item(layout, "right-text").X);
    }

    [Theory]
    [InlineData(InfoBarColumn.Left, 0d)]
    [InlineData(InfoBarColumn.Right, 65d)]
    public void Resolve_leaves_centered_fixed_content_clear_of_anchored_logos(
        InfoBarColumn logoColumn, double expectedLogoX)
    {
        var items = new[]
        {
            new InfoBarGridItem("text", 0, 0, 1, InfoBarColumn.Center),
            new InfoBarGridItem("logo", 0, 0, 1, logoColumn),
        };
        var widths = new Dictionary<string, double>
        {
            ["text"] = 20d,
            ["logo"] = 60d,
        };

        var layout = ResolveLogoSizing(items, widths);

        Assert.Equal(40d, Item(layout, "text").X);
        Assert.Equal(20d, Item(layout, "text").WidthPx);
        Assert.Equal(expectedLogoX, Item(layout, "logo").X);
        Assert.Equal(35d, Item(layout, "logo").WidthPx);
    }

    [Fact]
    public void Resolve_does_not_shrink_logos_for_fixed_content_in_a_different_row()
    {
        var items = new[]
        {
            new InfoBarGridItem("text", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("metadata", 0, 1, 1, InfoBarColumn.Right),
            new InfoBarGridItem("logo-one", 1, 1, 1, InfoBarColumn.Right),
            new InfoBarGridItem("logo-two", 2, 1, 1, InfoBarColumn.Right),
        };
        var widths = new Dictionary<string, double>
        {
            ["text"] = 40d,
            ["metadata"] = 30d,
            ["logo-one"] = 20d,
            ["logo-two"] = 20d,
        };

        var layout = ResolveLogoSizing(items, widths);

        Assert.Equal(20d, Item(layout, "logo-one").WidthPx);
        Assert.Equal(20d, Item(layout, "logo-two").WidthPx);
        Assert.Equal(20d, Item(layout, "logo-two").X);
    }

    [Fact]
    public void Resolve_spanning_logo_group_reserves_the_widest_overlapping_text_row()
    {
        var items = new[]
        {
            new InfoBarGridItem("top-text", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("bottom-text", 0, 1, 1, InfoBarColumn.Left),
            new InfoBarGridItem("metadata", 0, 0, 2, InfoBarColumn.Right),
            new InfoBarGridItem("logo-one", 1, 0, 2, InfoBarColumn.Right),
            new InfoBarGridItem("logo-two", 2, 0, 2, InfoBarColumn.Right),
        };
        var widths = new Dictionary<string, double>
        {
            ["top-text"] = 40d,
            ["bottom-text"] = 60d,
            ["metadata"] = 10d,
            ["logo-one"] = 20d,
            ["logo-two"] = 20d,
        };

        var layout = ResolveLogoSizing(items, widths);

        Assert.Equal(7.5d, Item(layout, "logo-one").WidthPx);
        Assert.Equal(7.5d, Item(layout, "logo-two").WidthPx);
        Assert.Equal(65d, Item(layout, "logo-two").X);
        Assert.Equal(60d, Item(layout, "bottom-text").WidthPx);
    }

    [Fact]
    public void Resolve_preserves_fixed_only_groups_even_when_they_overlap()
    {
        var items = new[]
        {
            new InfoBarGridItem("left-text", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("right-text", 0, 0, 1, InfoBarColumn.Right),
        };
        var widths = new Dictionary<string, double>
        {
            ["left-text"] = 70d,
            ["right-text"] = 70d,
        };

        var layout = ResolveLogoSizing(items, widths);

        Assert.Equal(0d, Item(layout, "left-text").X);
        Assert.Equal(30d, Item(layout, "right-text").X);
        Assert.All(layout.Items, item => Assert.Equal(70d, item.WidthPx));
    }

    [Fact]
    public void Resolve_preserves_distinct_logo_positions_when_fixed_content_cannot_fit()
    {
        var items = new[]
        {
            new InfoBarGridItem("text", 0, 0, 1, InfoBarColumn.Left),
            new InfoBarGridItem("metadata", 0, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("logo-one", 1, 0, 1, InfoBarColumn.Right),
            new InfoBarGridItem("logo-two", 2, 0, 1, InfoBarColumn.Right),
        };
        var widths = new Dictionary<string, double>
        {
            ["text"] = 40d,
            ["metadata"] = 100d,
            ["logo-one"] = 20d,
            ["logo-two"] = 20d,
        };

        var layout = ResolveLogoSizing(items, widths);

        Assert.Equal(20d, Item(layout, "logo-one").WidthPx);
        Assert.Equal(20d, Item(layout, "logo-two").WidthPx);
        Assert.Equal(-25d, Item(layout, "logo-one").X);
        Assert.Equal(-50d, Item(layout, "logo-two").X);
    }

    private static ResolvedInfoBarGridLayout ResolveLogoSizing(
        IReadOnlyList<InfoBarGridItem> items,
        IReadOnlyDictionary<string, double> widths,
        double contentLeft = 0d)
    {
        return new InfoBarGridResolver().Resolve(
            "logo-sizing",
            new PixelRect(checked((int)contentLeft), 0, 100, 40),
            5d,
            0d,
            items,
            item => item.RowSpan == 1
                ? InfoBarRowSizingContribution.Text(8d, 2d)
                : InfoBarRowSizingContribution.None,
            (item, _) => new InfoBarIntrinsicSize(widths[item.Id], 10d),
            item => item.Id.StartsWith("logo", StringComparison.Ordinal));
    }

    private static ResolvedInfoBarGridItem Item(ResolvedInfoBarGridLayout layout, string id)
    {
        return layout.Items.Single(item => item.Id == id);
    }
}
