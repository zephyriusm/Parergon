using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoScaleContractTests {
    [Theory]
    [InlineData(-75, 18.75)]
    [InlineData(0, 75)]
    [InlineData(75, 131.25)]
    public void Standard_height_and_range_endpoints_use_seventy_five_logical_units(int percent, double expectedHeight) {
        using var services = CreateServices();
        var loaded = Load(services);
        var root = Root(loaded.Template);
        root["frame"]!["bottom"]!["percent"] = 20;
        root["infoBars"]![0]!["logoScalePercent"] = percent;
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());

        var composition = Compose(services, template, new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = "bottom-info", ItemId = "secondary-logo",
                Source = LogoSource.Registered("brand.sony.alpha"),
            }],
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true }],
            }],
        });
        var items = composition.InfoBarPlacements.SelectMany(bar => bar.Items).ToArray();
        var logo = Assert.Single(items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");

        Assert.InRange(logo.Bounds.Height, expectedHeight - 1d, expectedHeight);
        Assert.Equal(expectedHeight * 0.7d, Assert.Single(items.OfType<NativeConnectorInfoBarItem>()).FontSizePx!.Value, 8);
        Assert.True(logo.Bounds.Y >= logo.ClipBounds.Y);
        Assert.True(logo.Bounds.Y + logo.Bounds.Height <= logo.ClipBounds.Y + logo.ClipBounds.Height);
    }

    [Fact]
    public void Scale_edits_and_resets_target_only_the_named_information_bar_and_restore_its_default() {
        using var services = CreateServices();
        var loaded = Load(services);
        var root = Root(loaded.Template);
        root["infoBars"]![0]!["logoScalePercent"] = 12;
        var other = root["infoBars"]![0]!.DeepClone();
        other["id"] = "other-info";
        other["logoScalePercent"] = -25;
        root["infoBars"]!.AsArray().Add(other);
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());
        var service = services.GetRequiredService<WatermarkPropertyEditService>();
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "other-info", LogoScalePercent = -40m }],
        };

        var edit = service.Apply(template, current, loaded.Capabilities, 1,
            new PropertyEditCommand(new LogoSizeKey(), new PercentageValue(30m), new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, edit.Status);
        Assert.Equal(30m, edit.CandidateEffectiveTemplate!.InfoBars.Single(bar => bar.Id == "bottom-info").LogoScalePercent);
        Assert.Equal(-40m, edit.CandidateEffectiveTemplate.InfoBars.Single(bar => bar.Id == "other-info").LogoScalePercent);
        Assert.Single(current.InfoBars);
        var reset = service.Apply(template, edit.CandidateOverrides!, loaded.Capabilities, 2,
            new PropertyEditCommand(new LogoSizeKey(), new SliderDefaultValue(), new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        Assert.Equal(12m, reset.CandidateEffectiveTemplate!.InfoBars.Single(bar => bar.Id == "bottom-info").LogoScalePercent);
        Assert.Equal(-40m, Assert.Single(reset.CandidateOverrides!.InfoBars).LogoScalePercent);
        Assert.Equal(PropertyEditStatus.NoChange, service.Apply(template, reset.CandidateOverrides, loaded.Capabilities, 3,
            new PropertyEditCommand(new LogoSizeKey(), new SliderDefaultValue(), new WatermarkPropertyTarget("bottom-info"))).Status);
    }

    [Theory]
    [InlineData(-75)]
    [InlineData(0)]
    [InlineData(75)]
    public void Signed_overrides_round_trip_and_keep_zero_distinct_from_inheritance(int percent) {
        using var services = CreateServices();
        var loaded = Load(services);
        var root = Root(loaded.Template);
        root["infoBars"]![0]!["logoScalePercent"] = 12;
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());
        var overrides = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride { InfoBarId = "bottom-info", LogoScalePercent = percent }],
        };
        var serializer = new UserTemplateSerializer();
        var document = serializer.Create(Guid.NewGuid().ToString("N"), "Signed scale", template.Id,
            template, loaded.Capabilities, BuiltInTemplateDefaults.Standard, overrides,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

        var saved = serializer.Deserialize(serializer.Serialize(document));

        Assert.Equal((decimal)percent, Assert.Single(saved.SavedOverrides.InfoBars).LogoScalePercent);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(overrides, saved.SavedOverrides));
        Assert.False(RuntimeTemplateOverridesComparer.AreEqual(overrides, new RuntimeTemplateOverrides()));
        Assert.Equal((decimal)percent, Assert.Single(services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(saved.BaseTemplateSnapshot, saved.SavedOverrides).InfoBars).LogoScalePercent);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Legacy_templates_keep_per_logo_heights_and_previous_absolute_percentages(int version) {
        using var services = CreateServices();
        var root = Root(Load(services).Template);
        root["formatVersion"] = version;
        root["canvas"]!.AsObject().Remove("infoBarSizeReference");
        var bar = root["infoBars"]![0]!;
        bar.AsObject().Remove("logoScalePercent");
        bar.AsObject().Remove("autoForeground");
        foreach (var connector in bar["items"]!.AsArray().Where(item => item!["type"]!.GetValue<string>() == "connector")) {
            connector!["color"] = "#FF000000";
        }
        foreach (var item in bar["items"]!.AsArray().Where(item => item!["type"]!.GetValue<string>() == "logo")) {
            item!["logoHeightLogical"] = item["id"]!.GetValue<string>() == "primary-logo" ? 70 : 50;
        }
        var serializer = new TemplateJsonSerializer();
        var template = serializer.Deserialize(root.ToJsonString());

        Assert.Empty(new WatermarkTemplateValidator().Validate(template));
        Assert.DoesNotContain("logoScalePercent", serializer.Serialize(template));
        var baseline = Compose(services, template, new RuntimeTemplateOverrides());
        var half = Compose(services, template, new RuntimeTemplateOverrides { LogoSizePercent = 50m });
        var hidden = Compose(services, template, new RuntimeTemplateOverrides { LogoSizePercent = 0m });
        var original = Assert.Single(baseline.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
        var scaled = Assert.Single(half.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
        Assert.Equal(original.Bounds.Height / 2d, scaled.Bounds.Height, 8);
        Assert.Empty(hidden.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeLogoInfoBarItem>());
    }

    [Theory]
    [InlineData(-76)]
    [InlineData(76)]
    [InlineData(0.5)]
    public void Template_scale_rejects_invalid_percentages(double percent) {
        using var services = CreateServices();
        var root = Root(Load(services).Template);
        root["infoBars"]![0]!["logoScalePercent"] = percent;
        var template = new TemplateJsonSerializer().Deserialize(root.ToJsonString());

        Assert.Contains(new WatermarkTemplateValidator().Validate(template), error => error.Path.EndsWith(".logoScalePercent", StringComparison.Ordinal));
    }

    [Fact]
    public void New_templates_inherit_zero_and_reject_per_item_legacy_heights() {
        using var services = CreateServices();
        var root = Root(Load(services).Template);
        root["infoBars"]![0]!.AsObject().Remove("logoScalePercent");
        var serializer = new TemplateJsonSerializer();
        var template = serializer.Deserialize(root.ToJsonString());
        Assert.Equal(0m, Assert.Single(services.GetRequiredService<EffectiveTemplateBuilder>().Build(template).InfoBars).LogoScalePercent);

        root["infoBars"]![0]!["items"]![0]!["logoHeightLogical"] = 70;
        Assert.Contains(new WatermarkTemplateValidator().Validate(serializer.Deserialize(root.ToJsonString())),
            error => error.Path.EndsWith(".logoHeightLogical", StringComparison.Ordinal));
    }

    [Fact]
    public void Unknown_or_item_scoped_targets_cannot_change_logo_scale() {
        using var services = CreateServices();
        var loaded = Load(services);
        var service = services.GetRequiredService<WatermarkPropertyEditService>();
        foreach (var target in new[] { new WatermarkPropertyTarget("missing"), new WatermarkPropertyTarget("bottom-info", "primary-logo") }) {
            var result = service.Apply(loaded.Template, new RuntimeTemplateOverrides(), loaded.Capabilities, 1,
                new PropertyEditCommand(new LogoSizeKey(), new PercentageValue(10m), target));
            Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        }
    }

    private static NativeCompositionPlan Compose(ServiceProvider services, WatermarkTemplate template, RuntimeTemplateOverrides overrides) {
        var source = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(1000, 600), null, new ImageMetadata { CameraMake = "NIKON" });
        return services.GetRequiredService<NativeRenderRequestBuilder>().CreatePreviewCompositionWithDiagnostics(
            services.GetRequiredService<EffectiveTemplateBuilder>().Build(template, overrides), source).Composition;
    }

    private static JsonNode Root(WatermarkTemplate template) => JsonNode.Parse(new TemplateJsonSerializer().Serialize(template))!;

    private static TemplateLoadResult Load(ServiceProvider services) => services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
        Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "card_frame", "template.json"));

    private static ServiceProvider CreateServices() => new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
}
