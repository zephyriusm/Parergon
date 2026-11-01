using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WatermarkPropertyBatchEditTests {
    private static readonly ArgbColor Blue = new(255, 20, 80, 220);
    private static readonly ArgbColor Red = new(255, 220, 40, 20);

    [Fact]
    public void Size_batch_commits_all_four_regions_once_and_preserves_other_styles_content_and_layout() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var commands = TextTargets(loaded.Capabilities).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(17m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 41, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(42, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        var after = result.CandidateEffectiveTemplate!;
        foreach (var target in TextTargets(loaded.Capabilities)) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(after, target);
            Assert.Equal(17m, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.Equal(oldStyle.Font.Color, newStyle.Font.Color);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
        Assert.Equal(before.InfoBars.Single().Items.Select(Layout), after.InfoBars.Single().Items.Select(Layout));
        Assert.Equal(Blue, result.CandidateOverrides!.Frame!.Top!.Color);
        Assert.Equal(" / ", result.CandidateOverrides.InfoBars.Single().DefaultSeparatorOverride!.Value);
        Assert.Equal(15m, current.InfoBars.Single().Items.Single(item => item.ItemId == "lens-model").FontSizePt);
        Assert.Equal(18m, current.InfoBars.Single().Leaves.Single(item => item.LeafId == "shooting-params").FontSizePt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bold_or_italic_batch_preserves_each_regions_font_family_size_color_and_other_emphasis(bool editBold) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var targets = TextTargets(loaded.Capabilities);
        var commands = targets.Select(target => new PropertyEditCommand(
            new TypographyFontKey(),
            editBold
                ? new FontIdValue(GetText(before, target).Font.FontId, bold: true)
                : new FontIdValue(GetText(before, target).Font.FontId, italic: false),
            target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 10, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(11, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        foreach (var target in targets) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(result.CandidateEffectiveTemplate!, target);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.FontSizePt, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.Color, newStyle.Font.Color);
            Assert.Equal(editBold || oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(editBold && oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
    }

    [Fact]
    public void Color_batch_applies_only_to_requested_regions() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var before = CreateBuilder().Build(loaded.Template, current);
        var targets = TextTargets(loaded.Capabilities);
        var selected = new[] { targets[0], targets[2] };
        var commands = selected.Select(target => new PropertyEditCommand(
            new TextColorKey(), new ColorValue(Blue), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 10, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        foreach (var target in targets) {
            var oldStyle = GetText(before, target);
            var newStyle = GetText(result.CandidateEffectiveTemplate!, target);
            Assert.Equal(selected.Contains(target) ? Blue : oldStyle.Font.Color, newStyle.Font.Color);
            Assert.Equal(oldStyle.Font.FontId, newStyle.Font.FontId);
            Assert.Equal(oldStyle.Font.FontSizePt, newStyle.Font.FontSizePt);
            Assert.Equal(oldStyle.Font.Bold, newStyle.Font.Bold);
            Assert.Equal(oldStyle.Font.Italic, newStyle.Font.Italic);
            Assert.True(TextContentUtilities.AreEqual(oldStyle.Content, newStyle.Content));
        }
    }

    [Fact]
    public void Invalid_later_target_rejects_the_entire_batch_without_exposing_partial_changes() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var targets = TextTargets(loaded.Capabilities);
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
            capability.PropertyKey is TypographyFontSizeKey && capability.Target?.ItemId == targets[1].ItemId
                ? capability with { Maximum = 12m }
                : capability));
        var commands = targets.Take(2).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(17m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, capabilities, 41, commands);

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Contains("12pt", result.Error!, StringComparison.Ordinal);
        Assert.Equal(15m, current.InfoBars.Single().Items.Single(item => item.ItemId == targets[0].ItemId).FontSizePt);
        Assert.Equal(16m, current.InfoBars.Single().Items.Single(item => item.ItemId == targets[1].ItemId).FontSizePt);
    }

    [Fact]
    public void Batch_with_changed_and_unchanged_targets_still_commits_once() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var commands = TextTargets(loaded.Capabilities).Take(2).Select(target => new PropertyEditCommand(
            new TypographyFontSizeKey(), new FontSizePtValue(15m), target)).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(9, result.Revision);
        Assert.All(result.CandidateOverrides!.InfoBars.Single().Items,
            item => Assert.Equal(15m, item.FontSizePt));
    }

    [Fact]
    public void Unchanged_batch_returns_no_candidate_and_no_revision() {
        var loaded = LoadClassic();
        var commands = TextTargets(loaded.Capabilities).Select(target => {
            var capability = loaded.Capabilities.Single(item => item.PropertyKey is TypographyFontSizeKey
                && ToIdentity(item.Target!) == target);
            return new PropertyEditCommand(new TypographyFontSizeKey(),
                new FontSizePtValue(capability.Target!.DefaultFontSizePt!.Value), target);
        }).ToArray();

        var result = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, commands);

        Assert.Equal(PropertyEditStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
    }

    [Fact]
    public void Batch_rejects_multiple_properties_and_non_style_edits() {
        var loaded = LoadClassic();
        var target = TextTargets(loaded.Capabilities)[0];
        var mixed = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, [
                new PropertyEditCommand(new TypographyFontSizeKey(), new FontSizePtValue(15m), target),
                new PropertyEditCommand(new TextColorKey(), new ColorValue(Blue), target),
            ]);
        var content = CreateService().ApplyBatch(loaded.Template, new RuntimeTemplateOverrides(),
            loaded.Capabilities, 8, [
                new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                    Segments = [new LiteralText { Value = "changed" }],
                }), target),
            ]);

        Assert.Equal(PropertyEditStatus.ValidationFailed, mixed.Status);
        Assert.Equal(PropertyEditStatus.ValidationFailed, content.Status);
        Assert.Null(mixed.CandidateOverrides);
        Assert.Null(content.CandidateOverrides);
    }

    [Theory]
    [InlineData("font", false)]
    [InlineData("font", true)]
    [InlineData("size", false)]
    [InlineData("size", true)]
    [InlineData("color", false)]
    [InlineData("color", true)]
    public void Batch_candidates_and_effective_content_remain_independent_across_calls(string property, bool isLeaf) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var target = ContentTarget(isLeaf);
        var otherTarget = ContentTarget(!isLeaf);
        var commands = new[] { StyleCommand(property, target), StyleCommand(property, otherTarget) };
        var service = CreateService();

        var first = service.ApplyBatch(loaded.Template, current, loaded.Capabilities, 8, commands);
        var second = service.ApplyBatch(loaded.Template, current, loaded.Capabilities, 8, commands);
        var consecutive = service.ApplyBatch(loaded.Template, first.CandidateOverrides!, loaded.Capabilities,
            9, [StyleCommand(property, target, original: true)]);

        Assert.Equal(PropertyEditStatus.Committed, first.Status);
        Assert.Equal(PropertyEditStatus.Committed, second.Status);
        Assert.Equal(PropertyEditStatus.Committed, consecutive.Status);
        Assert.Equal(9, first.Revision);
        Assert.Equal(9, second.Revision);
        Assert.Equal(10, consecutive.Revision);
        AssertDetachedBatch(current, first.CandidateOverrides!);
        AssertDetachedBatch(current, second.CandidateOverrides!);
        AssertDetachedBatch(first.CandidateOverrides!, second.CandidateOverrides!);
        AssertDetachedBatch(first.CandidateOverrides!, consecutive.CandidateOverrides!);
        var snapshots = new[] { first, second, consecutive };
        var saved = new[] { target, otherTarget }.Select(identity => (
            Target: identity,
            Content: TextContentUtilities.Clone(GetOverrideContent(current, identity)),
            Effective: TextContentUtilities.Clone(GetText(first.CandidateEffectiveTemplate!, identity).Content))).ToArray();
        foreach (var result in snapshots) {
            foreach (var entry in saved) {
                var content = GetOverrideContent(result.CandidateOverrides!, entry.Target);
                var effective = GetText(result.CandidateEffectiveTemplate!, entry.Target).Content;
                Assert.NotSame(content, effective);
                Assert.NotSame(content.Segments, effective.Segments);
                Assert.NotSame(content.Segments[0], effective.Segments[0]);
            }
        }

        GetOverrideContent(current, target).Segments[0] = new LiteralText { Value = "Source changed" };
        current.InfoBars[0].DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, "source");
        current.InfoBars.Clear();
        foreach (var result in snapshots) {
            Assert.Equal(" / ", result.CandidateOverrides!.InfoBars.Single().DefaultSeparatorOverride!.Value);
            foreach (var entry in saved) {
                Assert.True(TextContentUtilities.AreEqual(entry.Content,
                    GetOverrideContent(result.CandidateOverrides!, entry.Target)));
                Assert.True(TextContentUtilities.AreEqual(entry.Effective,
                    GetText(result.CandidateEffectiveTemplate!, entry.Target).Content));
            }
        }

        GetOverrideContent(first.CandidateOverrides!, target).Segments.Clear();
        first.CandidateOverrides!.InfoBars.Single().Items.Clear();
        first.CandidateOverrides.InfoBars.Single().Leaves.Clear();
        first.CandidateOverrides.InfoBars.Clear();
        foreach (var entry in saved) {
            Assert.True(TextContentUtilities.AreEqual(entry.Effective,
                GetText(first.CandidateEffectiveTemplate!, entry.Target).Content));
        }
        GetText(first.CandidateEffectiveTemplate!, target).Content.Segments.Clear();
        foreach (var result in new[] { second, consecutive }) {
            foreach (var entry in saved) {
                Assert.True(TextContentUtilities.AreEqual(entry.Content,
                    GetOverrideContent(result.CandidateOverrides!, entry.Target)));
                Assert.True(TextContentUtilities.AreEqual(entry.Effective,
                    GetText(result.CandidateEffectiveTemplate!, entry.Target).Content));
            }
        }
    }

    [Theory]
    [InlineData("font", "unchanged-after-change")]
    [InlineData("size", "unchanged-after-change")]
    [InlineData("color", "unchanged-after-change")]
    [InlineData("font", "duplicate-value")]
    [InlineData("size", "duplicate-value")]
    [InlineData("color", "duplicate-value")]
    [InlineData("font", "restore-original")]
    [InlineData("size", "restore-original")]
    [InlineData("color", "restore-original")]
    public void Changed_batches_keep_their_commit_when_followed_by_no_change_or_a_restore(
        string property, string sequence) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var target = ContentTarget(false);
        var lastTarget = sequence == "unchanged-after-change" ? ContentTarget(true) : target;
        var last = StyleCommand(property, lastTarget, original: sequence != "duplicate-value");
        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8,
            [StyleCommand(property, target), last]);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(9, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        var expected = GetText(CreateBuilder().Build(loaded.Template, current), target).Font;
        var actual = GetText(result.CandidateEffectiveTemplate!, target).Font;
        if (sequence == "restore-original") {
            Assert.Equal(expected.FontId, actual.FontId);
            Assert.Equal(expected.FontSizePt, actual.FontSizePt);
            Assert.Equal(expected.Color, actual.Color);
        } else {
            AssertStyleCommand(StyleCommand(property, target), actual);
        }
        AssertDetachedBatch(current, result.CandidateOverrides!);
        Assert.Equal(15m, current.InfoBars[0].Items.Single(item => item.ItemId == target.ItemId).FontSizePt);
    }

    [Theory]
    [InlineData("fixed", false)]
    [InlineData("fixed", true)]
    [InlineData("hidden", false)]
    [InlineData("hidden", true)]
    [InlineData("missing", false)]
    [InlineData("missing", true)]
    public void An_unavailable_later_capability_does_not_expose_an_earlier_candidate(string mode, bool laterIsLeaf) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var firstTarget = ContentTarget(!laterIsLeaf);
        var laterTarget = ContentTarget(laterIsLeaf);
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.SelectMany(capability => {
            if (capability.PropertyKey is not TypographyFontSizeKey
                || ToIdentity(capability.Target!) != laterTarget) {
                return new[] { capability };
            }
            return mode == "missing" ? [] : new[] { capability with {
                Mode = mode == "fixed" ? CapabilityMode.Fixed : CapabilityMode.Hidden,
            } };
        }));

        var result = CreateService().ApplyBatch(loaded.Template, current, capabilities, 8,
            [StyleCommand("size", firstTarget), StyleCommand("size", laterTarget)]);

        AssertFailedBatch(result);
        Assert.Equal(15m, current.InfoBars[0].Items.Single(item => item.ItemId == "lens-model").FontSizePt);
        Assert.Equal(19m, current.InfoBars[0].Leaves.Single(item => item.LeafId == "shoot-time").FontSizePt);
        Assert.Equal("Primary content", Assert.IsType<LiteralText>(GetOverrideContent(current, ContentTarget(false)).Segments[0]).Value);
        Assert.Equal("Caption content", Assert.IsType<LiteralText>(GetOverrideContent(current, ContentTarget(true)).Segments[0]).Value);
    }

    [Theory]
    [InlineData("font", false)]
    [InlineData("size", false)]
    [InlineData("color", false)]
    [InlineData("font", true)]
    [InlineData("size", true)]
    [InlineData("color", true)]
    public void Revision_overflow_is_checked_only_after_a_change_and_before_later_command_validation(
        string property, bool changed) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var target = ContentTarget(false);
        var first = StyleCommand(property, target, original: !changed);
        var last = changed ? InvalidStyleCommand(property, ContentTarget(true))
            : StyleCommand(property, ContentTarget(true), original: true);

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities,
            long.MaxValue, [first, last]);

        if (changed) {
            AssertFailedBatch(result);
            Assert.Equal(new OverflowException().Message, result.Error);
        } else {
            Assert.Equal(PropertyEditStatus.NoChange, result.Status);
            Assert.Null(result.CandidateOverrides);
            Assert.Null(result.CandidateEffectiveTemplate);
            Assert.Null(result.Revision);
            Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        }
        Assert.Equal(15m, current.InfoBars[0].Items.Single(item => item.ItemId == "lens-model").FontSizePt);
        Assert.Equal("Primary content", Assert.IsType<LiteralText>(GetOverrideContent(current, target).Segments[0]).Value);
    }

    [Theory]
    [InlineData("font")]
    [InlineData("size")]
    [InlineData("color")]
    public void The_first_changed_candidates_build_error_precedes_a_later_invalid_command(string property) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        loaded.Template.InfoBars.Add(loaded.Template.InfoBars[0]);

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8,
            [StyleCommand(property, ContentTarget(false)), InvalidStyleCommand(property, ContentTarget(true))]);

        AssertFailedBatch(result);
        Assert.StartsWith("Template definition is invalid:", result.Error);
        Assert.Equal(15m, current.InfoBars[0].Items.Single(item => item.ItemId == "lens-model").FontSizePt);
        Assert.Equal("Primary content", Assert.IsType<LiteralText>(GetOverrideContent(current, ContentTarget(false)).Segments[0]).Value);
    }

    [Theory]
    [InlineData("bar")]
    [InlineData("item")]
    [InlineData("leaf")]
    public void Duplicate_runtime_identities_are_rejected_before_exposing_a_batch_candidate(string duplicate) {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        AddDuplicate(current, duplicate);
        var target = ContentTarget(duplicate == "leaf");

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8,
            [StyleCommand("size", target), StyleCommand("size", ContentTarget(duplicate != "leaf"))]);

        AssertFailedBatch(result);
        Assert.Contains("duplicate", result.Error!, StringComparison.Ordinal);
        Assert.Equal(duplicate == "bar" ? 2 : 1, current.InfoBars.Count);
        Assert.Equal(duplicate == "item" ? 3 : 2, current.InfoBars[0].Items.Count);
        Assert.Equal(duplicate == "leaf" ? 3 : 2, current.InfoBars[0].Leaves.Count);
    }

    [Theory]
    [InlineData("bar", false)]
    [InlineData("bar", true)]
    [InlineData("item", false)]
    [InlineData("item", true)]
    [InlineData("leaf", false)]
    [InlineData("leaf", true)]
    public void The_initial_clone_error_precedes_duplicate_identity_detection(string duplicate, bool unsupportedSegment) {
        var loaded = LoadClassic();
        var malformed = new TextContent {
            Segments = unsupportedSegment ? [new UnsupportedBatchTextSegment()] : null!,
        };
        var current = CreateMixedOverrides();
        current.InfoBars[0].Items.Add(new InfoBarItemRuntimeOverride {
            ItemId = "malformed-content", ContentOverride = malformed,
        });
        AddDuplicate(current, duplicate);
        var target = ContentTarget(duplicate == "leaf");
        var commands = new[] { StyleCommand("size", target), InvalidStyleCommand("size", ContentTarget(duplicate != "leaf")) };

        if (unsupportedSegment) {
            var exception = Assert.Throws<NotSupportedException>(() => CreateService().ApplyBatch(
                loaded.Template, current, loaded.Capabilities, 8, commands));
            Assert.Equal("Text segment type 'UnsupportedBatchTextSegment' is not supported.", exception.Message);
        } else {
            var exception = Assert.Throws<ArgumentException>(() => CreateService().ApplyBatch(
                loaded.Template, current, loaded.Capabilities, 8, commands));
            Assert.Equal("content", exception.ParamName);
            Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        }
        Assert.Same(malformed, current.InfoBars[0].Items.Single(item => item.ItemId == "malformed-content").ContentOverride);
    }

    [Fact]
    public void Source_changes_during_batch_enumeration_cannot_change_an_already_isolated_candidate() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var target = ContentTarget(false);
        var commands = new ReenumeratedCommands(
            [StyleCommand("size", target), StyleCommand("size", ContentTarget(true))], () => {
                GetOverrideContent(current, target).Segments.Clear();
                current.InfoBars.Clear();
            });

        var result = CreateService().ApplyBatch(loaded.Template, current, loaded.Capabilities, 8, commands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(9, result.Revision);
        Assert.Empty(current.InfoBars);
        Assert.Equal("Primary content", Assert.IsType<LiteralText>(GetOverrideContent(result.CandidateOverrides!, target).Segments[0]).Value);
        Assert.Equal(17m, GetText(result.CandidateEffectiveTemplate!, target).Font.FontSizePt);
        Assert.Equal(17m, GetText(result.CandidateEffectiveTemplate!, ContentTarget(true)).Font.FontSizePt);
    }

    [Fact]
    public void A_no_change_command_does_not_replace_the_source_used_by_the_next_initial_clone() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var commands = new ReenumeratedCommands(
            [StyleCommand("size", ContentTarget(false), original: true), StyleCommand("size", ContentTarget(true))], () => {
                current.InfoBars[0].Items.Add(new InfoBarItemRuntimeOverride {
                    ItemId = "malformed-content", ContentOverride = new TextContent { Segments = null! },
                });
            });

        var exception = Assert.Throws<ArgumentException>(() => CreateService().ApplyBatch(
            loaded.Template, current, loaded.Capabilities, 8, commands));

        Assert.Equal("content", exception.ParamName);
        Assert.StartsWith("TextContent segments cannot be null.", exception.Message);
        Assert.Equal(19m, current.InfoBars[0].Leaves.Single(item => item.LeafId == "shoot-time").FontSizePt);
    }

    [Fact]
    public void Commands_changed_between_enumerations_keep_the_existing_non_style_dispatch_behavior() {
        var loaded = LoadClassic();
        var current = CreateMixedOverrides();
        var frameKey = new FrameColorKey(CanvasSide.Top);
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Append(new ResolvedCapability {
            PropertyKey = frameKey, Mode = CapabilityMode.Editable, Editable = true,
            Target = new WatermarkCapabilityTarget { Kind = CapabilityTargetKind.FrameSide, Side = CanvasSide.Top },
        }));
        var commands = new[] { StyleCommand("size", ContentTarget(false)), StyleCommand("size", ContentTarget(true)) };
        var changingCommands = new ReenumeratedCommands(commands,
            () => commands[1] = new PropertyEditCommand(frameKey, new ColorValue(Red)));

        var result = CreateService().ApplyBatch(loaded.Template, current, capabilities, 8, changingCommands);

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.IsType<TypographyFontSizeKey>(result.PropertyKey);
        Assert.Equal(9, result.Revision);
        Assert.Equal(Red, result.CandidateOverrides!.Frame!.Top!.Color);
        Assert.Equal(17m, GetText(result.CandidateEffectiveTemplate!, ContentTarget(false)).Font.FontSizePt);
        Assert.Equal(19m, GetText(result.CandidateEffectiveTemplate!, ContentTarget(true)).Font.FontSizePt);
        Assert.Equal(Blue, current.Frame!.Top!.Color);
    }

    private static WatermarkPropertyTarget ContentTarget(bool isLeaf) => isLeaf
        ? new("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shoot-time")
        : new("bottom-info", "lens-model");

    private static PropertyEditCommand StyleCommand(string property, WatermarkPropertyTarget target, bool original = false) => property switch {
        "font" => new(new TypographyFontKey(), new FontIdValue(original
            ? target.IsCombinationLeaf ? "font.oxanium.regular" : "font.montserrat.regular"
            : "font.eb-garamond.regular"), target),
        "size" => new(new TypographyFontSizeKey(), new FontSizePtValue(original
            ? target.IsCombinationLeaf ? 19m : 15m : 17m), target),
        _ => new(new TextColorKey(), new ColorValue(original
            ? target.IsCombinationLeaf ? Blue : Red : new ArgbColor(255, 70, 110, 150)), target),
    };

    private static PropertyEditCommand InvalidStyleCommand(string property, WatermarkPropertyTarget target) => property switch {
        "font" => new(new TypographyFontKey(), new FontIdValue("missing-font"), target),
        "size" => new(new TypographyFontSizeKey(), new FontSizePtValue(-1m), target),
        _ => new(new TextColorKey(), new ColorValue(new ArgbColor(0, 1, 2, 3)), target),
    };

    private static void AssertStyleCommand(PropertyEditCommand command, FontSpec font) {
        switch (command.Value) {
            case FontIdValue value:
                Assert.Equal(value.FontId, font.FontId);
                break;
            case FontSizePtValue value:
                Assert.Equal(value.FontSizePt, font.FontSizePt);
                break;
            case ColorValue value:
                Assert.Equal(value.Color, font.Color);
                break;
        }
    }

    private static TextContent GetOverrideContent(RuntimeTemplateOverrides snapshot, WatermarkPropertyTarget target) {
        var bar = snapshot.InfoBars.Single(item => item.InfoBarId == target.InfoBarId);
        return Assert.IsType<TextContent>(target.IsCombinationLeaf
            ? bar.Leaves.Single(item => item.CombinationItemId == target.CombinationItemId && item.LeafId == target.LeafId).ContentOverride
            : bar.Items.Single(item => item.ItemId == target.ItemId).ContentOverride);
    }

    private static void AssertDetachedBatch(RuntimeTemplateOverrides source, RuntimeTemplateOverrides result) {
        Assert.NotSame(source, result);
        Assert.NotSame(source.InfoBars, result.InfoBars);
        Assert.NotSame(source.Logos, result.Logos);
        Assert.NotSame(source.Frame, result.Frame);
        Assert.NotSame(source.Frame!.Top, result.Frame!.Top);
        var sourceBar = Assert.Single(source.InfoBars);
        var resultBar = Assert.Single(result.InfoBars);
        Assert.NotSame(sourceBar, resultBar);
        Assert.NotSame(sourceBar.Items, resultBar.Items);
        Assert.NotSame(sourceBar.Leaves, resultBar.Leaves);
        Assert.NotSame(sourceBar.DefaultSeparatorOverride, resultBar.DefaultSeparatorOverride);
        foreach (var target in new[] { ContentTarget(false), ContentTarget(true) }) {
            var original = GetOverrideContent(source, target);
            var snapshot = GetOverrideContent(result, target);
            Assert.NotSame(original, snapshot);
            Assert.NotSame(original.Segments, snapshot.Segments);
            Assert.NotSame(original.Segments[0], snapshot.Segments[0]);
        }
    }

    private static void AssertFailedBatch(PropertyEditResult result) {
        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    private static void AddDuplicate(RuntimeTemplateOverrides current, string duplicate) {
        switch (duplicate) {
            case "bar":
                current.InfoBars.Add(current.InfoBars[0]);
                break;
            case "item":
                current.InfoBars[0].Items.Add(current.InfoBars[0].Items.Single(item => item.ItemId == "lens-model"));
                break;
            case "leaf":
                current.InfoBars[0].Leaves.Add(current.InfoBars[0].Leaves.Single(item => item.LeafId == "shoot-time"));
                break;
        }
    }

    private sealed class UnsupportedBatchTextSegment : TextSegment { }

    private sealed class ReenumeratedCommands(PropertyEditCommand[] commands, Action beforeSecondCommand)
        : IReadOnlyList<PropertyEditCommand> {
        private int _enumerations;

        public int Count => commands.Length;

        public PropertyEditCommand this[int index] => commands[index];

        public IEnumerator<PropertyEditCommand> GetEnumerator() {
            var enumeration = ++_enumerations;
            for (var index = 0; index < commands.Length; index++) {
                if (enumeration == 2 && index == 1) {
                    beforeSecondCommand();
                }
                yield return commands[index];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static RuntimeTemplateOverrides CreateMixedOverrides() {
        return new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Blue },
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " / "),
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model", FontId = "font.montserrat.regular", FontSizePt = 15m,
                        Bold = true, Italic = true, Color = Red,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "Primary content" }] },
                        ContentMode = ContentMode.Custom,
                        SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "camera-model", FontId = "font.oxanium.bold", FontSizePt = 16m,
                        Bold = false, Italic = false, Color = Blue,
                    },
                ],
                Leaves = [
                    new InfoBarLeafRuntimeOverride {
                        CombinationItemId = "shooting-metadata", LeafId = "shooting-params",
                        FontId = "font.montserrat.bold", FontSizePt = 18m, Bold = false, Italic = true,
                        Color = Red,
                        SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " + "),
                    },
                    new InfoBarLeafRuntimeOverride {
                        CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
                        FontId = "font.oxanium.regular", FontSizePt = 19m, Bold = true, Italic = false,
                        Color = Blue,
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "Caption content" }] },
                        ContentMode = ContentMode.Custom,
                    },
                ],
            }],
        };
    }

    private static string Layout(EffectiveInfoBarItem item) =>
        $"{item.Id}:{item.Order}:{item.Row}:{item.RowSpan}:{item.Column}:{item.IsActive}";

    private static (FontSpec Font, TextContent Content) GetText(EffectiveTemplate effective, WatermarkPropertyTarget target) {
        var infoBar = effective.InfoBars.Single(item => item.Id == target.InfoBarId);
        if (target.IsCombinationLeaf) {
            var leaf = infoBar.Items.OfType<EffectiveCombinationInfoBarItem>()
                .Single(item => item.Id == target.CombinationItemId).Items.Single(item => item.Id == target.LeafId);
            return (leaf.Font, leaf.Content);
        }

        var text = infoBar.Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == target.ItemId);
        return (text.Font, text.Content);
    }

    private static WatermarkPropertyTarget[] TextTargets(ResolvedCapabilitySet capabilities) =>
        capabilities.Where(capability => capability.PropertyKey is TypographyFontKey)
            .Select(capability => ToIdentity(capability.Target!)).ToArray();

    private static WatermarkPropertyTarget ToIdentity(WatermarkCapabilityTarget target) =>
        new(target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);

    private static EffectiveTemplateBuilder CreateBuilder() => new(new WatermarkTemplateValidator());

    private static WatermarkPropertyEditService CreateService() => new(
        new WatermarkOverrideReducer(), CreateBuilder(),
        new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

    private static TemplateLoadResult LoadClassic() => new TemplateLoader(
        new TemplateJsonSerializer(), new WatermarkTemplateValidator()).LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
}
