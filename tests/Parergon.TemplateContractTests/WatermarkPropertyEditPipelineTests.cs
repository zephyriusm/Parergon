using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.Logos;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WatermarkPropertyEditPipelineTests
{
    private static readonly ArgbColor White = new(255, 255, 255, 255);
    private static readonly ArgbColor Blue = new(255, 20, 80, 220);
    private static readonly ArgbColor Red = new(255, 220, 40, 20);

    [Fact]
    public void Command_rejects_an_illegal_property_value_pair()
    {
        Assert.Throws<ArgumentException>(() => new PropertyEditCommand(
            new FrameColorKey(CanvasSide.Top),
            new PercentageValue(10m)));
    }

    [Fact]
    public void Reducer_creates_a_candidate_without_mutating_current_or_unrelated_overrides()
    {
        var current = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Red },
                Right = new FrameSideRuntimeOverride { Percent = 7m },
            },
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "brand", Active = true }],
                },
            ],
        };
        var command = new PropertyEditCommand(
            new FrameColorKey(CanvasSide.Top),
            new ColorValue(Blue));

        var result = new WatermarkOverrideReducer().Reduce(current, command);

        Assert.Equal(Red, current.Frame!.Top!.Color);
        Assert.Equal(7m, current.Frame.Right!.Percent);
        Assert.True(current.InfoBars[0].Items[0].Active);
        Assert.Equal(Blue, result.CandidateOverrides!.Frame!.Top!.Color);
        Assert.Equal(7m, result.CandidateOverrides.Frame.Right!.Percent);
        Assert.NotSame(current.Frame, result.CandidateOverrides.Frame);
        Assert.NotSame(current.InfoBars, result.CandidateOverrides.InfoBars);
        Assert.Equal(Red, current.Frame.Top.Color);
    }

    [Fact]
    public void Reducer_returns_no_change_for_the_same_value()
    {
        var current = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Blue },
            },
        };
        var command = new PropertyEditCommand(
            new FrameColorKey(CanvasSide.Top),
            new ColorValue(Blue));

        var result = new WatermarkOverrideReducer().Reduce(current, command);

        Assert.Equal(ReduceStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
    }

    [Fact]
    public void Reducer_moves_info_bar_position_without_losing_unrelated_overrides()
    {
        var current = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Red },
            },
            InfoBars = [
                new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [new InfoBarItemRuntimeOverride { ItemId = "primary-logo", Active = true }],
                },
            ],
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarPlacement,
            Side = CanvasSide.Bottom,
            InfoBarId = "bottom-info",
        };
        var command = new PropertyEditCommand(
            new InfoBarPositionKey(),
            new InfoBarPositionValue(CanvasSide.Left));

        var result = new WatermarkOverrideReducer().Reduce(current, command, target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Equal(CanvasSide.Left, result.CandidateOverrides!.InfoBarPosition!.Side);
        Assert.Equal("bottom-info", result.CandidateOverrides.InfoBarPosition.InfoBarId);
        Assert.Equal(Red, result.CandidateOverrides.Frame!.Top!.Color);
        Assert.True(result.CandidateOverrides.InfoBars[0].Items[0].Active);
        Assert.NotSame(current.InfoBars, result.CandidateOverrides.InfoBars);
        Assert.Null(current.InfoBarPosition);
    }

    [Fact]
    public void Reducer_removes_position_override_when_the_default_is_selected()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Left,
            },
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarPlacement,
            Side = CanvasSide.Bottom,
            InfoBarId = "bottom-info",
        };
        var command = new PropertyEditCommand(
            new InfoBarPositionKey(),
            new InfoBarPositionValue(CanvasSide.Bottom));

        var result = new WatermarkOverrideReducer().Reduce(current, command, target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Null(result.CandidateOverrides!.InfoBarPosition);
        Assert.Equal(CanvasSide.Left, current.InfoBarPosition!.Side);
    }

    [Fact]
    public void Reducer_returns_no_change_for_the_effective_position()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Left,
            },
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarPlacement,
            Side = CanvasSide.Bottom,
            InfoBarId = "bottom-info",
        };

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(
                new InfoBarPositionKey(),
                new InfoBarPositionValue(CanvasSide.Left)),
            target);

        Assert.Equal(ReduceStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
    }

    [Fact]
    public void Reducer_changes_logical_info_bar_size_without_losing_unrelated_overrides()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Left,
            },
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Red },
            },
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Auto,
            }],
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarPlacement,
            Side = CanvasSide.Bottom,
            InfoBarId = "bottom-info",
            DefaultPercent = 10m,
        };

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(new InfoBarSizeKey(), new PercentageValue(15m)),
            target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Equal("bottom-info", result.CandidateOverrides!.InfoBarSize!.InfoBarId);
        Assert.Equal(15m, result.CandidateOverrides.InfoBarSize.Percent);
        Assert.Equal(CanvasSide.Left, result.CandidateOverrides.InfoBarPosition!.Side);
        Assert.Equal(Red, result.CandidateOverrides.Frame!.Top!.Color);
        Assert.Single(result.CandidateOverrides.Logos);
        Assert.Null(current.InfoBarSize);
    }

    [Fact]
    public void Reducer_removes_logical_info_bar_size_override_at_the_template_default()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarSize = new InfoBarSizeRuntimeOverride {
                InfoBarId = "bottom-info",
                Percent = 15m,
            },
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarPlacement,
            Side = CanvasSide.Bottom,
            InfoBarId = "bottom-info",
            DefaultPercent = 10m,
        };

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(new InfoBarSizeKey(), new PercentageValue(10m)),
            target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Null(result.CandidateOverrides!.InfoBarSize);
        Assert.Equal(15m, current.InfoBarSize!.Percent);
    }

    [Fact]
    public void Reducer_changes_sidebar_size_as_a_uniform_border_override()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Right,
            },
        };
        var target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.FrameBorderGroup,
            DefaultPercent = 2m,
        };

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(new SidebarWidthKey(), new PercentageValue(30m)),
            target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Equal(30m, result.CandidateOverrides!.SidebarWidth!.Percent);
        Assert.Null(result.CandidateOverrides.InfoBarSize);
        Assert.Equal(CanvasSide.Right, result.CandidateOverrides.InfoBarPosition!.Side);
    }

    [Fact]
    public void Reducer_changes_one_logo_source_without_losing_other_overrides()
    {
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Left,
            },
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2,
                InfoBarId = "bottom-info",
                ItemId = "secondary-logo",
                Source = LogoSource.Registered("brand.sony.alpha"),
            }],
        };
        var target = LogoTarget(LogoSlot.Logo1);

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(LogoSource.Registered("brand.nikon"))),
            target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Equal(CanvasSide.Left, result.CandidateOverrides!.InfoBarPosition!.Side);
        Assert.Equal(2, result.CandidateOverrides.Logos.Count);
        Assert.Contains(result.CandidateOverrides.Logos, logo =>
            logo.Slot == LogoSlot.Logo1 && logo.Source == LogoSource.Registered("brand.nikon"));
        Assert.Contains(result.CandidateOverrides.Logos, logo =>
            logo.Slot == LogoSlot.Logo2 && logo.Source == LogoSource.Registered("brand.sony.alpha"));
        Assert.DoesNotContain(current.Logos, logo => logo.Slot == LogoSlot.Logo1);
    }

    [Fact]
    public void Reducer_removes_a_logo_override_when_auto_is_selected()
    {
        var current = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Registered("brand.sony.alpha"),
            }],
        };
        var target = LogoTarget(LogoSlot.Logo1);

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(
                new LogoSourceKey(1),
                new LogoSourceValue(LogoSource.Auto)),
            target);

        Assert.Equal(ReduceStatus.Changed, result.Status);
        Assert.Empty(result.CandidateOverrides!.Logos);
        Assert.Single(current.Logos);
    }

    [Fact]
    public void Reducer_returns_no_change_for_the_same_logo_source()
    {
        var current = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Registered("brand.sony.alpha"),
            }],
        };

        var result = new WatermarkOverrideReducer().Reduce(
            current,
            new PropertyEditCommand(
                new LogoSourceKey(1),
                new LogoSourceValue(LogoSource.Registered("brand.sony.alpha"))),
            LogoTarget(LogoSlot.Logo1));

        Assert.Equal(ReduceStatus.NoChange, result.Status);
        Assert.Null(result.CandidateOverrides);
    }

    [Fact]
    public void Service_accepts_auto_none_and_registered_logo_sources()
    {
        var template = LoadClassic();
        var capability = EditableLogoCapability(LogoSlot.Logo1);
        var service = CreateEditService();

        var auto = service.Apply(
            template,
            new RuntimeTemplateOverrides {
                Logos = [new LogoSourceRuntimeOverride {
                    Slot = LogoSlot.Logo1,
                    InfoBarId = "bottom-info",
                    ItemId = "primary-logo",
                    Source = LogoSource.Registered("brand.nikon"),
                }],
            },
            capability,
            currentRevision: 11,
            new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(LogoSource.Auto)));
        Assert.Equal(PropertyEditStatus.Committed, auto.Status);
        Assert.Equal(PreviewImpact.Resource | PreviewImpact.Composition, auto.PreviewImpact);
        var autoLogo = Assert.IsType<EffectiveLogoInfoBarItem>(
            auto.CandidateEffectiveTemplate!.InfoBars.Single().Items.Single(item => item.Id == "primary-logo"));
        Assert.Equal(LogoSource.Auto, autoLogo.ConfiguredSource);
        Assert.Empty(auto.CandidateOverrides!.Logos);

        var none = service.Apply(
            template,
            auto.CandidateOverrides!,
            capability,
            currentRevision: auto.Revision!.Value,
            new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(LogoSource.None)));
        Assert.Equal(PropertyEditStatus.Committed, none.Status);
        var noneLogo = Assert.IsType<EffectiveLogoInfoBarItem>(
            none.CandidateEffectiveTemplate!.InfoBars.Single().Items.Single(item => item.Id == "primary-logo"));
        Assert.False(noneLogo.IsActive);
        Assert.Null(noneLogo.AssetId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Service_migrates_legacy_logo_selection_without_losing_size_or_separator(bool selectAuto, bool preserveSize) {
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "),
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "primary-logo", Active = true, AssetId = "brand.sony.alpha",
                    LogoHeightLogical = preserveSize ? 48m : null,
                }],
            }],
        };
        var source = selectAuto ? LogoSource.Auto : LogoSource.Registered("brand.nikon");

        var result = CreateEditService().Apply(LoadClassic(), current, EditableLogoCapability(LogoSlot.Logo1),
            11, new PropertyEditCommand(new LogoSourceKey(1), new LogoSourceValue(source)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        var infoBar = Assert.Single(result.CandidateOverrides!.InfoBars);
        Assert.Equal(" | ", infoBar.DefaultSeparatorOverride!.Value);
        if (preserveSize) {
            var size = Assert.Single(infoBar.Items);
            Assert.Equal(48m, size.LogoHeightLogical);
            Assert.Null(size.Active);
            Assert.Null(size.AssetId);
        }
        else {
            Assert.Empty(infoBar.Items);
        }
        var logo = result.CandidateEffectiveTemplate!.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "primary-logo");
        Assert.Equal(source, logo.ConfiguredSource);
        Assert.True(logo.IsActive);
        if (selectAuto) {
            Assert.Empty(result.CandidateOverrides.Logos);
        }
        else {
            Assert.Equal(source, Assert.Single(result.CandidateOverrides.Logos).Source);
        }
        Assert.Equal("brand.sony.alpha", current.InfoBars[0].Items[0].AssetId);
        Assert.True(current.InfoBars[0].Items[0].Active);
    }

    [Fact]
    public void Service_rejects_an_unknown_registered_logo_without_changing_revision()
    {
        var service = CreateEditService();
        var result = service.Apply(
            LoadClassic(),
            new RuntimeTemplateOverrides(),
            EditableLogoCapability(LogoSlot.Logo1),
            currentRevision: 11,
            new PropertyEditCommand(
                new LogoSourceKey(1),
                new LogoSourceValue(LogoSource.Registered("unknown.logo"))));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Null(result.Revision);
        Assert.Contains("unknown.logo", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_accepts_editable_frame_color_and_commits_one_logical_revision()
    {
        var template = LoadClassic();
        var key = new FrameColorKey(CanvasSide.Top);
        var current = new RuntimeTemplateOverrides();
        var service = CreateEditService();

        var result = service.Apply(
            template,
            current,
            EditableCapability(key, CanvasSide.Top),
            currentRevision: 11,
            new PropertyEditCommand(key, new ColorValue(Blue)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(12, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        Assert.Equal(Blue, result.CandidateOverrides!.Frame!.Top!.Color);
        Assert.Equal(Blue, result.CandidateEffectiveTemplate!.Frame.Top.Color);
    }

    [Fact]
    public void Service_returns_no_change_without_a_new_revision()
    {
        var template = LoadClassic();
        var key = new FrameColorKey(CanvasSide.Top);
        var current = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Color = Blue },
            },
        };
        var service = CreateEditService();

        var result = service.Apply(
            template,
            current,
            EditableCapability(key, CanvasSide.Top),
            currentRevision: 11,
            new PropertyEditCommand(key, new ColorValue(Blue)));

        Assert.Equal(PropertyEditStatus.NoChange, result.Status);
        Assert.Null(result.Revision);
        Assert.Null(result.CandidateEffectiveTemplate);
    }

    [Fact]
    public void Service_commits_info_bar_position_with_geometry_impact()
    {
        var template = LoadClassic();
        var key = new InfoBarPositionKey();
        var result = CreateEditService().Apply(
            template,
            new RuntimeTemplateOverrides(),
            EditablePositionCapability(),
            currentRevision: 11,
            new PropertyEditCommand(key, new InfoBarPositionValue(CanvasSide.Left)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(12, result.Revision);
        Assert.Equal(
            PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
            result.PreviewImpact);
        Assert.Equal(CanvasSide.Left, result.CandidateOverrides!.InfoBarPosition!.Side);
        Assert.Equal(FrameSideType.InfoBar, result.CandidateEffectiveTemplate!.Frame.Left.Type);
        Assert.Equal(FrameSideType.Border, result.CandidateEffectiveTemplate.Frame.Bottom.Type);
    }

    [Fact]
    public void Service_commits_info_bar_size_with_geometry_and_composition_impact()
    {
        var result = CreateEditService().Apply(
            LoadClassic(),
            new RuntimeTemplateOverrides(),
            EditableInfoBarSizeCapability(),
            currentRevision: 11,
            new PropertyEditCommand(new InfoBarSizeKey(), new PercentageValue(15m)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(12, result.Revision);
        Assert.Equal(
            PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
            result.PreviewImpact);
        Assert.Equal(15m, result.CandidateOverrides!.InfoBarSize!.Percent);
        Assert.Equal(15m, result.CandidateEffectiveTemplate!.Frame.Bottom.Percent);
    }

    [Fact]
    public void Service_rejects_percentage_values_outside_range_or_step_without_mutating_state()
    {
        var service = CreateEditService();
        var current = new RuntimeTemplateOverrides();

        var outside = service.Apply(
            LoadClassic(),
            current,
            EditableInfoBarSizeCapability(),
            currentRevision: 11,
            new PropertyEditCommand(new InfoBarSizeKey(), new PercentageValue(31m)));
        var offStep = service.Apply(
            LoadClassic(),
            current,
            EditableInfoBarSizeCapability(),
            currentRevision: 11,
            new PropertyEditCommand(new InfoBarSizeKey(), new PercentageValue(15.5m)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, outside.Status);
        Assert.Contains("between", outside.Error!, StringComparison.Ordinal);
        Assert.Equal(PropertyEditStatus.ValidationFailed, offStep.Status);
        Assert.Contains("step", offStep.Error!, StringComparison.Ordinal);
        Assert.Null(current.InfoBarSize);
        Assert.Null(outside.Revision);
        Assert.Null(offStep.Revision);
    }

    [Fact]
    public void Service_produces_the_same_effective_template_regardless_of_position_and_size_edit_order()
    {
        var template = LoadClassic();
        var service = CreateEditService();
        var sizeCommand = new PropertyEditCommand(
            new InfoBarSizeKey(),
            new PercentageValue(15m));
        var positionCommand = new PropertyEditCommand(
            new InfoBarPositionKey(),
            new InfoBarPositionValue(CanvasSide.Left));

        var sizeFirst = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            EditableInfoBarSizeCapability(),
            currentRevision: 11,
            sizeCommand);
        var sizeThenPosition = service.Apply(
            template,
            sizeFirst.CandidateOverrides!,
            EditablePositionCapability(),
            currentRevision: sizeFirst.Revision!.Value,
            positionCommand);

        var positionFirst = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            EditablePositionCapability(),
            currentRevision: 11,
            positionCommand);
        var positionThenSize = service.Apply(
            template,
            positionFirst.CandidateOverrides!,
            EditableInfoBarSizeCapability(),
            currentRevision: positionFirst.Revision!.Value,
            sizeCommand);

        Assert.Equal(PropertyEditStatus.Committed, sizeThenPosition.Status);
        Assert.Equal(PropertyEditStatus.Committed, positionThenSize.Status);
        Assert.Equal(
            sizeThenPosition.CandidateEffectiveTemplate!.Frame.Left.Type,
            positionThenSize.CandidateEffectiveTemplate!.Frame.Left.Type);
        Assert.Equal(
            15m,
            sizeThenPosition.CandidateEffectiveTemplate.Frame.Left.Percent);
        Assert.Equal(
            15m,
            positionThenSize.CandidateEffectiveTemplate.Frame.Left.Percent);
        Assert.Equal(
            sizeThenPosition.CandidateEffectiveTemplate.Frame.Bottom.Type,
            positionThenSize.CandidateEffectiveTemplate.Frame.Bottom.Type);
    }

    [Fact]
    public void Service_commits_sidebar_size_for_all_border_sides()
    {
        var result = CreateEditService().Apply(
            LoadClassicWithInfoBarAtRight(),
            new RuntimeTemplateOverrides(),
            EditableSidebarWidthCapability(),
            currentRevision: 11,
            new PropertyEditCommand(new SidebarWidthKey(), new PercentageValue(30m)));

        Assert.Equal(PropertyEditStatus.Committed, result.Status);
        Assert.Equal(30m, result.CandidateOverrides!.SidebarWidth!.Percent);
        Assert.Equal(25m, result.CandidateEffectiveTemplate!.Frame.Right.Percent);
        Assert.Equal(30m, result.CandidateEffectiveTemplate.Frame.Top.Percent);
        Assert.Equal(30m, result.CandidateEffectiveTemplate.Frame.Bottom.Percent);
        Assert.Equal(30m, result.CandidateEffectiveTemplate.Frame.Left.Percent);
    }

    [Fact]
    public void Service_does_not_create_an_override_for_the_definition_position()
    {
        var template = LoadClassic();
        var result = CreateEditService().Apply(
            template,
            new RuntimeTemplateOverrides(),
            EditablePositionCapability(),
            currentRevision: 11,
            new PropertyEditCommand(
                new InfoBarPositionKey(),
                new InfoBarPositionValue(CanvasSide.Bottom)));

        Assert.Equal(PropertyEditStatus.NoChange, result.Status);
        Assert.Null(result.Revision);
    }

    [Fact]
    public void Service_rejects_a_position_outside_capability_allowed_values()
    {
        var template = LoadClassic();
        var capability = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new InfoBarPositionKey(),
                Mode = CapabilityMode.Editable,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarPlacement,
                    Side = CanvasSide.Bottom,
                    InfoBarId = "bottom-info",
                },
                AllowedValues = [CanvasSide.Bottom, CanvasSide.Right],
            },
        ]);

        var result = CreateEditService().Apply(
            template,
            new RuntimeTemplateOverrides(),
            capability,
            currentRevision: 11,
            new PropertyEditCommand(
                new InfoBarPositionKey(),
                new InfoBarPositionValue(CanvasSide.Left)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains("not allowed", result.Error!, StringComparison.Ordinal);
        Assert.Null(result.Revision);
    }

    [Fact]
    public void Service_keeps_current_state_when_candidate_validation_fails()
    {
        var template = LoadClassic();
        var key = new FramePercentKey(CanvasSide.Top);
        var current = new RuntimeTemplateOverrides();
        var service = CreateEditService();

        var result = service.Apply(
            template,
            current,
            EditableCapability(key, CanvasSide.Top),
            currentRevision: 11,
            new PropertyEditCommand(key, new PercentageValue(-1m)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains("negative", result.Error!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(current.Frame);
        Assert.Null(result.Revision);
    }

    [Theory]
    [InlineData(CapabilityMode.Fixed)]
    [InlineData(CapabilityMode.Hidden)]
    public void Service_rejects_non_editable_capabilities(CapabilityMode mode)
    {
        var template = LoadClassic();
        var key = new FrameColorKey(CanvasSide.Top);
        var service = CreateEditService();
        var capability = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = key,
                Mode = mode,
                Target = FrameTarget(CanvasSide.Top),
            },
        ]);

        var result = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capability,
            currentRevision: 11,
            new PropertyEditCommand(key, new ColorValue(Blue)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains(mode.ToString(), result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_rejects_missing_capability()
    {
        var key = new FrameColorKey(CanvasSide.Top);
        var result = CreateEditService().Apply(
            LoadClassic(),
            new RuntimeTemplateOverrides(),
            ResolvedCapabilitySet.Empty,
            currentRevision: 11,
            new PropertyEditCommand(key, new ColorValue(Blue)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains("not available", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Impact_resolver_centralizes_composition_geometry_and_resource_flags()
    {
        var resolver = new WatermarkPropertyImpactResolver(
            new WatermarkPropertySupportRegistry());

        Assert.Equal(
            PreviewImpact.Composition,
            resolver.Resolve(new FrameColorKey(CanvasSide.Top)));
        Assert.Equal(
            PreviewImpact.Composition | PreviewImpact.CanvasGeometry,
            resolver.Resolve(new FramePercentKey(CanvasSide.Top)));
        Assert.Equal(
            PreviewImpact.Resource | PreviewImpact.Composition,
            resolver.Resolve(new LogoSourceKey(1)));
    }

    private static WatermarkPropertyEditService CreateEditService()
    {
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        return new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            builder,
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
    }

    private static ResolvedCapabilitySet EditableCapability(
        WatermarkPropertyKey key,
        CanvasSide side)
    {
        return new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = key,
                Mode = CapabilityMode.Editable,
                Target = FrameTarget(side),
            },
        ]);
    }

    private static ResolvedCapabilitySet EditablePositionCapability()
    {
        return new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new InfoBarPositionKey(),
                Mode = CapabilityMode.Editable,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarPlacement,
                    Side = CanvasSide.Bottom,
                    InfoBarId = "bottom-info",
                },
                AllowedValues = [
                    CanvasSide.Top,
                    CanvasSide.Right,
                    CanvasSide.Bottom,
                    CanvasSide.Left,
                ],
            },
        ]);
    }

    private static ResolvedCapabilitySet EditableInfoBarSizeCapability(
        decimal minimum = 5m,
        decimal maximum = 30m,
        decimal step = 1m)
    {
        return new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new InfoBarSizeKey(),
                Mode = CapabilityMode.Editable,
                Minimum = minimum,
                Maximum = maximum,
                Step = step,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarPlacement,
                    Side = CanvasSide.Bottom,
                    InfoBarId = "bottom-info",
                    DefaultPercent = 10m,
                },
            },
        ]);
    }

    private static ResolvedCapabilitySet EditableSidebarWidthCapability()
    {
        return new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new SidebarWidthKey(),
                Mode = CapabilityMode.Editable,
                Minimum = 0m,
                Maximum = 30m,
                Step = 1m,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.FrameBorderGroup,
                    DefaultPercent = 2m,
                },
            },
        ]);
    }

    private static ResolvedCapabilitySet EditableLogoCapability(LogoSlot slot)
    {
        return new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new LogoSourceKey(slot),
                Mode = CapabilityMode.Editable,
                AllowAuto = slot == LogoSlot.Logo1,
                AllowNone = true,
                Target = LogoTarget(slot),
            },
        ]);
    }

    private static WatermarkCapabilityTarget LogoTarget(LogoSlot slot)
    {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            InfoBarId = "bottom-info",
            ItemId = slot == LogoSlot.Logo1 ? "primary-logo" : "secondary-logo",
            ItemKind = CapabilityItemKind.Logo,
            Slot = slot.Value,
            LogoSlot = slot,
            DefaultLogoSource = slot == LogoSlot.Logo1
                ? LogoSource.Auto
                : LogoSource.None,
        };
    }

    private static WatermarkCapabilityTarget FrameTarget(CanvasSide side)
    {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.FrameSide,
            Side = side,
        };
    }

    private static WatermarkTemplate LoadClassic()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        return new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
    }

    private static WatermarkTemplate LoadClassicWithInfoBarAtRight()
    {
        var template = LoadClassic();
        return new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = template.Id,
            Name = template.Name,
            Description = template.Description,
            Tags = template.Tags,
            Canvas = template.Canvas,
            Frame = new FrameDefinition {
                Top = template.Frame.Top,
                Right = new FrameSideSpec {
                    Type = FrameSideType.InfoBar,
                    Percent = 25m,
                    InfoBarId = "bottom-info",
                },
                Bottom = template.Frame.Right,
                Left = template.Frame.Left,
            },
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
            Overlays = template.Overlays,
        };
    }
}
