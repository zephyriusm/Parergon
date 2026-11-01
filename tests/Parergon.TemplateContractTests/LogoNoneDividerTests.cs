using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoNoneDividerTests {
    [Fact]
    public void Both_none_removes_the_reserved_divider_and_its_layout_space() {
        using var services = CreateServices();
        var template = Load(services);
        var actual = Compose(services, template, LogoSource.None, LogoSource.None);
        var withoutLogoGroup = Copy(template, items => RemoveItems(items,
            "primary-logo", "secondary-logo", "logo-connector", "metadata-divider"));
        var expected = Compose(services, withoutLogoGroup, LogoSource.None, LogoSource.None);

        Assert.DoesNotContain(actual.Items, item => item.Id is "metadata-divider" or "logo-connector");
        Assert.Empty(actual.Items.OfType<NativeLogoInfoBarItem>());
        Assert.Equal(expected.Items.Select(item => (item.Id, item.Bounds, item.ClipBounds)),
            actual.Items.Select(item => (item.Id, item.Bounds, item.ClipBounds)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Either_visible_logo_keeps_the_metadata_divider(int visibleSlot) {
        using var services = CreateServices();
        var plan = Compose(services, Load(services),
            visibleSlot == 1 ? LogoSource.Registered("brand.nikon") : LogoSource.None,
            visibleSlot == 2 ? LogoSource.Registered("brand.nikon") : LogoSource.None);

        Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>());
        Assert.Single(plan.Items, item => item.Id == "metadata-divider");
        Assert.DoesNotContain(plan.Items, item => item.Id == "logo-connector");
    }

    [Fact]
    public void An_unresolved_registered_logo_also_hides_its_metadata_divider() {
        using var services = CreateServices();
        var plan = Compose(services, Load(services), LogoSource.Registered("brand.missing"), LogoSource.None);

        Assert.Empty(plan.Items.OfType<NativeLogoInfoBarItem>());
        Assert.DoesNotContain(plan.Items, item => item.Id is "metadata-divider" or "logo-connector");
    }

    [Fact]
    public void An_auto_logo_with_no_make_keeps_the_divider_when_the_fallback_resolves() {
        using var services = CreateServices();
        var plan = Compose(services, Load(services), LogoSource.Auto, LogoSource.None, cameraMake: null);

        Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Logo.AssetId == "brand.nikon");
        Assert.Single(plan.Items, item => item.Id == "metadata-divider");
        Assert.DoesNotContain(plan.Items, item => item.Id == "logo-connector");
    }

    [Fact]
    public void A_template_without_logo_slots_keeps_its_independent_metadata_divider() {
        using var services = CreateServices();
        var template = Copy(Load(services), items => RemoveItems(items,
            "primary-logo", "secondary-logo", "logo-connector"));
        var plan = Compose(services, template, LogoSource.None, LogoSource.None);

        Assert.Single(plan.Items, item => item.Id == "metadata-divider");
    }

    [Fact]
    public void A_decorative_divider_in_the_same_group_stays_visible() {
        using var services = CreateServices();
        var template = Copy(Load(services), items =>
            Find(items, "metadata-divider")["id"] = "decorative-divider");
        var plan = Compose(services, template, LogoSource.None, LogoSource.None);

        Assert.Single(plan.Items, item => item.Id == "decorative-divider");
    }

    [Theory]
    [InlineData("column")]
    [InlineData("row")]
    [InlineData("rowSpan")]
    public void A_divider_outside_the_declared_logo_group_stays_visible(string field) {
        using var services = CreateServices();
        var template = Copy(Load(services), items => {
            var divider = Find(items, "metadata-divider");
            if (field == "column") {
                divider[field] = "center";
            }
            else {
                divider[field] = 1;
                divider["rowSpan"] = 1;
            }
        });
        var plan = Compose(services, template, LogoSource.None, LogoSource.None);

        Assert.Single(plan.Items, item => item.Id == "metadata-divider");
    }

    [Fact]
    public void A_visible_logo_in_another_group_does_not_keep_the_empty_groups_divider() {
        using var services = CreateServices();
        var template = Copy(Load(services), items => Find(items, "secondary-logo")["column"] = "center");
        var plan = Compose(services, template, LogoSource.None, LogoSource.Registered("brand.nikon"));

        Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "secondary-logo");
        Assert.DoesNotContain(plan.Items, item => item.Id is "metadata-divider" or "logo-connector");
    }

    private static NativeInfoBarPlan Compose(ServiceProvider services, WatermarkTemplate template,
        LogoSource logoOne, LogoSource logoTwo, string? cameraMake = "NIKON") {
        var infoBar = Assert.Single(template.InfoBars);
        var sources = new List<LogoSourceRuntimeOverride>();
        foreach (var (id, slot, source) in new[] {
            ("primary-logo", LogoSlot.Logo1, logoOne), ("secondary-logo", LogoSlot.Logo2, logoTwo),
        }) {
            if (infoBar.Items.Any(item => item.Id == id)) {
                sources.Add(new LogoSourceRuntimeOverride {
                    Slot = slot, InfoBarId = infoBar.Id, ItemId = id, Source = source,
                });
            }
        }
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(template,
            new RuntimeTemplateOverrides { Logos = sources });
        var image = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(1000, 600), null, new ImageMetadata {
                CameraMake = cameraMake, CameraModel = "Z6", LensModel = "50mm",
                FocalLengthMillimeters = 50, Aperture = 2.8, ShutterSpeedSeconds = 0.004m,
                Iso = 100, DateTimeOriginal = new DateTime(2025, 1, 2, 3, 4, 0),
            });
        return Assert.Single(services.GetRequiredService<NativeRenderRequestBuilder>()
            .CreatePreviewCompositionWithDiagnostics(effective, image).Composition.InfoBarPlacements);
    }

    private static WatermarkTemplate Copy(WatermarkTemplate template, Action<JsonArray> editItems) {
        var serializer = new TemplateJsonSerializer();
        var document = JsonNode.Parse(serializer.Serialize(template))!;
        editItems(document["infoBars"]![0]!["items"]!.AsArray());
        return serializer.Deserialize(document.ToJsonString());
    }

    private static JsonNode Find(JsonArray items, string id) =>
        items.Single(item => item!["id"]!.GetValue<string>() == id)!;

    private static void RemoveItems(JsonArray items, params string[] ids) {
        foreach (var item in items.Where(item => ids.Contains(item!["id"]!.GetValue<string>())).ToArray()) {
            items.Remove(item);
        }
    }

    private static WatermarkTemplate Load(ServiceProvider services) =>
        services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json")).Template;

    private static ServiceProvider CreateServices() =>
        new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
}
