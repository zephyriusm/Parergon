using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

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

    [Theory]
    [InlineData("info-bars")]
    [InlineData("items")]
    [InlineData("leaves")]
    [InlineData("logos")]
    public void Duplicate_identities_match_payload_occurrences_without_relying_on_order(string layer) {
        var first = WithEntries(layer, ("duplicate", 1), ("duplicate", 2), ("duplicate", 1), ("unique", 3));
        var reordered = WithEntries(layer, ("unique", 3), ("duplicate", 1), ("duplicate", 1), ("duplicate", 2));
        var changedOccurrence = WithEntries(layer, ("duplicate", 1), ("duplicate", 2), ("duplicate", 2), ("unique", 3));
        var fewerOccurrences = WithEntries(layer, ("duplicate", 1), ("duplicate", 2), ("unique", 3));

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, reordered));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(reordered, first));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, changedOccurrence));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(changedOccurrence, first));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, fewerOccurrences));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(fewerOccurrences, first));
    }

    [Theory]
    [InlineData("info-bars")]
    [InlineData("items")]
    [InlineData("leaves")]
    [InlineData("logos")]
    public void Null_identities_are_grouped_and_non_null_identities_remain_case_sensitive(string layer) {
        var first = WithEntries(layer, (null, 1), ("case", 2));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, WithEntries(layer, ("case", 2), (null, 1))));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, WithEntries(layer, (null, 1), ("CASE", 2))));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, WithEntries(layer, ("", 1), ("case", 2))));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(
            WithEntries(layer, (null, 1), (null, 2)),
            WithEntries(layer, (null, 2), (null, 1))));
    }

    [Theory]
    [InlineData("info-bars")]
    [InlineData("items")]
    [InlineData("leaves")]
    [InlineData("logos")]
    public void A_single_identity_still_compares_its_payload_and_duplicate_count(string layer) {
        var first = WithEntries(layer, ("target", 1));
        var duplicates = WithEntries(layer, ("target", 1), ("target", 1));

        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, WithEntries(layer, ("target", 2))));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, WithEntries(layer, ("other", 1))));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, duplicates));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(duplicates, first));
    }

    [Fact]
    public void Null_entries_empty_payloads_and_null_root_collections_are_filtered() {
        var first = WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", FontSizePt = 12m });
        var filtered = new RuntimeTemplateOverrides {
            InfoBars = [
                null!,
                new InfoBarRuntimeOverride { InfoBarId = "empty" },
                new InfoBarRuntimeOverride {
                    InfoBarId = "bar",
                    Items = [
                        null!,
                        new InfoBarItemRuntimeOverride { ItemId = "empty" },
                        new InfoBarItemRuntimeOverride { ItemId = "text", FontSizePt = 12m },
                    ],
                    Leaves = [null!, new InfoBarLeafRuntimeOverride { CombinationItemId = "group", LeafId = "empty" }],
                },
            ],
            Logos = [null!],
        };

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, filtered));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(
            new RuntimeTemplateOverrides { InfoBars = null!, Logos = null! },
            new RuntimeTemplateOverrides()));
    }

    [Theory]
    [InlineData("items")]
    [InlineData("leaves")]
    public void Malformed_child_collections_keep_payload_filter_exception_and_scalar_short_circuits(string collection) {
        var malformed = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                Items = collection == "items" ? null! : [],
                Leaves = collection == "leaves" ? null! : [],
            }],
        };

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(malformed, malformed));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(
            malformed, new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.White }));
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() =>
            RuntimeTemplateOverridesComparer.AreEqual(malformed, new RuntimeTemplateOverrides())).ParamName);
        Assert.Equal("source", Assert.Throws<ArgumentNullException>(() =>
            RuntimeTemplateOverridesComparer.AreEqual(new RuntimeTemplateOverrides(), malformed)).ParamName);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Explicit_separator_payload_allows_null_child_collections_to_compare_as_empty(bool nullItems, bool nullLeaves) {
        var first = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                Items = nullItems ? null! : [],
                Leaves = nullLeaves ? null! : [],
            }],
        };
        var emptyChildren = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
            }],
        };

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first, emptyChildren));
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(emptyChildren, first));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            }],
        }));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void Matching_identity_compares_sources_before_rejecting_a_different_duplicate_count(int leftCount, int rightCount) {
        var first = new RuntimeTemplateOverrides {
            Logos = Enumerable.Range(0, leftCount).Select(_ => CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo1)).ToList(),
        };
        var second = new RuntimeTemplateOverrides {
            Logos = Enumerable.Range(0, rightCount).Select(_ => CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo1)).ToList(),
        };

        Assert.Equal("Logo source equality was evaluated.", Assert.Throws<InvalidOperationException>(() =>
            RuntimeTemplateOverridesComparer.AreEqual(first, second)).Message);
    }

    [Fact]
    public void Scalar_group_count_and_missing_identity_short_circuits_do_not_compare_logo_sources() {
        var first = new RuntimeTemplateOverrides { Logos = [CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo1)] };
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.White,
            Logos = [CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo1)],
        }));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, new RuntimeTemplateOverrides {
            Logos = [CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo1), CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo2)],
        }));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first, new RuntimeTemplateOverrides {
            Logos = [CreateLogo(new ThrowingLogoSource(), LogoSlot.Logo2)],
        }));
    }

    [Fact]
    public void Malformed_text_segments_keep_reference_identity_and_return_false_for_distinct_contents() {
        var content = new TextContent { Segments = null! };
        var first = WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = content });

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first,
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = content })));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first,
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = new TextContent { Segments = null! } })));
    }

    [Fact]
    public void Unsupported_text_segments_remain_unequal_unless_the_content_reference_is_shared() {
        var content = new TextContent { Segments = [new UnsupportedTextSegment()] };
        var first = WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = content });

        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(first,
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = content })));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(first,
            WithItem(new InfoBarItemRuntimeOverride { ItemId = "text", ContentOverride = new TextContent { Segments = [new UnsupportedTextSegment()] } })));
    }

    private static RuntimeTemplateOverrides WithEntries(string layer, params (string? Identity, int Payload)[] entries) {
        return layer switch {
            "info-bars" => new RuntimeTemplateOverrides {
                InfoBars = entries.Select(entry => new InfoBarRuntimeOverride {
                    InfoBarId = entry.Identity!,
                    DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, entry.Payload.ToString()),
                }).ToList(),
            },
            "items" => new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bar",
                    Items = entries.Select(entry => new InfoBarItemRuntimeOverride {
                        ItemId = entry.Identity!, FontSizePt = entry.Payload,
                    }).ToList(),
                }],
            },
            "leaves" => new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bar",
                    Leaves = entries.Select(entry => new InfoBarLeafRuntimeOverride {
                        CombinationItemId = "group", LeafId = entry.Identity!, FontSizePt = entry.Payload,
                    }).ToList(),
                }],
            },
            "logos" => new RuntimeTemplateOverrides {
                Logos = entries.Select(entry => new LogoSourceRuntimeOverride {
                    Slot = LogoSlot.Logo1,
                    InfoBarId = "bar",
                    ItemId = entry.Identity!,
                    Source = LogoSource.Registered($"asset-{entry.Payload}"),
                }).ToList(),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(layer), layer, null),
        };
    }

    private sealed record ThrowingLogoSource : LogoSource {
        public bool Equals(ThrowingLogoSource? other) {
            throw new InvalidOperationException("Logo source equality was evaluated.");
        }

        public override int GetHashCode() => 0;
    }

    private sealed class UnsupportedTextSegment : TextSegment {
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
