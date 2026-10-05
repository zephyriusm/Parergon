using Watermark.App.Models.Logos;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Templates;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class EffectiveTemplateBuilderTests
{
    private readonly WatermarkTemplateValidator _validator = new();

    [Fact]
    public void Build_uses_template_v5_logical_values_when_no_runtime_override_exists()
    {
        var definition = CreateDefinition();

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition);
        var text = Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars.Single().Items[0]);
        var logo = Assert.IsType<EffectiveLogoInfoBarItem>(effective.InfoBars.Single().Items[1]);

        Assert.Equal(80m, effective.Frame.Right.Percent);
        Assert.Equal(12m, text.Font.FontSizePt);
        Assert.Equal("font.pingfang-sc.regular", text.Font.FontId);
        Assert.Equal(30m, logo.LogoHeightLogical);
        Assert.Equal("brand.nikon", logo.AssetId);
        Assert.Equal(LogoSource.Auto, logo.ConfiguredSource);
        Assert.True(logo.IsActive);
        Assert.Equal(4m, effective.InfoBars.Single().ItemGapLogical);
        Assert.Equal(3m, effective.InfoBars.Single().RowGapLogical);
        Assert.Same(definition, effective.Definition);
    }

    [Fact]
    public void Build_content_size_overrides_win_without_mutating_definition()
    {
        var definition = CreateDefinition();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [
                        new InfoBarItemRuntimeOverride { ItemId = "caption", FontSizePt = 10m },
                        new InfoBarItemRuntimeOverride { ItemId = "brand", LogoHeightLogical = 48m },
                    ],
                },
            ],
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition, overrides);
        var text = Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars.Single().Items[0]);
        var logo = Assert.IsType<EffectiveLogoInfoBarItem>(effective.InfoBars.Single().Items[1]);

        Assert.Equal(10m, text.Font.FontSizePt);
        Assert.Equal(48m, logo.LogoHeightLogical);
        Assert.Equal(12m, ((TextInfoBarItem)definition.InfoBars[0].Items[0]).Font.FontSizePt);
        Assert.Equal(30m, ((LogoInfoBarItem)definition.InfoBars[0].Items[1]).LogoHeightLogical);
    }

    [Fact]
    public void Build_applies_a_typed_logo_source_atomically()
    {
        var definition = CreateDefinition();
        var sourceOverride = new LogoSourceRuntimeOverride {
            Slot = LogoSlot.Logo1,
            InfoBarId = "camera-sidebar",
            ItemId = "brand",
            Source = LogoSource.None,
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides { Logos = [sourceOverride] });
        var logo = Assert.IsType<EffectiveLogoInfoBarItem>(
            effective.InfoBars.Single().Items.Single(item => item.Id == "brand"));

        Assert.False(logo.IsActive);
        Assert.Null(logo.AssetId);
        Assert.Null(logo.RuntimeAssetId);
        Assert.Equal(LogoSource.None, logo.ConfiguredSource);

        var registered = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                Logos = [new LogoSourceRuntimeOverride {
                    Slot = LogoSlot.Logo1,
                    InfoBarId = "camera-sidebar",
                    ItemId = "brand",
                    Source = LogoSource.Registered("brand.sony-alpha"),
                }],
            });
        var registeredLogo = Assert.IsType<EffectiveLogoInfoBarItem>(
            registered.InfoBars.Single().Items.Single(item => item.Id == "brand"));

        Assert.True(registeredLogo.IsActive);
        Assert.Equal("brand.sony-alpha", registeredLogo.AssetId);
        Assert.Equal(LogoSource.Registered("brand.sony-alpha"), registeredLogo.ConfiguredSource);
    }

    [Fact]
    public void Build_keeps_auto_configured_until_managed_resolution()
    {
        var definition = CreateDefinition();
        var effective = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                Logos = [new LogoSourceRuntimeOverride {
                    Slot = LogoSlot.Logo1,
                    InfoBarId = "camera-sidebar",
                    ItemId = "brand",
                    Source = LogoSource.Auto,
                }],
            });
        var logo = Assert.IsType<EffectiveLogoInfoBarItem>(
            effective.InfoBars.Single().Items.Single(item => item.Id == "brand"));

        Assert.True(logo.IsActive);
        Assert.Null(logo.AssetId);
        Assert.Equal(LogoSource.Auto, logo.ConfiguredSource);
    }

    [Fact]
    public void Build_applies_optional_logo_activity_and_asset_id_at_runtime()
    {
        var definition = CreateDefinition();
        definition.InfoBars[0].Items.Add(new LogoInfoBarItem {
            Id = "partner",
            Order = 2,
            Row = 0,
            RowSpan = 1,
            Column = InfoBarColumn.Left,
            Optional = true,
            Active = false,
            LogoHeightLogical = 20m,
        });
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [
                        new InfoBarItemRuntimeOverride {
                            ItemId = "partner",
                            Active = true,
                            AssetId = "brand.sony-alpha",
                        },
                    ],
                },
            ],
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition, overrides);
        var partner = Assert.IsType<EffectiveLogoInfoBarItem>(
            effective.InfoBars.Single().Items.Single(item => item.Id == "partner"));

        Assert.True(partner.IsActive);
        Assert.Null(partner.AssetId);
        Assert.Equal("brand.sony-alpha", partner.RuntimeAssetId);
        Assert.Equal(LogoSource.Registered("brand.sony-alpha"), partner.ConfiguredSource);
        Assert.Equal(20m, partner.LogoHeightLogical);
        Assert.Null(((LogoInfoBarItem)definition.InfoBars[0].Items[2]).AssetId);
        Assert.False(((LogoInfoBarItem)definition.InfoBars[0].Items[2]).Active);
    }

    [Fact]
    public void Legacy_logo_identities_use_stable_auto_and_none_defaults_without_layout_order() {
        var definition = CreateDefinition();
        definition.InfoBars[0].Items.Add(new LogoInfoBarItem {
            Id = "partner", Order = 2, Row = 0, Column = InfoBarColumn.Left,
            Optional = true, Active = true, AssetId = "brand.sony-alpha", LogoHeightLogical = 20m,
        });
        definition.InfoBars[0].Items.Reverse();

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition);
        var logos = effective.InfoBars.Single().Items.OfType<EffectiveLogoInfoBarItem>().ToArray();
        Assert.Equal(LogoSource.Auto, logos.Single(item => item.Id == "brand").ConfiguredSource);
        var secondary = logos.Single(item => item.Id == "partner");
        Assert.Equal(LogoSource.None, secondary.ConfiguredSource);
        Assert.False(secondary.IsActive);
    }

    [Fact]
    public void Legacy_secondary_activation_keeps_the_template_asset_without_a_runtime_asset() {
        var definition = CreateDefinition();
        definition.InfoBars[0].Items.Add(new LogoInfoBarItem {
            Id = "partner", Order = 2, Row = 0, Column = InfoBarColumn.Left,
            Optional = true, Active = false, AssetId = "brand.sony-alpha", LogoHeightLogical = 20m,
        });
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "camera-sidebar",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "partner", Active = true }],
            }],
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition, overrides);
        var secondary = effective.InfoBars.Single().Items.OfType<EffectiveLogoInfoBarItem>()
            .Single(item => item.Id == "partner");

        Assert.True(secondary.IsActive);
        Assert.Equal(LogoSource.Registered("brand.sony-alpha"), secondary.ConfiguredSource);
        Assert.Null(secondary.RuntimeAssetId);
    }

    [Fact]
    public void Build_rejects_enabling_an_optional_logo_without_an_asset_id()
    {
        var definition = CreateDefinition();
        definition.InfoBars[0].Items.Add(new LogoInfoBarItem {
            Id = "partner",
            Order = 2,
            Row = 0,
            RowSpan = 1,
            Column = InfoBarColumn.Left,
            Optional = true,
            Active = false,
            LogoHeightLogical = 20m,
        });
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "partner", Active = true }],
                },
            ],
        };

        var exception = Assert.Throws<ArgumentException>(
            () => new EffectiveTemplateBuilder(_validator).Build(definition, overrides));

        Assert.Contains("requires an assetId", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_rejects_activity_override_for_a_required_item()
    {
        var definition = CreateDefinition();
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "brand", Active = false }],
                },
            ],
        };

        Assert.Throws<ArgumentException>(() => new EffectiveTemplateBuilder(_validator).Build(definition, overrides));
    }

    [Fact]
    public void Build_rejects_wrong_content_override_kind_and_unknown_item()
    {
        var definition = CreateDefinition();
        var wrongKind = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "caption", LogoHeightLogical = 10m }],
                },
            ],
        };
        var unknownItem = new RuntimeTemplateOverrides {
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "missing", FontSizePt = 10m }],
                },
            ],
        };

        Assert.Throws<ArgumentException>(() => new EffectiveTemplateBuilder(_validator).Build(definition, wrongKind));
        Assert.Throws<ArgumentException>(() => new EffectiveTemplateBuilder(_validator).Build(definition, unknownItem));
    }

    [Fact]
    public void Build_runtime_frame_percent_override_changes_only_placement_thickness()
    {
        var definition = CreateDefinition();
        var overrides = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Right = new FrameSideRuntimeOverride { Percent = 65m },
            },
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition, overrides);

        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Right.Type);
        Assert.Equal("camera-sidebar", effective.Frame.Right.InfoBarId);
        Assert.Equal(65m, effective.Frame.Right.Percent);
        Assert.Equal(80m, definition.Frame.Right.Percent);
    }

    [Fact]
    public void Build_applies_logical_info_bar_size_after_position_projection()
    {
        var definition = CreateDefinition();
        var effective = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                InfoBarPosition = new InfoBarPositionRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Side = CanvasSide.Left,
                },
                InfoBarSize = new InfoBarSizeRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Percent = 15m,
                },
            });

        Assert.Equal(FrameSideType.None, effective.Frame.Right.Type);
        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Left.Type);
        Assert.Equal("camera-sidebar", effective.Frame.Left.InfoBarId);
        Assert.Equal(15m, effective.Frame.Left.Percent);
        Assert.Equal(80m, effective.Frame.Left.TemplatePercent);
        Assert.Equal(80m, definition.Frame.Right.Percent);
    }

    [Fact]
    public void Build_applies_sidebar_size_to_all_border_sides_without_changing_the_info_bar()
    {
        var definition = CreateDefinition(infoBarPercent: 25m);
        var effective = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                SidebarWidth = new SidebarWidthRuntimeOverride {
                    Percent = 30m,
                },
            });

        Assert.Equal(30m, effective.Frame.Top.Percent);
        Assert.Equal(30m, effective.Frame.Bottom.Percent);
        Assert.Equal(0m, effective.Frame.Left.Percent);
        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Right.Type);
        Assert.Equal(25m, effective.Frame.Right.Percent);
        Assert.Equal(25m, effective.Frame.Right.TemplatePercent);
    }

    [Fact]
    public void Build_applies_info_bar_and_sidebar_sizes_independently()
    {
        var effective = new EffectiveTemplateBuilder(_validator).Build(
            CreateDefinition(infoBarPercent: 25m),
            new RuntimeTemplateOverrides {
                InfoBarSize = new InfoBarSizeRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Percent = 15m,
                },
                SidebarWidth = new SidebarWidthRuntimeOverride {
                    Percent = 25m,
                },
            });

        Assert.Equal(25m, effective.Frame.Top.Percent);
        Assert.Equal(15m, effective.Frame.Right.Percent);
    }

    [Fact]
    public void Build_position_override_moves_the_info_bar_and_preserves_the_displaced_side()
    {
        var definition = CreateDefinition();
        var overrides = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "camera-sidebar",
                Side = CanvasSide.Left,
            },
        };

        var effective = new EffectiveTemplateBuilder(_validator).Build(definition, overrides);

        Assert.Equal(FrameSideType.None, effective.Frame.Right.Type);
        Assert.Equal(0m, effective.Frame.Right.Percent);
        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Left.Type);
        Assert.Equal("camera-sidebar", effective.Frame.Left.InfoBarId);
        Assert.Equal(80m, effective.Frame.Left.Percent);
        Assert.Equal(80m, effective.Frame.Left.TemplatePercent);
        Assert.Equal(FrameSideType.Border, effective.Frame.Bottom.Type);
        Assert.Same(definition, effective.Definition);
    }

    [Fact]
    public void Build_clearing_position_override_restores_the_definition_side()
    {
        var definition = CreateDefinition();
        var moved = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                InfoBarPosition = new InfoBarPositionRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Side = CanvasSide.Left,
                },
            });

        var restored = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides());

        Assert.Equal(FrameSideType.InfoBar, restored.Frame.Right.Type);
        Assert.Equal("camera-sidebar", restored.Frame.Right.InfoBarId);
        Assert.Equal(FrameSideType.None, restored.Frame.Left.Type);
        Assert.NotEqual(moved.Frame.Right.Type, restored.Frame.Right.Type);
    }

    [Fact]
    public void Build_position_override_preserves_content_overrides()
    {
        var definition = CreateDefinition();
        var effective = new EffectiveTemplateBuilder(_validator).Build(
            definition,
            new RuntimeTemplateOverrides {
                InfoBarPosition = new InfoBarPositionRuntimeOverride {
                    InfoBarId = "camera-sidebar",
                    Side = CanvasSide.Top,
                },
                InfoBars = [
                    new InfoBarRuntimeOverride {
                        InfoBarId = "camera-sidebar",
                        Items = [
                            new InfoBarItemRuntimeOverride {
                                ItemId = "caption",
                                FontSizePt = 10m,
                            },
                        ],
                    },
                ],
            });

        var text = Assert.IsType<EffectiveTextInfoBarItem>(effective.InfoBars.Single().Items[0]);
        Assert.Equal(10m, text.Font.FontSizePt);
        Assert.Equal(FrameSideType.InfoBar, effective.Frame.Top.Type);
        Assert.Equal(FrameSideType.Border, effective.Frame.Right.Type);
    }

    private static WatermarkTemplate CreateDefinition(decimal infoBarPercent = 80m)
    {
        return new WatermarkTemplate {
            FormatVersion = TemplateJsonSerializer.CurrentFormatVersion,
            Id = "sidebar-test",
            Name = "Sidebar Test",
            Canvas = new CanvasDefinition {
                CoordinateSystem = CoordinateSystem.Percent,
                VisualReference = VisualReference.LongEdge,
            },
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.Border, Percent = 2m, Color = White },
                Right = new FrameSideSpec {
                    Type = FrameSideType.InfoBar,
                    Percent = infoBarPercent,
                    InfoBarId = "camera-sidebar",
                },
                Bottom = new FrameSideSpec { Type = FrameSideType.Border, Percent = 2m, Color = White },
                Left = new FrameSideSpec { Type = FrameSideType.None },
            },
            InfoBars = [
                new InfoBar {
                    Id = "camera-sidebar",
                    ItemGapLogical = 4m,
                    RowGapLogical = 3m,
                    Items = [
                        new TextInfoBarItem {
                            Id = "caption",
                            Order = 0,
                            Row = 0,
                            RowSpan = 1,
                            Column = InfoBarColumn.Left,
                            Content = new TextContent {
                                Segments = [new LiteralText { Value = "Caption" }],
                            },
                            Font = new FontSpec {
                                FontId = "font.pingfang-sc.regular",
                                FontSizePt = 12m,
                            },
                        },
                        new LogoInfoBarItem {
                            Id = "brand",
                            Order = 1,
                            Row = 0,
                            RowSpan = 1,
                            Column = InfoBarColumn.Left,
                            AssetId = "brand.nikon",
                            LogoHeightLogical = 30m,
                        },
                    ],
                },
            ],
            Overlays = [],
        };
    }

    private static readonly ArgbColor White = new(255, 255, 255, 255);
}
