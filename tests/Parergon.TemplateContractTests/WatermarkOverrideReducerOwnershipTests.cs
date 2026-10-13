using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WatermarkOverrideReducerOwnershipTests {
    private static readonly ArgbColor OriginalColor = new(255, 20, 40, 60);
    private static readonly ArgbColor EditedColor = new(255, 80, 100, 120);

    [Theory]
    [InlineData(false, "font")]
    [InlineData(true, "font")]
    [InlineData(false, "size")]
    [InlineData(true, "size")]
    [InlineData(false, "color")]
    [InlineData(true, "color")]
    public void Style_edits_and_resets_own_their_content_across_independent_and_consecutive_calls(
        bool isLeaf, string property) {
        var reducer = new WatermarkOverrideReducer();
        var target = CreateTarget(isLeaf);
        var current = CreateOverrides(isLeaf);
        var sourceContent = GetContent(current, isLeaf);

        var first = ReduceChanged(reducer, current, CreateCommand(property), target);
        var second = ReduceChanged(reducer, current, CreateCommand(property), target);
        var reset = ReduceChanged(reducer, first, CreateCommand(property, reset: true), target);

        AssertStyle(current, isLeaf, "unchanged");
        AssertStyle(first, isLeaf, property);
        AssertStyle(second, isLeaf, property);
        AssertStyle(reset, isLeaf, property, reset: true);

        AssertDetached(current, first, isLeaf);
        AssertDetached(current, second, isLeaf);
        AssertDetached(first, second, isLeaf);
        AssertDetached(first, reset, isLeaf);
        var firstContent = GetContent(first, isLeaf);
        var secondContent = GetContent(second, isLeaf);
        var resetContent = GetContent(reset, isLeaf);

        sourceContent.Segments[0] = new LiteralText { Value = "Source changed", Priority = 100 };
        sourceContent.Segments.Add(new LiteralText { Value = "Source-only token", Priority = 1 });
        current.InfoBars.Clear();

        AssertSavedContent(firstContent);
        AssertSavedContent(secondContent);
        AssertSavedContent(resetContent);

        firstContent.Segments.Clear();
        first.InfoBars.Clear();

        Assert.Equal(3, sourceContent.Segments.Count);
        Assert.Equal("Source changed", Assert.IsType<LiteralText>(sourceContent.Segments[0]).Value);
        AssertSavedContent(secondContent);
        AssertSavedContent(resetContent);
        Assert.Single(second.InfoBars);
        Assert.Single(reset.InfoBars);

        secondContent.Segments[0] = new LiteralText { Value = "Second result changed", Priority = 100 };
        resetContent.Segments.RemoveAt(1);

        Assert.Empty(firstContent.Segments);
        Assert.Equal(3, sourceContent.Segments.Count);
        Assert.Equal(2, secondContent.Segments.Count);
        Assert.Equal("Second result changed", Assert.IsType<LiteralText>(secondContent.Segments[0]).Value);
        Assert.Equal("Saved signature", Assert.IsType<LiteralText>(Assert.Single(resetContent.Segments)).Value);
    }

    [Theory]
    [InlineData(false, "font", false)]
    [InlineData(true, "font", false)]
    [InlineData(false, "size", false)]
    [InlineData(true, "size", false)]
    [InlineData(false, "color", false)]
    [InlineData(true, "color", false)]
    [InlineData(false, "font", true)]
    [InlineData(true, "font", true)]
    [InlineData(false, "size", true)]
    [InlineData(true, "size", true)]
    [InlineData(false, "color", true)]
    [InlineData(true, "color", true)]
    public void Invalid_content_is_rejected_by_the_initial_clone_before_duplicate_info_bar_detection(
        bool isLeaf, string property, bool unsupportedSegment) {
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedTextSegment()] : null!,
        };
        var current = CreateOverrides(isLeaf, malformed);
        current.InfoBars.Add(current.InfoBars[0]);
        var reducer = new WatermarkOverrideReducer();

        if (unsupportedSegment) {
            var exception = Assert.Throws<NotSupportedException>(() =>
                reducer.Reduce(current, CreateCommand(property), CreateTarget(isLeaf)));
            Assert.Equal("Text segment type 'UnsupportedTextSegment' is not supported.", exception.Message);
        } else {
            var exception = Assert.Throws<ArgumentException>(() =>
                reducer.Reduce(current, CreateCommand(property), CreateTarget(isLeaf)));
            Assert.Equal("content", exception.ParamName);
            Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        }

        Assert.Equal(2, current.InfoBars.Count);
        Assert.Same(malformed, isLeaf
            ? current.InfoBars[0].Leaves[0].ContentOverride
            : current.InfoBars[0].Items[0].ContentOverride);
    }

    private static RuntimeTemplateOverrides ReduceChanged(
        WatermarkOverrideReducer reducer,
        RuntimeTemplateOverrides current,
        PropertyEditCommand command,
        WatermarkCapabilityTarget target) {
        var result = reducer.Reduce(current, command, target);
        Assert.Equal(ReduceStatus.Changed, result.Status);
        return Assert.IsType<RuntimeTemplateOverrides>(result.CandidateOverrides);
    }

    private static PropertyEditCommand CreateCommand(string property, bool reset = false) {
        return property switch {
            "font" => new PropertyEditCommand(new TypographyFontKey(),
                new FontIdValue(reset ? "font.default" : "font.edited")),
            "size" => new PropertyEditCommand(new TypographyFontSizeKey(),
                new FontSizePtValue(reset ? 12m : 24m)),
            "color" => new PropertyEditCommand(new TextColorKey(),
                reset ? new ColorDefaultValue() : new ColorValue(EditedColor)),
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };
    }

    private static WatermarkCapabilityTarget CreateTarget(bool isLeaf) => new() {
        Kind = CapabilityTargetKind.InfoBarItem,
        ItemKind = CapabilityItemKind.Text,
        InfoBarId = "info",
        ItemId = isLeaf ? null : "text",
        CombinationItemId = isLeaf ? "combination" : null,
        LeafId = isLeaf ? "leaf" : null,
        DefaultContent = CreateContent(),
        DefaultFontId = "font.default",
        DefaultFontSizePt = 12m,
    };

    private static RuntimeTemplateOverrides CreateOverrides(bool isLeaf, TextContent? targetContent = null) => new() {
        InfoBars = [new InfoBarRuntimeOverride {
            InfoBarId = "info",
            Items = [new InfoBarItemRuntimeOverride {
                ItemId = "text", FontId = "font.original", FontSizePt = 18m,
                Italic = true, Bold = true, Color = OriginalColor, ContentMode = ContentMode.Custom,
                ContentOverride = isLeaf ? CreateContent() : targetContent ?? CreateContent(),
                SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
            }],
            Leaves = [new InfoBarLeafRuntimeOverride {
                CombinationItemId = "combination", LeafId = "leaf", FontId = "font.original", FontSizePt = 18m,
                Italic = true, Bold = true, Color = OriginalColor, ContentMode = ContentMode.Custom,
                ContentOverride = isLeaf ? targetContent ?? CreateContent() : CreateContent(),
                SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
            }],
        }],
    };

    private static TextContent CreateContent() => new() {
        Separator = " / ",
        Segments = [
            new LiteralText { Value = "Saved signature", Priority = 100 },
            new MetadataField { Source = "camera.model", ValueFormat = "valueOnly", Priority = 10 },
        ],
    };

    private static TextContent GetContent(RuntimeTemplateOverrides overrides, bool isLeaf) {
        var infoBar = Assert.Single(overrides.InfoBars);
        return Assert.IsType<TextContent>(isLeaf
            ? Assert.Single(infoBar.Leaves).ContentOverride
            : Assert.Single(infoBar.Items).ContentOverride);
    }

    private static void AssertStyle(RuntimeTemplateOverrides overrides, bool isLeaf, string property, bool reset = false) {
        var infoBar = Assert.Single(overrides.InfoBars);
        var item = Assert.Single(infoBar.Items);
        var leaf = Assert.Single(infoBar.Leaves);
        var style = isLeaf
            ? (leaf.FontId, leaf.FontSizePt, leaf.Color, leaf.Italic, leaf.Bold, leaf.ContentMode, leaf.SeparatorOverride)
            : (item.FontId, item.FontSizePt, item.Color, item.Italic, item.Bold, item.ContentMode, item.SeparatorOverride);
        Assert.Equal(property == "font" ? reset ? null : "font.edited" : "font.original", style.FontId);
        Assert.Equal(property == "size" ? reset ? (decimal?)null : 24m : 18m, style.FontSizePt);
        Assert.Equal(property == "color" ? reset ? (ArgbColor?)null : EditedColor : OriginalColor, style.Color);
        Assert.True(style.Italic);
        Assert.True(style.Bold);
        Assert.Equal(ContentMode.Custom, style.ContentMode);
        Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "), style.SeparatorOverride);
        AssertSavedContent(GetContent(overrides, isLeaf));
    }

    private static void AssertDetached(RuntimeTemplateOverrides source, RuntimeTemplateOverrides result, bool isLeaf) {
        Assert.NotSame(source.InfoBars, result.InfoBars);
        Assert.NotSame(source.InfoBars[0].Items, result.InfoBars[0].Items);
        Assert.NotSame(source.InfoBars[0].Leaves, result.InfoBars[0].Leaves);
        var sourceContent = GetContent(source, isLeaf);
        var resultContent = GetContent(result, isLeaf);
        Assert.NotSame(sourceContent, resultContent);
        Assert.NotSame(sourceContent.Segments, resultContent.Segments);
        Assert.Equal(sourceContent.Segments.Count, resultContent.Segments.Count);
        for (var index = 0; index < sourceContent.Segments.Count; index++) {
            Assert.NotSame(sourceContent.Segments[index], resultContent.Segments[index]);
        }
    }

    private static void AssertSavedContent(TextContent content) {
        Assert.Equal(" / ", content.Separator);
        Assert.Equal(2, content.Segments.Count);
        Assert.Equal("Saved signature", Assert.IsType<LiteralText>(content.Segments[0]).Value);
        var metadata = Assert.IsType<MetadataField>(content.Segments[1]);
        Assert.Equal("camera.model", metadata.Source);
        Assert.Equal("valueOnly", metadata.ValueFormat);
    }

    private sealed class UnsupportedTextSegment : TextSegment { }
}
