using Parergon.App.Models.Logos;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Content_enabled_edits_and_resets_keep_independent_content_snapshots(
        bool defaultActive, bool includeSeparator) {
        var reducer = new WatermarkOverrideReducer();
        var target = CreateTarget(false) with { IsOptional = true, DefaultActive = defaultActive };
        var current = CreateOverrides(false, includeSeparator: includeSeparator);
        var command = new PropertyEditCommand(new ContentEnabledKey(), new BoolValue(!defaultActive));
        var first = ReduceChanged(reducer, current, command, target);
        var second = ReduceChanged(reducer, current, command, target);
        var reset = ReduceChanged(reducer, first,
            new PropertyEditCommand(new ContentEnabledKey(), new BoolValue(defaultActive)), target);

        Assert.Null(current.InfoBars[0].Items[0].Active);
        Assert.Equal(!defaultActive, first.InfoBars[0].Items[0].Active);
        Assert.Equal(!defaultActive, second.InfoBars[0].Items[0].Active);
        Assert.Null(reset.InfoBars[0].Items[0].Active);
        var separator = includeSeparator
            ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " | ")
            : null;
        foreach (var snapshot in new[] { current, first, second, reset }) {
            AssertContentPayload(snapshot, false, separator);
            AssertContentPayload(snapshot, true, separator);
        }

        AssertSnapshotIsolation(current, first, second, reset);
        AssertMutationsAreIsolated(current, first, second, reset, false);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Default_separator_materialization_and_reset_keep_independent_content_snapshots(
        bool isLeaf, bool reset) {
        var reducer = new WatermarkOverrideReducer();
        var template = CreateSeparatorTemplate();
        var target = CreateTarget(isLeaf);
        var current = CreateOverrides(isLeaf, includeSeparator: reset, separatorValue: " / ");
        current.InfoBars[0].DefaultSeparatorOverride = reset
            ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ")
            : null;
        var command = CreateDefaultSeparatorCommand(reset);
        var first = ReduceSeparatorChanged(reducer, template, current, command, target);
        var second = ReduceSeparatorChanged(reducer, template, current, command, target);
        var consecutive = ReduceSeparatorChanged(reducer, template, first,
            CreateDefaultSeparatorCommand(!reset), target);

        AssertDefaultSeparatorPayload(current, materialized: reset);
        AssertDefaultSeparatorPayload(first, materialized: !reset);
        AssertDefaultSeparatorPayload(second, materialized: !reset);
        AssertDefaultSeparatorPayload(consecutive, materialized: reset);
        AssertSnapshotIsolation(current, first, second, consecutive);
        AssertMutationsAreIsolated(current, first, second, consecutive, isLeaf);

        var infoBar = Assert.Single(template.InfoBars);
        Assert.Equal(" ", Assert.IsType<TextInfoBarItem>(infoBar.Items[0]).Content.Separator);
        var templateContent = isLeaf
            ? Assert.IsType<CombinationTextInfoBarItem>(
                Assert.Single(Assert.IsType<CombinationInfoBarItem>(infoBar.Items[2]).Items)).Content
            : Assert.IsType<TextInfoBarItem>(infoBar.Items[1]).Content;
        AssertSavedContent(templateContent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Content_state_edits_preserve_initial_clone_errors_before_duplicate_info_bars(
        bool defaultSeparator, bool unsupportedSegment) {
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedTextSegment()] : null!,
        };
        var current = CreateOverrides(false, malformed);
        current.InfoBars.Add(current.InfoBars[0]);
        var target = CreateTarget(false) with { IsOptional = true, DefaultActive = true };
        var command = defaultSeparator
            ? CreateDefaultSeparatorCommand(reset: false)
            : new PropertyEditCommand(new ContentEnabledKey(), new BoolValue(false));
        var reducer = new WatermarkOverrideReducer();

        if (unsupportedSegment) {
            var exception = Assert.Throws<NotSupportedException>(() =>
                reducer.Reduce(CreateSeparatorTemplate(), current, command, target));
            Assert.Equal("Text segment type 'UnsupportedTextSegment' is not supported.", exception.Message);
        } else {
            var exception = Assert.Throws<ArgumentException>(() =>
                reducer.Reduce(CreateSeparatorTemplate(), current, command, target));
            Assert.Equal("content", exception.ParamName);
            Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        }

        Assert.Equal(2, current.InfoBars.Count);
        Assert.Same(malformed, current.InfoBars[0].Items[0].ContentOverride);
    }

    [Fact]
    public void Invalid_default_separator_is_rejected_before_cloning_malformed_content() {
        var malformed = new TextContent { Segments = null! };
        var current = CreateOverrides(false, malformed);
        current.InfoBars.Add(current.InfoBars[0]);
        var result = new WatermarkOverrideReducer().Reduce(
            CreateSeparatorTemplate(), current,
            new PropertyEditCommand(new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(new SeparatorOverride(
                    SeparatorOverrideMode.Explicit, "invalid\nseparator"))),
            CreateTarget(false));

        Assert.Equal(ReduceStatus.Rejected, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Contains("CR or LF", result.Error!, StringComparison.Ordinal);
        Assert.Equal(2, current.InfoBars.Count);
        Assert.Same(malformed, current.InfoBars[0].Items[0].ContentOverride);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_logo_migration_owns_content_across_independent_and_consecutive_calls(bool selectAuto) {
        var current = CreateOverrides(false);
        var infoBar = current.InfoBars[0];
        var sharedContent = infoBar.Items[0].ContentOverride!;
        infoBar.Items[0] = new InfoBarItemRuntimeOverride {
            ItemId = "text", Active = true, AssetId = "brand.original", ConnectorText = "Legacy connector",
            FontId = "font.original", FontSizePt = 18m, Italic = true, Bold = true,
            Color = OriginalColor, LogoHeightLogical = 48m, ContentMode = ContentMode.Custom,
            ContentOverride = sharedContent,
            SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
        };
        infoBar.Items.Insert(0, new InfoBarItemRuntimeOverride {
            ItemId = "before", ContentOverride = sharedContent,
        });
        infoBar.Items.Add(new InfoBarItemRuntimeOverride {
            ItemId = "after", ContentOverride = sharedContent,
        });
        infoBar.DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ");
        current.InfoBars.Insert(0, new InfoBarRuntimeOverride {
            InfoBarId = "before-info", Items = [infoBar.Items[0]], Leaves = [infoBar.Leaves[0]],
        });
        current.InfoBars.Add(new InfoBarRuntimeOverride {
            InfoBarId = "after-info", Items = [infoBar.Items[2]], Leaves = [infoBar.Leaves[0]],
        });
        var reducer = new WatermarkOverrideReducer();
        var source = selectAuto ? LogoSource.Auto : LogoSource.Registered("brand.edited");
        var first = ReduceChanged(reducer, current, CreateLogoCommand(source), CreateLogoTarget());
        var second = ReduceChanged(reducer, current, CreateLogoCommand(source), CreateLogoTarget());
        var consecutiveSource = selectAuto ? LogoSource.Registered("brand.consecutive") : LogoSource.Auto;
        var consecutive = ReduceChanged(reducer, first,
            CreateLogoCommand(consecutiveSource), CreateLogoTarget());

        foreach (var snapshot in new[] { first, second, consecutive }) {
            Assert.Equal(new[] { "before-info", "info", "after-info" }, snapshot.InfoBars.Select(bar => bar.InfoBarId));
            var migratedBar = snapshot.InfoBars[1];
            Assert.Equal(new[] { "before", "text", "after" }, migratedBar.Items.Select(item => item.ItemId));
            var migrated = migratedBar.Items[1];
            Assert.Null(migrated.Active);
            Assert.Null(migrated.AssetId);
            Assert.Null(migrated.ConnectorText);
            Assert.Equal("font.original", migrated.FontId);
            Assert.Equal(18m, migrated.FontSizePt);
            Assert.True(migrated.Italic);
            Assert.True(migrated.Bold);
            Assert.Equal(OriginalColor, migrated.Color);
            Assert.Equal(48m, migrated.LogoHeightLogical);
            Assert.Equal(ContentMode.Custom, migrated.ContentMode);
            Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "), migrated.SeparatorOverride);
            Assert.Equal(infoBar.DefaultSeparatorOverride, migratedBar.DefaultSeparatorOverride);
            Assert.Equal("combination", Assert.Single(migratedBar.Leaves).CombinationItemId);
            Assert.Equal("leaf", migratedBar.Leaves[0].LeafId);
            foreach (var content in GetAllContent(snapshot)) {
                AssertSavedContent(content);
            }
            var contentObjects = GetAllContent(snapshot);
            Assert.Equal(contentObjects.Length, contentObjects.Distinct(ReferenceEqualityComparer.Instance).Count());
        }
        Assert.Equal(source == LogoSource.Auto ? 0 : 1, first.Logos.Count);
        if (first.Logos.Count > 0) {
            Assert.Equal(source, first.Logos[0].Source);
        }
        Assert.Equal(consecutiveSource == LogoSource.Auto ? 0 : 1, consecutive.Logos.Count);
        Assert.True(infoBar.Items[1].Active);
        Assert.Equal("brand.original", infoBar.Items[1].AssetId);
        Assert.Equal("Legacy connector", infoBar.Items[1].ConnectorText);
        foreach (var pair in new[] { (current, first), (current, second), (first, second), (first, consecutive) }) {
            AssertLegacySnapshotsDetached(pair.Item1, pair.Item2);
        }

        sharedContent.Segments.Clear();
        current.InfoBars.Clear();
        foreach (var snapshot in new[] { first, second, consecutive }) {
            foreach (var content in GetAllContent(snapshot)) {
                AssertSavedContent(content);
            }
        }
        foreach (var content in GetAllContent(first)) {
            content.Segments.Clear();
        }
        first.InfoBars.Clear();
        foreach (var snapshot in new[] { second, consecutive }) {
            foreach (var content in GetAllContent(snapshot)) {
                AssertSavedContent(content);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_logo_only_fields_remove_the_target_bar_and_preserve_other_bar_order(bool includeConnector) {
        var current = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride { InfoBarId = "before-info" },
                new InfoBarRuntimeOverride {
                    InfoBarId = "info",
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "text", Active = true, AssetId = "brand.original",
                        ConnectorText = includeConnector ? "Legacy connector" : null,
                    }],
                },
                new InfoBarRuntimeOverride { InfoBarId = "after-info" },
            ],
        };

        var candidate = ReduceChanged(new WatermarkOverrideReducer(), current,
            CreateLogoCommand(LogoSource.Auto), CreateLogoTarget());

        Assert.Equal(new[] { "before-info", "after-info" }, candidate.InfoBars.Select(bar => bar.InfoBarId));
        Assert.Equal(3, current.InfoBars.Count);
        Assert.Equal(includeConnector ? "Legacy connector" : null, current.InfoBars[1].Items[0].ConnectorText);
        Assert.NotSame(current.InfoBars[0], candidate.InfoBars[0]);
        Assert.NotSame(current.InfoBars[2], candidate.InfoBars[1]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Legacy_logo_migration_preserves_initial_item_and_leaf_clone_errors(bool isLeaf, bool unsupportedSegment) {
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedTextSegment()] : null!,
        };
        var current = CreateOverrides(isLeaf, malformed);

        if (unsupportedSegment) {
            var exception = Assert.Throws<NotSupportedException>(() => new WatermarkOverrideReducer().Reduce(
                current, CreateLogoCommand(LogoSource.Registered("brand.edited")), CreateLogoTarget()));
            Assert.Equal("Text segment type 'UnsupportedTextSegment' is not supported.", exception.Message);
        } else {
            var exception = Assert.Throws<ArgumentException>(() => new WatermarkOverrideReducer().Reduce(
                current, CreateLogoCommand(LogoSource.Registered("brand.edited")), CreateLogoTarget()));
            Assert.Equal("content", exception.ParamName);
            Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        }

        Assert.Same(malformed, GetContent(current, isLeaf));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Logo_no_change_and_duplicate_source_rejection_precede_malformed_content_clone(bool duplicateLogo) {
        var malformed = new TextContent { Segments = null! };
        var current = CreateOverrides(false, malformed);
        if (duplicateLogo) {
            current.Logos.Add(new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1, InfoBarId = "info", ItemId = "text", Source = LogoSource.Auto,
            });
            current.Logos.Add(current.Logos[0]);
        }

        var result = new WatermarkOverrideReducer().Reduce(current,
            CreateLogoCommand(LogoSource.Auto), CreateLogoTarget());

        Assert.Equal(duplicateLogo ? ReduceStatus.Rejected : ReduceStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
        if (duplicateLogo) {
            Assert.Contains("duplicate Logo source entries", result.Error!, StringComparison.Ordinal);
        }
        Assert.Same(malformed, GetContent(current, false));
    }

    [Fact]
    public void Legacy_logo_migration_retains_the_existing_null_leaf_exception() {
        var current = CreateOverrides(false);
        current.InfoBars[0].Leaves[0] = null!;

        Assert.Throws<NullReferenceException>(() => new WatermarkOverrideReducer().Reduce(current,
            CreateLogoCommand(LogoSource.Registered("brand.edited")), CreateLogoTarget()));

        Assert.Null(Assert.Single(current.InfoBars[0].Leaves));
        AssertSavedContent(GetContent(current, false));
    }

    [Theory]
    [InlineData(false, CanvasSide.Top)]
    [InlineData(false, CanvasSide.Right)]
    [InlineData(false, CanvasSide.Bottom)]
    [InlineData(false, CanvasSide.Left)]
    [InlineData(true, CanvasSide.Top)]
    [InlineData(true, CanvasSide.Right)]
    [InlineData(true, CanvasSide.Bottom)]
    [InlineData(true, CanvasSide.Left)]
    public void Frame_edits_keep_complete_independent_snapshots_and_split_shared_source_sides(
        bool isPercent, CanvasSide side) {
        var reducer = new WatermarkOverrideReducer();
        var current = CreateFrameOverrides();
        Assert.Same(current.Frame!.Top, current.Frame.Right);
        Assert.Same(current.Frame.Top, current.Frame.Bottom);
        Assert.Same(current.Frame.Top, current.Frame.Left);

        var first = ReduceFrameChanged(reducer, current, CreateFrameCommand(isPercent, side));
        var second = ReduceFrameChanged(reducer, current, CreateFrameCommand(isPercent, side));
        var consecutive = ReduceFrameChanged(reducer, first,
            CreateFrameCommand(isPercent, side, originalValue: true));

        AssertFrameValues(current, isPercent, side, edited: false);
        AssertFrameValues(first, isPercent, side, edited: true);
        AssertFrameValues(second, isPercent, side, edited: true);
        AssertFrameValues(consecutive, isPercent, side, edited: false);
        foreach (var snapshot in new[] { current, first, second, consecutive }) {
            AssertUnrelatedFramePayload(snapshot);
        }
        foreach (var snapshot in new[] { first, second, consecutive }) {
            var sides = new[] { snapshot.Frame!.Top, snapshot.Frame.Right, snapshot.Frame.Bottom, snapshot.Frame.Left };
            for (var index = 0; index < sides.Length; index++) {
                for (var other = index + 1; other < sides.Length; other++) {
                    Assert.NotSame(sides[index], sides[other]);
                }
            }
        }
        foreach (var pair in new[] { (current, first), (current, second), (first, second), (first, consecutive) }) {
            AssertFrameSnapshotsDetached(pair.Item1, pair.Item2);
            AssertLegacySnapshotsDetached(pair.Item1, pair.Item2);
        }

        var sourceItemContent = GetContent(current, false);
        var sourceLeafContent = GetContent(current, true);
        sourceItemContent.Segments.Clear();
        sourceLeafContent.Segments.Add(new LiteralText { Value = "Source-only token", Priority = 1 });
        current.InfoBars.Clear();
        current.Logos.Clear();
        foreach (var snapshot in new[] { first, second, consecutive }) {
            AssertUnrelatedFramePayload(snapshot);
        }

        var firstItemContent = GetContent(first, false);
        firstItemContent.Segments.Clear();
        GetContent(first, true).Segments.Clear();
        first.InfoBars.Clear();
        first.Logos.Clear();
        AssertUnrelatedFramePayload(second);
        AssertUnrelatedFramePayload(consecutive);
        Assert.Empty(sourceItemContent.Segments);
        Assert.Equal(3, sourceLeafContent.Segments.Count);
        Assert.Empty(firstItemContent.Segments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Frame_edits_create_only_the_requested_side_when_the_source_frame_is_null(bool isPercent) {
        var current = CreateFrameOverrides(includeFrame: false);
        var result = ReduceFrameChanged(new WatermarkOverrideReducer(), current,
            CreateFrameCommand(isPercent, CanvasSide.Right));

        Assert.Null(current.Frame);
        var frame = Assert.IsType<FrameRuntimeOverrides>(result.Frame);
        var side = Assert.IsType<FrameSideRuntimeOverride>(frame.Right);
        Assert.Equal(isPercent ? 24m : (decimal?)null, side.Percent);
        Assert.Equal(isPercent ? (ArgbColor?)null : EditedColor, side.Color);
        Assert.Null(frame.Top);
        Assert.Null(frame.Bottom);
        Assert.Null(frame.Left);
        AssertUnrelatedFramePayload(current);
        AssertUnrelatedFramePayload(result);
        AssertLegacySnapshotsDetached(current, result);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Frame_no_change_precedes_cloning_malformed_item_or_leaf_content(
        bool isPercent, bool isLeaf, bool unsupportedSegment) {
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedTextSegment()] : null!,
        };
        var current = CreateFrameOverrides(isLeaf: isLeaf, targetContent: malformed);
        var result = new WatermarkOverrideReducer().Reduce(current,
            CreateFrameCommand(isPercent, CanvasSide.Top, originalValue: true));

        Assert.Equal(ReduceStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.Error);
        Assert.Same(malformed, GetContent(current, isLeaf));
        AssertFrameValues(current, isPercent, CanvasSide.Top, edited: false);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Changed_frame_edits_retain_the_original_malformed_content_clone_error(
        bool isPercent, bool isLeaf, bool unsupportedSegment) {
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedTextSegment()] : null!,
        };
        var current = CreateFrameOverrides(isLeaf: isLeaf, targetContent: malformed);
        var reducer = new WatermarkOverrideReducer();
        var command = CreateFrameCommand(isPercent, CanvasSide.Left);

        if (unsupportedSegment) {
            var exception = Assert.Throws<NotSupportedException>(() => reducer.Reduce(current, command));
            Assert.Equal("Text segment type 'UnsupportedTextSegment' is not supported.", exception.Message);
        } else {
            var exception = Assert.Throws<ArgumentException>(() => reducer.Reduce(current, command));
            Assert.Equal("content", exception.ParamName);
            Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        }

        Assert.Same(malformed, GetContent(current, isLeaf));
        AssertFrameValues(current, isPercent, CanvasSide.Left, edited: false);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Invalid_frame_sides_precede_cloning_malformed_content_even_when_the_source_frame_is_null(
        bool isPercent, bool includeFrame, bool isLeaf) {
        var invalidSide = (CanvasSide)123;
        var malformed = new TextContent { Segments = null! };
        var current = CreateFrameOverrides(includeFrame, isLeaf, malformed);
        var originalFrame = current.Frame;
        var expected = new ArgumentOutOfRangeException("side", invalidSide, null);
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WatermarkOverrideReducer().Reduce(current, CreateFrameCommand(isPercent, invalidSide)));

        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal("side", actual.ParamName);
        Assert.Equal(invalidSide, actual.ActualValue);
        Assert.Same(originalFrame, current.Frame);
        Assert.Same(malformed, GetContent(current, isLeaf));
    }

    private static PropertyEditCommand CreateFrameCommand(bool isPercent, CanvasSide side,
        bool originalValue = false) => isPercent
        ? new PropertyEditCommand(new FramePercentKey(side), new PercentageValue(originalValue ? 7m : 24m))
        : new PropertyEditCommand(new FrameColorKey(side), new ColorValue(originalValue ? OriginalColor : EditedColor));

    private static RuntimeTemplateOverrides CreateFrameOverrides(bool includeFrame = true,
        bool isLeaf = false, TextContent? targetContent = null) {
        var contentOverrides = CreateOverrides(isLeaf, targetContent);
        contentOverrides.InfoBars[0].DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ");
        var sharedSide = new FrameSideRuntimeOverride { Percent = 7m, Color = OriginalColor };
        return new RuntimeTemplateOverrides {
            PhotoCorners = new PhotoCornersRuntimeOverride(true, 14m),
            OverlayPosition = new OverlayPositionRuntimeOverride { OverlayId = "overlay", Anchor = OverlayAnchor.TopRight },
            InfoBarPosition = new InfoBarPositionRuntimeOverride { InfoBarId = "info", Side = CanvasSide.Bottom },
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "info", Percent = 13m },
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 11m },
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(20m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(30m),
            Frame = includeFrame
                ? new FrameRuntimeOverrides { Top = sharedSide, Right = sharedSide, Bottom = sharedSide, Left = sharedSide }
                : null,
            InfoBars = contentOverrides.InfoBars,
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = "info", ItemId = "logo", Source = LogoSource.Registered("saved-logo"),
            }],
        };
    }

    private static RuntimeTemplateOverrides ReduceFrameChanged(WatermarkOverrideReducer reducer,
        RuntimeTemplateOverrides current, PropertyEditCommand command) {
        var result = reducer.Reduce(current, command);
        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Null(result.Error);
        return Assert.IsType<RuntimeTemplateOverrides>(result.CandidateOverrides);
    }

    private static void AssertFrameValues(RuntimeTemplateOverrides snapshot, bool isPercent,
        CanvasSide editedSide, bool edited) {
        var frame = Assert.IsType<FrameRuntimeOverrides>(snapshot.Frame);
        foreach (var side in new[] { CanvasSide.Top, CanvasSide.Right, CanvasSide.Bottom, CanvasSide.Left }) {
            var value = Assert.IsType<FrameSideRuntimeOverride>(frame.GetSide(side));
            Assert.Equal(edited && isPercent && side == editedSide ? 24m : 7m, value.Percent);
            Assert.Equal(edited && !isPercent && side == editedSide ? EditedColor : OriginalColor, value.Color);
        }
    }

    private static void AssertUnrelatedFramePayload(RuntimeTemplateOverrides snapshot) {
        Assert.Equal(new PhotoCornersRuntimeOverride(true, 14m), snapshot.PhotoCorners);
        Assert.Equal("overlay", snapshot.OverlayPosition!.OverlayId);
        Assert.Equal(OverlayAnchor.TopRight, snapshot.OverlayPosition.Anchor);
        Assert.Equal("info", snapshot.InfoBarPosition!.InfoBarId);
        Assert.Equal(CanvasSide.Bottom, snapshot.InfoBarPosition.Side);
        Assert.Equal("info", snapshot.InfoBarSize!.InfoBarId);
        Assert.Equal(13m, snapshot.InfoBarSize.Percent);
        Assert.Equal(11m, snapshot.SidebarWidth!.Percent);
        Assert.Equal(BackgroundMode.Black, snapshot.BackgroundModeOverride);
        Assert.Equal(NormalizedIntensity.FromPercent(20m), snapshot.BackgroundBlurOverride);
        Assert.Equal(NormalizedIntensity.FromPercent(30m), snapshot.BackgroundShadowOverride);
        Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Explicit, " # "),
            Assert.Single(snapshot.InfoBars).DefaultSeparatorOverride);
        AssertContentPayload(snapshot, false, new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "));
        AssertContentPayload(snapshot, true, new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "));
        var logo = Assert.Single(snapshot.Logos);
        Assert.Equal(LogoSlot.Logo2, logo.Slot);
        Assert.Equal("info", logo.InfoBarId);
        Assert.Equal("logo", logo.ItemId);
        Assert.Equal(LogoSource.Registered("saved-logo"), logo.Source);
    }

    private static void AssertFrameSnapshotsDetached(RuntimeTemplateOverrides source, RuntimeTemplateOverrides result) {
        Assert.NotSame(source, result);
        Assert.NotSame(source.Frame, result.Frame);
        foreach (var side in new[] { CanvasSide.Top, CanvasSide.Right, CanvasSide.Bottom, CanvasSide.Left }) {
            Assert.NotSame(source.Frame!.GetSide(side), result.Frame!.GetSide(side));
        }
        Assert.NotSame(source.PhotoCorners, result.PhotoCorners);
        Assert.NotSame(source.OverlayPosition, result.OverlayPosition);
        Assert.NotSame(source.InfoBarPosition, result.InfoBarPosition);
        Assert.NotSame(source.InfoBarSize, result.InfoBarSize);
        Assert.NotSame(source.SidebarWidth, result.SidebarWidth);
        Assert.NotSame(source.Logos, result.Logos);
        Assert.NotSame(Assert.Single(source.Logos), Assert.Single(result.Logos));
    }

    private static WatermarkCapabilityTarget CreateLogoTarget() => new() {
        Kind = CapabilityTargetKind.InfoBarItem, ItemKind = CapabilityItemKind.Logo,
        InfoBarId = "info", ItemId = "text", LogoSlot = LogoSlot.Logo1,
        DefaultLogoSource = LogoSource.Auto,
    };

    private static PropertyEditCommand CreateLogoCommand(LogoSource source) => new(
        new LogoSourceKey(LogoSlot.Logo1), new LogoSourceValue(source));

    private static TextContent[] GetAllContent(RuntimeTemplateOverrides snapshot) => snapshot.InfoBars
        .SelectMany(bar => bar.Items.Select(item => item.ContentOverride)
            .Concat(bar.Leaves.Select(leaf => leaf.ContentOverride)))
        .Where(content => content is not null)
        .Select(content => content!)
        .ToArray();

    private static void AssertLegacySnapshotsDetached(RuntimeTemplateOverrides source, RuntimeTemplateOverrides result) {
        Assert.NotSame(source, result);
        Assert.NotSame(source.InfoBars, result.InfoBars);
        Assert.Equal(source.InfoBars.Count, result.InfoBars.Count);
        for (var index = 0; index < source.InfoBars.Count; index++) {
            var sourceBar = source.InfoBars[index];
            var resultBar = result.InfoBars[index];
            Assert.NotSame(sourceBar, resultBar);
            Assert.NotSame(sourceBar.Items, resultBar.Items);
            Assert.NotSame(sourceBar.Leaves, resultBar.Leaves);
            Assert.Equal(sourceBar.Items.Count, resultBar.Items.Count);
            Assert.Equal(sourceBar.Leaves.Count, resultBar.Leaves.Count);
            if (sourceBar.DefaultSeparatorOverride is not null) {
                Assert.NotSame(sourceBar.DefaultSeparatorOverride, resultBar.DefaultSeparatorOverride);
            }
            foreach (var pair in sourceBar.Items.Zip(resultBar.Items)) {
                Assert.NotSame(pair.First, pair.Second);
                if (pair.First.SeparatorOverride is not null) {
                    Assert.NotSame(pair.First.SeparatorOverride, pair.Second.SeparatorOverride);
                }
            }
            foreach (var pair in sourceBar.Leaves.Zip(resultBar.Leaves)) {
                Assert.NotSame(pair.First, pair.Second);
                if (pair.First.SeparatorOverride is not null) {
                    Assert.NotSame(pair.First.SeparatorOverride, pair.Second.SeparatorOverride);
                }
            }
        }
        foreach (var pair in GetAllContent(source).Zip(GetAllContent(result))) {
            Assert.NotSame(pair.First, pair.Second);
            Assert.NotSame(pair.First.Segments, pair.Second.Segments);
            Assert.Equal(pair.First.Segments.Count, pair.Second.Segments.Count);
            foreach (var segments in pair.First.Segments.Zip(pair.Second.Segments)) {
                Assert.NotSame(segments.First, segments.Second);
            }
        }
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

    private static RuntimeTemplateOverrides CreateOverrides(bool isLeaf, TextContent? targetContent = null,
        bool includeSeparator = true, string separatorValue = " | ") => new() {
        InfoBars = [new InfoBarRuntimeOverride {
            InfoBarId = "info",
            Items = [new InfoBarItemRuntimeOverride {
                ItemId = "text", FontId = "font.original", FontSizePt = 18m,
                Italic = true, Bold = true, Color = OriginalColor, ContentMode = ContentMode.Custom,
                ContentOverride = isLeaf ? CreateContent() : targetContent ?? CreateContent(),
                SeparatorOverride = includeSeparator
                    ? new SeparatorOverride(SeparatorOverrideMode.Explicit, separatorValue)
                    : null,
            }],
            Leaves = [new InfoBarLeafRuntimeOverride {
                CombinationItemId = "combination", LeafId = "leaf", FontId = "font.original", FontSizePt = 18m,
                Italic = true, Bold = true, Color = OriginalColor, ContentMode = ContentMode.Custom,
                ContentOverride = isLeaf ? targetContent ?? CreateContent() : CreateContent(),
                SeparatorOverride = includeSeparator
                    ? new SeparatorOverride(SeparatorOverrideMode.Explicit, separatorValue)
                    : null,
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

    private static PropertyEditCommand CreateDefaultSeparatorCommand(bool reset) => new(
        new ContentDefaultSeparatorKey(),
        new ContentDefaultSeparatorValue(reset
            ? new SeparatorOverride(SeparatorOverrideMode.Inherit)
            : new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ")));

    private static RuntimeTemplateOverrides ReduceSeparatorChanged(
        WatermarkOverrideReducer reducer, WatermarkTemplate template, RuntimeTemplateOverrides current,
        PropertyEditCommand command, WatermarkCapabilityTarget target) {
        var result = reducer.Reduce(template, current, command, target);
        Assert.Equal(ReduceStatus.Changed, result.Status);
        return Assert.IsType<RuntimeTemplateOverrides>(result.CandidateOverrides);
    }

    private static WatermarkTemplate CreateSeparatorTemplate() => new() {
        FormatVersion = 6,
        Id = "separator-ownership",
        Name = "Separator ownership",
        Canvas = new CanvasDefinition {
            CoordinateSystem = CoordinateSystem.Percent,
            VisualReference = VisualReference.LongEdge,
        },
        Frame = new FrameDefinition {
            Top = new FrameSideSpec { Type = FrameSideType.None },
            Right = new FrameSideSpec { Type = FrameSideType.None },
            Bottom = new FrameSideSpec { Type = FrameSideType.InfoBar, InfoBarId = "info", Percent = 10m },
            Left = new FrameSideSpec { Type = FrameSideType.None },
        },
        InfoBars = [new InfoBar {
            Id = "info",
            Items = [
                new TextInfoBarItem {
                    Id = "default", Order = 0, Row = 0, Column = InfoBarColumn.Left,
                    Content = new TextContent {
                        Separator = " ", Segments = [new LiteralText { Value = "Default", Priority = 100 }],
                    },
                    Font = new FontSpec { FontId = "font.default", FontSizePt = 12m },
                },
                new TextInfoBarItem {
                    Id = "text", Order = 1, Row = 0, Column = InfoBarColumn.Left,
                    Content = CreateContent(),
                    Font = new FontSpec { FontId = "font.default", FontSizePt = 12m },
                },
                new CombinationInfoBarItem {
                    Id = "combination", Order = 2, Row = 0, Column = InfoBarColumn.Left,
                    Direction = CombinationDirection.Vertical,
                    HorizontalAlignment = CombinationHorizontalAlignment.Start,
                    Items = [new CombinationTextInfoBarItem {
                        Id = "leaf", Content = CreateContent(),
                        Font = new FontSpec { FontId = "font.default", FontSizePt = 12m },
                    }],
                },
            ],
        }],
    };

    private static void AssertContentPayload(RuntimeTemplateOverrides snapshot, bool isLeaf,
        SeparatorOverride? separator) {
        var infoBar = Assert.Single(snapshot.InfoBars);
        var item = Assert.Single(infoBar.Items);
        var leaf = Assert.Single(infoBar.Leaves);
        var payload = isLeaf
            ? (leaf.FontId, leaf.FontSizePt, leaf.Color, leaf.Italic, leaf.Bold, leaf.ContentMode, leaf.SeparatorOverride)
            : (item.FontId, item.FontSizePt, item.Color, item.Italic, item.Bold, item.ContentMode, item.SeparatorOverride);
        Assert.Equal("font.original", payload.FontId);
        Assert.Equal(18m, payload.FontSizePt);
        Assert.Equal(OriginalColor, payload.Color);
        Assert.True(payload.Italic);
        Assert.True(payload.Bold);
        Assert.Equal(ContentMode.Custom, payload.ContentMode);
        Assert.Equal(separator, payload.SeparatorOverride);
        AssertSavedContent(GetContent(snapshot, isLeaf));
    }

    private static void AssertDefaultSeparatorPayload(RuntimeTemplateOverrides snapshot, bool materialized) {
        Assert.Equal(materialized ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ") : null,
            snapshot.InfoBars[0].DefaultSeparatorOverride);
        var separator = materialized ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ") : null;
        AssertContentPayload(snapshot, false, separator);
        AssertContentPayload(snapshot, true, separator);
    }

    private static void AssertSnapshotIsolation(RuntimeTemplateOverrides source, RuntimeTemplateOverrides first,
        RuntimeTemplateOverrides second, RuntimeTemplateOverrides consecutive) {
        foreach (var pair in new[] { (source, first), (source, second), (first, second), (first, consecutive) }) {
            Assert.NotSame(pair.Item1, pair.Item2);
            Assert.NotSame(pair.Item1.InfoBars[0], pair.Item2.InfoBars[0]);
            Assert.NotSame(pair.Item1.InfoBars[0].Items[0], pair.Item2.InfoBars[0].Items[0]);
            Assert.NotSame(pair.Item1.InfoBars[0].Leaves[0], pair.Item2.InfoBars[0].Leaves[0]);
            AssertDetached(pair.Item1, pair.Item2, false);
            AssertDetached(pair.Item1, pair.Item2, true);
            var firstSeparator = pair.Item1.InfoBars[0].Items[0].SeparatorOverride;
            var secondSeparator = pair.Item2.InfoBars[0].Items[0].SeparatorOverride;
            if (firstSeparator is not null && secondSeparator is not null) {
                Assert.NotSame(firstSeparator, secondSeparator);
            }
        }
    }

    private static void AssertMutationsAreIsolated(RuntimeTemplateOverrides source, RuntimeTemplateOverrides first,
        RuntimeTemplateOverrides second, RuntimeTemplateOverrides consecutive, bool isLeaf) {
        var sourceContent = GetContent(source, isLeaf);
        var firstContent = GetContent(first, isLeaf);
        var secondContent = GetContent(second, isLeaf);
        var consecutiveContent = GetContent(consecutive, isLeaf);
        sourceContent.Segments[0] = new LiteralText { Value = "Source changed", Priority = 100 };
        sourceContent.Segments.Add(new LiteralText { Value = "Source-only token", Priority = 1 });
        source.InfoBars.Clear();
        AssertSavedContent(firstContent);
        AssertSavedContent(secondContent);
        AssertSavedContent(consecutiveContent);

        firstContent.Segments.Clear();
        first.InfoBars.Clear();
        Assert.Equal(3, sourceContent.Segments.Count);
        AssertSavedContent(secondContent);
        AssertSavedContent(consecutiveContent);
        secondContent.Segments[0] = new LiteralText { Value = "Second result changed", Priority = 100 };
        consecutiveContent.Segments.RemoveAt(1);
        Assert.Empty(firstContent.Segments);
        Assert.Equal(3, sourceContent.Segments.Count);
        Assert.Equal(2, secondContent.Segments.Count);
        Assert.Equal("Saved signature", Assert.IsType<LiteralText>(Assert.Single(consecutiveContent.Segments)).Value);
    }

    private sealed class UnsupportedTextSegment : TextSegment { }
}
