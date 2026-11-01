using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BackgroundPropertyTests {
    [Fact]
    public void Normalized_intensity_accepts_domain_boundaries() {
        Assert.Equal(0m, NormalizedIntensity.Zero.Value);
        Assert.Equal(1m, new NormalizedIntensity(1m).Value);
        Assert.Equal(35m, NormalizedIntensity.FromPercent(35m).Percent);
    }

    [Fact]
    public void Normalized_intensity_rejects_values_outside_the_domain() {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NormalizedIntensity(-0.01m));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NormalizedIntensity(1.01m));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => NormalizedIntensity.FromPercent(-1m));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => NormalizedIntensity.FromPercent(101m));
    }

    [Fact]
    public void Capability_loader_and_resolver_expose_background_as_a_typed_surface() {
        var templateDirectory = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera");
        var loadResult = new CapabilityLoader().Load(templateDirectory);

        Assert.Equal(CapabilityLoadStatus.Success, loadResult.Status);
        var definitions = loadResult.Definitions
            .Where(definition => definition.PropertyKey is
                BackgroundModeKey or BackgroundBlurKey or BackgroundShadowKey)
            .ToArray();
        Assert.Equal(3, definitions.Length);

        var template = new TemplateJsonSerializer().Deserialize(File.ReadAllText(
            Path.Combine(templateDirectory, "template.json")));
        var resolved = new CapabilityResolver().Resolve(template, definitions);
        var mode = Assert.Single(resolved, item => item.PropertyKey is BackgroundModeKey);
        var blur = Assert.Single(resolved, item => item.PropertyKey is BackgroundBlurKey);
        var shadow = Assert.Single(resolved, item => item.PropertyKey is BackgroundShadowKey);

        Assert.Equal(CapabilityTargetKind.Background, mode.Target!.Kind);
        Assert.Equal(
            [BackgroundMode.White, BackgroundMode.Black],
            mode.AllowedBackgroundModes);
        Assert.Equal(0m, blur.Minimum);
        Assert.Equal(100m, blur.Maximum);
        Assert.Equal(1m, blur.Step);
        Assert.Equal(0m, shadow.Minimum);
        Assert.Equal(100m, shadow.Maximum);
        Assert.Equal(1m, shadow.Step);
    }

    [Fact]
    public void Shipped_classic_rejects_blurry_without_exposing_or_mutating_a_candidate() {
        var loaded = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var current = new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(35m),
        };
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

        var result = service.Apply(loaded.Template, current, loaded.Capabilities, 17,
            new PropertyEditCommand(new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry)));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.NotNull(result.Error);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(BackgroundMode.Black, current.BackgroundModeOverride);
        Assert.Equal(NormalizedIntensity.FromPercent(35m), current.BackgroundBlurOverride);
    }

    [Fact]
    public void Reducer_keeps_background_properties_independent_and_removes_defaults() {
        var target = BackgroundTarget();
        var reducer = new WatermarkOverrideReducer();
        var current = new RuntimeTemplateOverrides();

        var mode = reducer.Reduce(
            current,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.Blurry)),
            target);
        var blur = reducer.Reduce(
            mode.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundBlurKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(35m))),
            target);
        var shadow = reducer.Reduce(
            blur.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundShadowKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(50m))),
            target);

        Assert.Equal(BackgroundMode.Blurry, shadow.CandidateOverrides!.BackgroundModeOverride);
        Assert.Equal(
            NormalizedIntensity.FromPercent(35m),
            shadow.CandidateOverrides.BackgroundBlurOverride);
        Assert.Equal(
            NormalizedIntensity.FromPercent(50m),
            shadow.CandidateOverrides.BackgroundShadowOverride);

        var resetMode = reducer.Reduce(
            shadow.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.White)),
            target);
        var resetBlur = reducer.Reduce(
            resetMode.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundBlurKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(50m))),
            target);
        var resetShadow = reducer.Reduce(
            resetBlur.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundShadowKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(10m))),
            target);

        Assert.Null(resetShadow.CandidateOverrides!.BackgroundModeOverride);
        Assert.Null(resetShadow.CandidateOverrides.BackgroundBlurOverride);
        Assert.Null(resetShadow.CandidateOverrides.BackgroundShadowOverride);
        Assert.Empty(current.InfoBars);
        Assert.Null(current.BackgroundModeOverride);
    }

    [Fact]
    public void Switching_away_from_blurry_and_back_preserves_the_logical_blur_value() {
        var target = BackgroundTarget();
        var reducer = new WatermarkOverrideReducer();
        var current = new RuntimeTemplateOverrides();

        var blurry = reducer.Reduce(
            current,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.Blurry)),
            target);
        var blur = reducer.Reduce(
            blurry.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundBlurKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(45m))),
            target);
        var white = reducer.Reduce(
            blur.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.White)),
            target);
        var blurryAgain = reducer.Reduce(
            white.CandidateOverrides,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.Blurry)),
            target);

        Assert.Equal(
            NormalizedIntensity.FromPercent(45m),
            blurryAgain.CandidateOverrides!.BackgroundBlurOverride);
    }

    [Fact]
    public void Effective_template_merges_background_overrides_without_replacing_other_defaults() {
        var template = LoadTemplate("minimal");
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(
            template,
            new RuntimeTemplateOverrides {
                BackgroundModeOverride = BackgroundMode.Blurry,
                BackgroundBlurOverride = NormalizedIntensity.FromPercent(40m),
            });

        Assert.Equal(BackgroundMode.Blurry, effective.Background.Mode);
        Assert.Equal(NormalizedIntensity.FromPercent(40m), effective.Background.Blur);
        Assert.Equal(NormalizedIntensity.FromPercent(10m), effective.Background.Shadow);
    }

    [Fact]
    public void Service_commits_background_as_composition_only_and_rejects_invalid_values() {
        var template = LoadTemplate("minimal");
        var target = BackgroundTarget();
        var capabilities = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new BackgroundModeKey(),
                Mode = CapabilityMode.Editable,
                AllowedBackgroundModes = [BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black],
                Target = target,
            },
            new ResolvedCapability {
                PropertyKey = new BackgroundBlurKey(),
                Mode = CapabilityMode.Editable,
                Minimum = 0m,
                Maximum = 100m,
                Step = 1m,
                Target = target,
            },
            new ResolvedCapability {
                PropertyKey = new BackgroundShadowKey(),
                Mode = CapabilityMode.Editable,
                Minimum = 0m,
                Maximum = 100m,
                Step = 1m,
                Target = target,
            },
        ]);
        var service = new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));

        var mode = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            currentRevision: 11,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue(BackgroundMode.Blurry)));
        var blur = service.Apply(
            template,
            mode.CandidateOverrides!,
            capabilities,
            currentRevision: mode.Revision!.Value,
            new PropertyEditCommand(
                new BackgroundBlurKey(),
                new NormalizedIntensityValue(NormalizedIntensity.FromPercent(35m))));
        var invalidMode = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            currentRevision: 11,
            new PropertyEditCommand(
                new BackgroundModeKey(),
                new BackgroundModeValue((BackgroundMode)999)));

        Assert.Equal(PropertyEditStatus.Committed, mode.Status);
        Assert.Equal(PreviewImpact.Composition, mode.PreviewImpact);
        Assert.Equal(BackgroundMode.Blurry, mode.CandidateEffectiveTemplate!.Background.Mode);
        Assert.Equal(PropertyEditStatus.Committed, blur.Status);
        Assert.Equal(PreviewImpact.Composition, blur.PreviewImpact);
        Assert.Equal(BackgroundMode.Blurry, blur.CandidateEffectiveTemplate!.Background.Mode);
        Assert.Equal(NormalizedIntensity.FromPercent(35m), blur.CandidateEffectiveTemplate.Background.Blur);
        Assert.Equal(PropertyEditStatus.ValidationFailed, invalidMode.Status);
        Assert.Null(invalidMode.Revision);
    }

    [Fact]
    public void Impact_resolver_keeps_all_background_properties_in_composition_scope() {
        var resolver = new WatermarkPropertyImpactResolver(
            new WatermarkPropertySupportRegistry());

        Assert.Equal(PreviewImpact.Composition, resolver.Resolve(new BackgroundModeKey()));
        Assert.Equal(PreviewImpact.Composition, resolver.Resolve(new BackgroundBlurKey()));
        Assert.Equal(PreviewImpact.Composition, resolver.Resolve(new BackgroundShadowKey()));
    }

    private static WatermarkCapabilityTarget BackgroundTarget() {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.Background,
            DefaultBackgroundMode = BackgroundMode.White,
            DefaultBlurIntensity = NormalizedIntensity.FromPercent(50m),
            DefaultShadowIntensity = NormalizedIntensity.FromPercent(10m),
        };
    }

    private static WatermarkTemplate LoadTemplate(string templateDirectory) {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            templateDirectory,
            "template.json");
        return new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
    }
}
