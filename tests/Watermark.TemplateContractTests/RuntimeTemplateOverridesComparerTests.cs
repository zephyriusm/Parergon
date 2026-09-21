using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Services.WatermarkEditing;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class RuntimeTemplateOverridesComparerTests {
    [Fact]
    public void Empty_containers_have_no_configuration_payload() {
        var emptyContainers = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride(),
                Bottom = new FrameSideRuntimeOverride(),
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "text" }],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "combination",
                    LeafId = "leaf",
                }],
            }],
        };

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(null, emptyContainers));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(emptyContainers, new RuntimeTemplateOverrides()));
    }

    [Fact]
    public void Collection_order_is_ignored_but_stable_target_identities_are_not() {
        var first = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "bar-1",
                    Items = [
                        new InfoBarItemRuntimeOverride { ItemId = "text-1", FontSizePt = 20m },
                        new InfoBarItemRuntimeOverride { ItemId = "text-2", FontSizePt = 30m },
                    ],
                    Leaves = [
                        new InfoBarLeafRuntimeOverride { CombinationItemId = "group", LeafId = "leaf-1", FontSizePt = 10m },
                        new InfoBarLeafRuntimeOverride { CombinationItemId = "group", LeafId = "leaf-2", FontSizePt = 15m },
                    ],
                },
                new InfoBarRuntimeOverride {
                    InfoBarId = "bar-2",
                    DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                },
            ],
            Logos = [CreateLogo(LogoSource.Auto, LogoSlot.Logo1), CreateLogo(LogoSource.None, LogoSlot.Logo2)],
        };
        var reordered = RuntimeTemplateOverridesCloner.Clone(first);
        reordered.InfoBars[0].Items.Reverse();
        reordered.InfoBars[0].Leaves.Reverse();
        reordered.InfoBars.Reverse();
        reordered.Logos.Reverse();

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, reordered));
        reordered.InfoBars[1].Leaves[0] = new InfoBarLeafRuntimeOverride {
            CombinationItemId = "other-group",
            LeafId = "leaf-2",
            FontSizePt = 15m,
        };
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, reordered));
    }

    [Fact]
    public void Explicit_values_remain_distinct_from_inheritance() {
        var empty = new RuntimeTemplateOverrides();
        var payloads = new RuntimeTemplateOverrides[] {
            new() { InfoBarPosition = new InfoBarPositionRuntimeOverride { InfoBarId = "bar", Side = CanvasSide.Bottom } },
            new() { InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bar", Percent = 0m } },
            new() { SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 0m } },
            new() { BackgroundModeOverride = BackgroundMode.White },
            new() { BackgroundBlurOverride = NormalizedIntensity.FromPercent(0m) },
            new() { BackgroundShadowOverride = NormalizedIntensity.FromPercent(0m) },
            new() { Frame = new FrameRuntimeOverrides { Right = new FrameSideRuntimeOverride { Percent = 0m } } },
            new() { Frame = new FrameRuntimeOverrides { Left = new FrameSideRuntimeOverride { Color = new ArgbColor(0, 0, 0, 0) } } },
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", Active = false }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", FontId = "font" }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", FontSizePt = 12m }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", Color = new ArgbColor(255, 0, 0, 0) }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", LogoHeightLogical = 24m }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", AssetId = "logo" }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentMode = ContentMode.Standard }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = new TextContent() }),
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Inherit) }),
            new() { InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bar", DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Inherit) }] },
        };

        foreach (var payload in payloads) {
            Assert.False(RuntimeTemplateOverridesComparer.AreEqual(empty, payload));
            Assert.True(RuntimeTemplateOverridesComparer.AreEqual(payload, RuntimeTemplateOverridesCloner.Clone(payload)));
        }
    }

    [Fact]
    public void Logo_source_modes_asset_ids_and_targets_are_part_of_saved_configuration() {
        var sources = new[] { LogoSource.Auto, LogoSource.None, LogoSource.Registered("a"), LogoSource.Registered("b") };
        for (var first = 0; first < sources.Length; first++) {
            for (var second = 0; second < sources.Length; second++) {
                Assert.Equal(first == second, RuntimeTemplateOverridesComparer.AreEqual(
                    new RuntimeTemplateOverrides { Logos = [CreateLogo(sources[first], LogoSlot.Logo1)] },
                    new RuntimeTemplateOverrides { Logos = [CreateLogo(sources[second], LogoSlot.Logo1)] }));
            }
        }

        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(
            new RuntimeTemplateOverrides { Logos = [CreateLogo(LogoSource.Auto, LogoSlot.Logo1)] },
            new RuntimeTemplateOverrides { Logos = [CreateLogo(LogoSource.Auto, LogoSlot.Logo2)] }));
    }

    [Fact]
    public void Text_token_order_metadata_policy_and_separator_policy_are_preserved() {
        var first = WithItem(new InfoBarItemRuntimeOverride {
            ItemId = "text",
            ContentMode = ContentMode.Custom,
            ContentOverride = new TextContent {
                Separator = " / ",
                Segments = [
                    new MetadataField {
                        Priority = 2,
                        Source = "camera.model",
                        Prefix = "Camera ",
                        Suffix = "!",
                        DateFormat = "yyyy",
                        OnMissing = MissingMetadataBehavior.Fallback,
                        Fallback = "Unknown",
                    },
                    new LiteralText { Priority = 1, Value = "signature" },
                ],
            },
            SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
        });
        var second = RuntimeTemplateOverridesCloner.Clone(first);
        second.InfoBars[0].Items[0].ContentOverride!.Segments.Reverse();
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, second));

        second = RuntimeTemplateOverridesCloner.Clone(first);
        second.InfoBars[0].Items[0].ContentOverride!.Segments[0] = new MetadataField {
            Priority = 2,
            Source = "camera.model",
            Prefix = "Camera ",
            Suffix = "!",
            DateFormat = "yyyy",
            OnMissing = MissingMetadataBehavior.Hide,
            Fallback = "Unknown",
        };
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, second));

        var policies = new[] {
            new SeparatorOverride(SeparatorOverrideMode.Inherit),
            new SeparatorOverride(SeparatorOverrideMode.None),
            new SeparatorOverride(SeparatorOverrideMode.Explicit, ""),
            new SeparatorOverride(SeparatorOverrideMode.Explicit, " / "),
        };
        for (var left = 0; left < policies.Length; left++) {
            for (var right = 0; right < policies.Length; right++) {
                Assert.Equal(left == right, RuntimeTemplateOverridesComparer.AreEqual(
                    WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", SeparatorOverride = policies[left] }),
                    WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", SeparatorOverride = policies[right] })));
            }
        }
    }

    [Fact]
    public void Combination_leaf_payload_is_not_lost_in_equality_or_cloning() {
        var first = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "group",
                    LeafId = "leaf",
                    FontId = "font",
                    FontSizePt = 16m,
                    Color = new ArgbColor(255, 1, 2, 3),
                    ContentMode = ContentMode.Custom,
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Priority = 1, Value = "leaf" }],
                    },
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                }],
            }],
        };
        var second = RuntimeTemplateOverridesCloner.Clone(first);

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, second));
        second.InfoBars[0].Leaves[0].ContentOverride!.Segments.Clear();
        Assert.Single(first.InfoBars[0].Leaves[0].ContentOverride!.Segments);
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, second));
    }

    private static RuntimeTemplateOverrides WithItem(InfoBarItemRuntimeOverride item) {
        return new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bar", Items = [item] }],
        };
    }

    private static LogoSourceRuntimeOverride CreateLogo(LogoSource source, LogoSlot slot) {
        return new LogoSourceRuntimeOverride {
            Slot = slot,
            InfoBarId = "bar",
            ItemId = "logo",
            Source = source,
        };
    }
}
