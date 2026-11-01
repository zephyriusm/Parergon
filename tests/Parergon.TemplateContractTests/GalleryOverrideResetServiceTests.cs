using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryOverrideResetServiceTests {
    private static readonly ArgbColor PublishedColor = new(255, 20, 40, 60);
    private static readonly ArgbColor EditedColor = new(255, 80, 100, 120);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Background_reset_restores_only_the_published_intensity(bool shadow) {
        var saved = new RuntimeTemplateOverrides {
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(20m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(30m),
        };
        var current = new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(70m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(80m),
        };
        var instance = CreateInstance(saved);
        var result = Reset(instance, current, new PropertyEditCommand(
            shadow ? new BackgroundShadowKey() : new BackgroundBlurKey(), new SliderDefaultValue()));
        var candidate = result.CandidateOverrides!;

        Assert.Equal(shadow ? current.BackgroundBlurOverride : saved.BackgroundBlurOverride,
            candidate.BackgroundBlurOverride);
        Assert.Equal(shadow ? saved.BackgroundShadowOverride : current.BackgroundShadowOverride,
            candidate.BackgroundShadowOverride);
        Assert.Equal(BackgroundMode.Black, candidate.BackgroundModeOverride);
        Assert.Equal(9, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        Assert.Equal(NormalizedIntensity.FromPercent(70m), current.BackgroundBlurOverride);
        Assert.Equal(NormalizedIntensity.FromPercent(20m), instance.Snapshot.SavedOverrides.BackgroundBlurOverride);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Size_reset_restores_published_logical_and_original_side_sizes_without_resetting_colors(bool sidebar) {
        var saved = new RuntimeTemplateOverrides {
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 14m },
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 5m },
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Percent = 4m, Color = PublishedColor },
                Bottom = new FrameSideRuntimeOverride { Percent = 12m },
            },
        };
        var current = new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride { InfoBarId = "bottom-info", Side = CanvasSide.Right },
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 22m },
            SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 7m },
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride { Percent = 6m, Color = EditedColor },
                Bottom = new FrameSideRuntimeOverride { Percent = 18m },
            },
        };
        var instance = CreateInstance(saved);
        // Frame patches follow their original sides when the InfoBar moves;
        // an InfoBar patch cannot carry a border color.
        _ = CreateBuilder().Build(instance.Snapshot.Definition, current, instance.Snapshot.DefaultsSnapshot);
        var result = Reset(instance, current, new PropertyEditCommand(
            sidebar ? new SidebarWidthKey() : new InfoBarSizeKey(), new SliderDefaultValue()));
        var candidate = result.CandidateOverrides!;

        Assert.Equal(sidebar ? 22m : 14m, candidate.InfoBarSize!.Percent);
        Assert.Equal(sidebar ? 5m : 7m, candidate.SidebarWidth!.Percent);
        Assert.Equal(sidebar ? 4m : 6m, candidate.Frame!.Top!.Percent);
        Assert.Equal(sidebar ? 18m : 12m, candidate.Frame.Bottom!.Percent);
        Assert.Equal(EditedColor, candidate.Frame.Top.Color);
        Assert.Null(candidate.Frame.Bottom.Color);
        Assert.Equal(CanvasSide.Right, candidate.InfoBarPosition!.Side);
        Assert.Equal(PreviewImpact.Composition | PreviewImpact.CanvasGeometry, result.PreviewImpact);
        Assert.Equal(6m, current.Frame!.Top!.Percent);
        Assert.Equal(18m, current.Frame.Bottom!.Percent);
    }

    [Fact]
    public void Logo_reset_restores_both_legacy_and_info_bar_scales_and_keeps_other_payloads() {
        var saved = new RuntimeTemplateOverrides {
            LogoSizePercent = 30m,
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = 10m }],
        };
        var current = new RuntimeTemplateOverrides {
            LogoSizePercent = 50m,
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                LogoScalePercent = 20m,
                Items = [new InfoBarItemRuntimeOverride { ItemId = "lens-model", FontSizePt = 16m }],
            }],
        };
        var result = Reset(CreateInstance(saved), current, new PropertyEditCommand(
            new LogoSizeKey(), new SliderDefaultValue(), new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(30m, result.CandidateOverrides!.LogoSizePercent);
        var bar = Assert.Single(result.CandidateOverrides.InfoBars);
        Assert.Equal(10m, bar.LogoScalePercent);
        Assert.Equal(16m, Assert.Single(bar.Items).FontSizePt);
        Assert.Equal(20m, current.InfoBars[0].LogoScalePercent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_color_reset_restores_published_color_and_preserves_owned_content_and_style(bool leaf) {
        var target = leaf
            ? new WatermarkPropertyTarget("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shooting-params")
            : new WatermarkPropertyTarget("bottom-info", "lens-model");
        var saved = ColorOverrides(leaf, PublishedColor, 12m, "Published");
        var current = ColorOverrides(leaf, EditedColor, 16m, "Photo text");
        var instance = CreateInstance(saved);
        var result = Reset(instance, current, new PropertyEditCommand(new TextColorKey(), new ColorDefaultValue(), target));
        var candidate = result.CandidateOverrides!;
        var bar = Assert.Single(candidate.InfoBars);
        var content = leaf ? Assert.Single(bar.Leaves).ContentOverride! : Assert.Single(bar.Items).ContentOverride!;

        Assert.Equal(PublishedColor, leaf ? bar.Leaves[0].Color : bar.Items[0].Color);
        Assert.Equal(16m, leaf ? bar.Leaves[0].FontSizePt : bar.Items[0].FontSizePt);
        Assert.Equal("Photo text", Assert.IsType<LiteralText>(Assert.Single(content.Segments)).Value);
        content.Segments.Clear();
        Assert.Single(leaf ? current.InfoBars[0].Leaves[0].ContentOverride!.Segments
            : current.InfoBars[0].Items[0].ContentOverride!.Segments);
        var captured = instance.Snapshot.SavedOverrides;
        Assert.Equal(PublishedColor, leaf ? captured.InfoBars[0].Leaves[0].Color : captured.InfoBars[0].Items[0].Color);
        Assert.Equal(0, instance.EditRevision);
    }

    [Fact]
    public void Reset_to_absent_published_payload_removes_empty_containers_and_then_is_a_no_op() {
        var instance = CreateInstance(new RuntimeTemplateOverrides());
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "lens-model", Color = EditedColor }],
            }],
        };
        var command = new PropertyEditCommand(new TextColorKey(), new ColorDefaultValue(),
            new WatermarkPropertyTarget("bottom-info", "lens-model"));
        var result = Reset(instance, current, command);
        Assert.Empty(result.CandidateOverrides!.InfoBars);
        var noChange = GalleryOverrideResetService.TryReset(
            instance, result.CandidateOverrides, command, CreateBuilder(), 9);
        Assert.Equal(PropertyEditStatus.NoChange, noChange!.Status);
        Assert.Null(noChange.Revision);
        Assert.Single(current.InfoBars[0].Items);
    }

    [Fact]
    public void Other_commands_are_left_to_the_normal_edit_pipeline_and_invalid_candidates_are_not_published() {
        var instance = CreateInstance(new RuntimeTemplateOverrides());
        Assert.Null(GalleryOverrideResetService.TryReset(instance, new RuntimeTemplateOverrides(),
            new PropertyEditCommand(new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black)),
            CreateBuilder(), 0));
        var current = new RuntimeTemplateOverrides {
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(80m),
            InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "unknown-info-bar", Percent = 20m },
        };
        var failed = GalleryOverrideResetService.TryReset(instance, current,
            new PropertyEditCommand(new BackgroundBlurKey(), new SliderDefaultValue()), CreateBuilder(), 0);
        Assert.Equal(PropertyEditStatus.ValidationFailed, failed!.Status);
        Assert.Null(failed.CandidateOverrides);
        Assert.Equal(NormalizedIntensity.FromPercent(80m), current.BackgroundBlurOverride);
        Assert.Equal(0, instance.EditRevision);
    }

    private static RuntimeTemplateOverrides ColorOverrides(bool leaf, ArgbColor color, decimal size, string text) {
        var content = new TextContent { Segments = [new LiteralText { Value = text, Priority = 100 }] };
        return new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = leaf ? [] : [new InfoBarItemRuntimeOverride {
                    ItemId = "lens-model", Color = color, FontSizePt = size, ContentOverride = content,
                }],
                Leaves = leaf ? [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = "shooting-params",
                    Color = color, FontSizePt = size, ContentOverride = content,
                }] : [],
            }],
        };
    }

    private static PropertyEditResult Reset(
        GalleryWatermarkInstance instance, RuntimeTemplateOverrides current, PropertyEditCommand command) {
        var result = GalleryOverrideResetService.TryReset(instance, current, command, CreateBuilder(), 8);
        Assert.NotNull(result);
        Assert.True(result.Status == PropertyEditStatus.Committed,
            result.Error ?? $"Expected a committed reset; received {result.Status}.");
        return result;
    }

    private static EffectiveTemplateBuilder CreateBuilder() => new(new WatermarkTemplateValidator());

    private static GalleryWatermarkInstance CreateInstance(RuntimeTemplateOverrides saved) {
        var definition = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()).Load(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var capabilities = new ResolvedCapabilitySet([new ResolvedCapability {
            PropertyKey = new InfoBarSizeKey(),
            Mode = CapabilityMode.Editable,
            Target = new WatermarkCapabilityTarget {
                Kind = CapabilityTargetKind.InfoBarPlacement, InfoBarId = "bottom-info", Side = CanvasSide.Bottom,
            },
        }]);
        return new GalleryWatermarkInstance("photo", "entry", definition.Id, "Captured", definition, capabilities, saved);
    }
}
