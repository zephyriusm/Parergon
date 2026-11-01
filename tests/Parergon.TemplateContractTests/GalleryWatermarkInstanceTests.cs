using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryWatermarkInstanceTests {
    [Fact]
    public void Applying_the_same_entry_captures_independent_photo_and_instance_identities() {
        var definition = LoadClassic();
        var saved = new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black };
        var first = CreateInstance("photo-one", definition, saved);
        var second = CreateInstance("photo-two", definition, saved);

        first.EditSession.UpdateWorkingOverrides(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Blurry,
        });
        Assert.NotEqual(first.InstanceId, second.InstanceId);
        Assert.Equal("photo-one", first.PhotoId);
        Assert.Equal("photo-two", second.PhotoId);
        Assert.Equal(BackgroundMode.Black, second.Overrides.BackgroundModeOverride);
        Assert.Equal(BackgroundMode.Black, first.Snapshot.SavedOverrides.BackgroundModeOverride);
        Assert.Equal(1, first.EditRevision);
        Assert.Equal(0, second.EditRevision);

        first.EditSession.RestoreSavedOverrides();
        Assert.Equal(BackgroundMode.Black, first.Overrides.BackgroundModeOverride);
        Assert.Equal(2, first.EditRevision);
        Assert.False(first.EditSession.HasUnsavedChanges);
    }

    [Fact]
    public void Captured_definition_and_capabilities_do_not_share_mutable_collections() {
        var definition = LoadClassic();
        var originalBarCount = definition.InfoBars.Count;
        var allowedFields = new List<string> { "camera.model" };
        var capabilities = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new ContentSourceKey(),
                Mode = CapabilityMode.Editable,
                AllowedMetadataFields = allowedFields,
            },
        ]);
        var instance = new GalleryWatermarkInstance(
            "photo", "entry", definition.Id, "Gallery entry", definition, capabilities);

        definition.InfoBars.Clear();
        allowedFields.Clear();
        instance.Snapshot.Definition.InfoBars.Clear();
        instance.EditSession.BaseTemplate.InfoBars.Clear();

        Assert.Equal(originalBarCount, instance.Snapshot.Definition.InfoBars.Count);
        Assert.Equal(originalBarCount, instance.EditSession.BaseTemplate.InfoBars.Count);
        Assert.Single(instance.Snapshot.Capabilities[0].AllowedMetadataFields!);
        Assert.Single(instance.EditSession.Capabilities[0].AllowedMetadataFields!);
    }

    [Fact]
    public void Drafts_and_no_op_updates_do_not_advance_committed_edit_revision() {
        var instance = CreateInstance("photo", LoadClassic(), new RuntimeTemplateOverrides());
        instance.EditSession.UpdateWorkingOverrides(new RuntimeTemplateOverrides());
        instance.EditSession.StoreContentEditorState(new ContentEditorSessionState {
            Draft = new ContentSectionDraft(),
        });

        Assert.Equal(0, instance.EditRevision);
        Assert.True(instance.EditSession.HasUnsavedChanges);
        instance.EditSession.RestoreSavedOverrides();
        Assert.Equal(0, instance.EditRevision);
        Assert.False(instance.EditSession.HasUnsavedChanges);
    }

    [Fact]
    public void Build_and_reset_use_the_captured_defaults_and_published_user_configuration() {
        var defaults = new BuiltInTemplateDefaults {
            Background = new BackgroundSettings {
                Mode = BackgroundMode.White,
                Shadow = NormalizedIntensity.FromPercent(25m),
            },
        };
        var instance = new GalleryWatermarkInstance(
            "photo", "entry", "classic-camera", "Captured", LoadClassic(),
            ResolvedCapabilitySet.Empty,
            new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black },
            defaults);
        var laterBuilder = new EffectiveTemplateBuilder(
            new WatermarkTemplateValidator(),
            new BuiltInTemplateDefaults {
                Background = new BackgroundSettings {
                    Mode = BackgroundMode.Blurry,
                    Shadow = NormalizedIntensity.FromPercent(90m),
                },
            });

        instance.EditSession.UpdateWorkingOverrides(new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.White,
        });
        Assert.Equal(BackgroundMode.White, instance.BuildEffectiveTemplate(laterBuilder).Background.Mode);
        instance.EditSession.RestoreSavedOverrides();
        var restored = instance.BuildEffectiveTemplate(laterBuilder);
        Assert.Equal(BackgroundMode.Black, restored.Background.Mode);
        Assert.Equal(NormalizedIntensity.FromPercent(25m), restored.Background.Shadow);
    }

    private static GalleryWatermarkInstance CreateInstance(
        string photoId,
        WatermarkTemplate definition,
        RuntimeTemplateOverrides overrides) {
        return new GalleryWatermarkInstance(
            photoId, "entry", definition.Id, "Gallery entry", definition,
            ResolvedCapabilitySet.Empty, overrides);
    }

    private static WatermarkTemplate LoadClassic() {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json");
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()).Load(path);
    }
}
