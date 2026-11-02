using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryContentResetTests {
    [Fact]
    public void Section_reset_restores_published_content_without_changing_other_photo_adjustments() {
        var loaded = LoadClassic();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(), builder);
        var baseline = CreateOverrides("Published signature");
        var current = CreateOverrides("Photo adjustment", logoScale: 42m);

        Assert.False(ContentSectionEditService.HasContentSectionOverrides(loaded.Template, baseline, baseline));
        Assert.True(ContentSectionEditService.HasContentSectionOverrides(loaded.Template, current, baseline));
        var result = service.ResetContentSection(loaded.Template, current, 8, resetBaseline: baseline);

        Assert.Equal(ContentSectionEditStatus.Committed, result.Status);
        Assert.Equal(9, result.Revision);
        var restored = result.CandidateOverrides!;
        Assert.Equal(42m, restored.InfoBars.Single().LogoScalePercent);
        Assert.Equal("Published signature", ReadText(restored));
        Assert.Equal("Photo adjustment", ReadText(current));
        Assert.False(ContentSectionEditService.HasContentSectionOverrides(loaded.Template, restored, baseline));
        Assert.Equal(ContentSectionEditStatus.NoChange,
            service.ResetContentSection(loaded.Template, restored, 9, resetBaseline: baseline).Status);
    }

    [Fact]
    public void Section_reset_restores_baseline_content_even_when_the_current_payload_was_removed() {
        var loaded = LoadClassic();
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));
        var baseline = CreateOverrides("Published signature");
        var result = service.ResetContentSection(loaded.Template, new RuntimeTemplateOverrides(), 0,
            resetBaseline: baseline);

        Assert.Equal(ContentSectionEditStatus.Committed, result.Status);
        Assert.Equal("Published signature", ReadText(result.CandidateOverrides!));
    }

    private static RuntimeTemplateOverrides CreateOverrides(string text, decimal? logoScale = null) {
        return new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                LogoScalePercent = logoScale,
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "lens-model",
                    ContentMode = ContentMode.Custom,
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Priority = 1000, Value = text }],
                    },
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                }],
            }],
        };
    }

    private static string ReadText(RuntimeTemplateOverrides overrides) {
        return Assert.IsType<LiteralText>(overrides.InfoBars.Single().Items.Single().ContentOverride!.Segments.Single()).Value;
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
