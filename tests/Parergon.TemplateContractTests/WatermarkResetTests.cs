using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WatermarkResetTests {
    [Fact]
    public void Reset_clears_every_watermark_payload_as_one_validated_candidate() {
        var template = LoadClassic();
        var current = CreateCompleteOverrides();
        var service = CreateService();

        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));

        var result = service.ResetWatermark(template, current, 27);

        Assert.True(
            result.Status == WatermarkResetStatus.Committed,
            result.Error ?? result.Status.ToString());
        Assert.Equal(28, result.Revision);
        Assert.Equal(
            PreviewImpact.Composition | PreviewImpact.CanvasGeometry | PreviewImpact.Resource,
            result.PreviewImpact);

        var candidate = result.CandidateOverrides!;
        Assert.Null(candidate.InfoBarPosition);
        Assert.Null(candidate.InfoBarSize);
        Assert.Null(candidate.SidebarWidth);
        Assert.Null(candidate.BackgroundModeOverride);
        Assert.Null(candidate.BackgroundBlurOverride);
        Assert.Null(candidate.BackgroundShadowOverride);
        Assert.Null(candidate.Frame);
        Assert.Empty(candidate.Logos);
        Assert.Empty(candidate.InfoBars);
        Assert.False(WatermarkResetService.HasWatermarkOverrides(candidate));

        // The current state remains isolated until the caller commits.
        Assert.NotNull(current.InfoBarPosition);
        Assert.NotNull(current.Frame);
        Assert.NotEmpty(current.Logos);
        Assert.NotEmpty(current.InfoBars);

        var defaults = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(template, new RuntimeTemplateOverrides());
        var effective = result.CandidateEffectiveTemplate!;
        Assert.Equal(defaults.Background, effective.Background);
        Assert.Equal(defaults.Frame.Top.Percent, effective.Frame.Top.Percent);
        Assert.Equal(defaults.Frame.Right.Percent, effective.Frame.Right.Percent);
        Assert.Equal(defaults.Frame.Bottom.Percent, effective.Frame.Bottom.Percent);
        Assert.Equal(defaults.Frame.Left.Percent, effective.Frame.Left.Percent);
        Assert.Equal(defaults.Frame.Bottom.InfoBarId, effective.Frame.Bottom.InfoBarId);
    }

    [Fact]
    public void Reset_returns_no_change_for_template_default_runtime_state() {
        var result = CreateService().ResetWatermark(
            LoadClassic(),
            new RuntimeTemplateOverrides(),
            12);

        Assert.Equal(WatermarkResetStatus.NoChange, result.Status);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
    }

    [Fact]
    public void Can_reset_uses_payload_presence_even_when_value_matches_template_default() {
        var template = LoadClassic();
        var templateBottom = template.Frame.Bottom.Percent;
        var current = new RuntimeTemplateOverrides {
            Frame = new FrameRuntimeOverrides {
                Bottom = new FrameSideRuntimeOverride {
                    Percent = templateBottom,
                },
            },
        };

        Assert.True(WatermarkResetService.HasWatermarkOverrides(current));
        Assert.Equal(
            WatermarkResetStatus.Committed,
            CreateService().ResetWatermark(template, current, 3).Status);
    }

    [Fact]
    public void Reset_rebuild_discards_draft_and_preserves_selected_slot_state() {
        var loaded = LoadClassicWithCapabilities();
        var current = new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
        };
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var effective = builder.Build(loaded.Template, current);
        using var contentEditor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(),
            static () => { });
        using var typographyEditor = new TypographyEditorViewModel(
            new FontRegistry(),
            static _ => { });
        contentEditor.Configure(
            loaded.Template,
            effective,
            current,
            loaded.Capabilities);

        var selectedTarget = contentEditor.SelectedContentTarget;
        Assert.NotNull(selectedTarget);
        typographyEditor.Configure(effective, loaded.Capabilities, selectedTarget);
        contentEditor.SetTextStyleEditor(typographyEditor.CurrentTarget);
        contentEditor.OpenTextStyleEditor(selectedTarget);
        var selectedSlot = contentEditor.InfoBars
            .SelectMany(static infoBar => infoBar.Slots)
            .Single(slot => slot.Target == selectedTarget);
        Assert.True(selectedSlot.IsTextStyleEditorOpen);
        selectedSlot.ClearAllCommand.Execute(null);
        Assert.True(contentEditor.IsDirty);

        var defaults = builder.Build(loaded.Template, new RuntimeTemplateOverrides());
        contentEditor.Configure(
            loaded.Template,
            defaults,
            new RuntimeTemplateOverrides(),
            loaded.Capabilities);
        typographyEditor.Configure(
            defaults,
            loaded.Capabilities,
            contentEditor.SelectedContentTarget);
        contentEditor.SetTextStyleEditor(typographyEditor.CurrentTarget);

        Assert.False(contentEditor.IsDirty);
        Assert.Equal(selectedTarget, contentEditor.SelectedContentTarget);
        var rebuiltSlot = contentEditor.InfoBars
            .SelectMany(static infoBar => infoBar.Slots)
            .Single(slot => slot.Target == selectedTarget);
        Assert.True(rebuiltSlot.IsTextStyleEditorOpen);
    }

    private static RuntimeTemplateOverrides CreateCompleteOverrides() {
        var customContent = new TextContent {
            Segments = [new LiteralText {
                Priority = 1000,
                Value = "custom",
            }],
        };
        return new RuntimeTemplateOverrides {
            InfoBarPosition = new InfoBarPositionRuntimeOverride {
                InfoBarId = "bottom-info",
                Side = CanvasSide.Top,
            },
            InfoBarSize = new InfoBarSizeRuntimeOverride {
                InfoBarId = "bottom-info",
                Percent = 18m,
            },
            SidebarWidth = new SidebarWidthRuntimeOverride {
                Percent = 6m,
            },
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(80m),
            BackgroundShadowOverride = NormalizedIntensity.FromPercent(40m),
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride {
                    Percent = 7m,
                    Color = new ArgbColor(255, 10, 20, 30),
                },
            },
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.None,
            }],
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    " / "),
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model",
                        FontId = "font.montserrat.bold",
                        FontSizePt = 18m,
                        Color = new ArgbColor(255, 1, 2, 3),
                        ContentOverride = TextContentUtilities.Clone(customContent),
                        ContentMode = ContentMode.Custom,
                        SeparatorOverride = new SeparatorOverride(
                            SeparatorOverrideMode.Explicit,
                            " | "),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "secondary-logo",
                        Active = true,
                        LogoHeightLogical = 48m,
                        AssetId = "brand.nikon",
                    },
                ],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata",
                    LeafId = "shooting-params",
                    FontId = "font.montserrat.bold",
                    FontSizePt = 16m,
                    Color = new ArgbColor(255, 4, 5, 6),
                    ContentOverride = TextContentUtilities.Clone(customContent),
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(
                        SeparatorOverrideMode.None),
                }],
            }],
        };
    }

    private static WatermarkResetService CreateService() {
        return new WatermarkResetService(
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));
    }

    private static WatermarkTemplate LoadClassic() {
        return LoadClassicWithCapabilities().Template;
    }

    private static TemplateLoadResult LoadClassicWithCapabilities() {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        return new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator()).LoadWithCapabilities(path);
    }
}
