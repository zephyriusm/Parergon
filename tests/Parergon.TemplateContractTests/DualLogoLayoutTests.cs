using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class DualLogoLayoutTests {
    private static readonly string[] TemplateNames = ["classic_camera", "card_frame", "bury_frame"];

    public static IEnumerable<object[]> TemplateAnchors =>
        from template in TemplateNames
        from column in new[] { "left", "center", "right" }
        select new object[] { template, column };

    public static IEnumerable<object[]> TemplatesAndHiddenSlots =>
        from template in TemplateNames
        from slot in new[] { 1, 2 }
        select new object[] { template, slot };

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    public void Editable_slots_render_logo_two_connector_logo_one_without_overlap(string templateName) {
        using var services = CreateServices();
        var template = Load(services, templateName);
        var serializer = new TemplateJsonSerializer();
        var original = serializer.Serialize(template);

        var plan = Compose(services, template);

        AssertLogoSequence(plan);
        Assert.Equal(original, serializer.Serialize(template));
    }

    [Theory]
    [MemberData(nameof(TemplateAnchors))]
    public void Slot_sequence_is_independent_of_left_center_or_right_anchor(string templateName, string column) {
        using var services = CreateServices();
        var template = Copy(Load(services, templateName), items => {
            foreach (var item in items.Where(item => IsLogoGroupItem(item!))) {
                item!["column"] = column;
            }
            if (templateName == "classic_camera" && column == "left") {
                // The original left text rows are separate rowSpan=1 groups.
                // Move them away so this fixture isolates logo anchor ordering.
                foreach (var item in items.Where(item => GetId(item!) is "lens-model" or "camera-model")) {
                    item!["column"] = "center";
                }
            }
            // Deliberately reverse the saved slot orders. Public slot identity,
            // rather than JSON ordering or anchor direction, defines the group.
            items.Single(item => GetId(item!) == "primary-logo")!["order"] = 900;
            items.Single(item => GetId(item!) == "secondary-logo")!["order"] = 800;
        });

        AssertLogoSequence(Compose(services, template));
    }

    [Fact]
    public void Classic_camera_keeps_both_logos_before_the_divider_and_the_two_metadata_lines() {
        using var services = CreateServices();
        var plan = Compose(services, Load(services, "classic_camera"));
        AssertLogoSequence(plan);
        var logoOne = Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");
        var divider = Assert.Single(plan.Items.OfType<NativeDividerInfoBarItem>(), item => item.Id == "metadata-divider");
        var parameters = Assert.Single(plan.Items.OfType<NativeTextInfoBarItem>(), item => item.Id == "shooting-params");
        var time = Assert.Single(plan.Items.OfType<NativeTextInfoBarItem>(), item => item.Id == "shoot-time");

        AssertBefore(logoOne, divider);
        AssertBefore(divider, parameters);
        AssertBefore(divider, time);
        Assert.True(parameters.Bounds.Y + parameters.Bounds.Height <= time.Bounds.Y + 0.000001d);
        Assert.True(parameters.Bounds.X < time.Bounds.X + time.Bounds.Width);
        Assert.True(time.Bounds.X < parameters.Bounds.X + parameters.Bounds.Width);
    }

    [Fact]
    public void Oversized_fixed_metadata_preserves_the_logo_group_positions_before_clipping() {
        using var services = CreateServices();
        var template = Copy(Load(services, "classic_camera"), items => {
            var metadata = items.Single(item => GetId(item!) == "shooting-metadata")!;
            var parameters = metadata["items"]!.AsArray()
                .Single(item => GetId(item!) == "shooting-params")!;
            parameters["content"]!["segments"] = new JsonArray(new JsonObject {
                ["type"] = "literal", ["value"] = new string('W', 256),
            });
        });

        var plan = Compose(services, template);
        var parameters = Assert.Single(plan.Items.OfType<NativeTextInfoBarItem>(), item => item.Id == "shooting-params");
        var logoTwo = Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "secondary-logo");
        var connector = Assert.Single(plan.Items.OfType<NativeConnectorInfoBarItem>(), item => item.Id == "logo-connector");
        var logoOne = Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");

        Assert.True(parameters.Bounds.Width > parameters.ClipBounds.Width);
        Assert.True(logoTwo.Bounds.X < logoTwo.ClipBounds.X);
        AssertBefore(logoTwo, connector);
        AssertBefore(connector, logoOne);
    }

    [Theory]
    [MemberData(nameof(TemplatesAndHiddenSlots))]
    public void Setting_either_logo_to_none_hides_the_connector_without_reserving_space(string templateName, int hiddenSlot) {
        using var services = CreateServices();
        var template = Load(services, templateName);
        var hiddenId = hiddenSlot == 1 ? "primary-logo" : "secondary-logo";
        var logoOne = hiddenSlot == 1 ? LogoSource.None : LogoSource.Registered("brand.nikon");
        var logoTwo = hiddenSlot == 2 ? LogoSource.None : LogoSource.Registered("brand.sony.alpha");
        var actual = Compose(services, template, logoOne, logoTwo);
        var withoutHiddenItems = Copy(template, items => RemoveItems(items, hiddenId, "logo-connector"));
        var expected = Compose(services, withoutHiddenItems, logoOne, logoTwo);

        Assert.DoesNotContain(actual.Items, item => item.Id == hiddenId || item.Id == "logo-connector");
        var remaining = Assert.Single(actual.Items.OfType<NativeLogoInfoBarItem>());
        Assert.Equal(hiddenSlot == 1 ? "brand.sony.alpha" : "brand.nikon", remaining.Logo.AssetId);
        AssertSameGeometry(expected, actual);
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    public void Both_none_removes_the_entire_logo_group_without_reserving_space(string templateName) {
        using var services = CreateServices();
        var template = Load(services, templateName);
        var actual = Compose(services, template, LogoSource.None, LogoSource.None);
        var withoutLogoGroup = Copy(template, items => {
            RemoveItems(items, "primary-logo", "secondary-logo", "logo-connector");
            if (templateName == "classic_camera") {
                RemoveItems(items, "metadata-divider");
            }
        });
        var expected = Compose(services, withoutLogoGroup, LogoSource.None, LogoSource.None);

        Assert.Empty(actual.Items.OfType<NativeLogoInfoBarItem>());
        Assert.DoesNotContain(actual.Items, item => item.Id == "logo-connector");
        AssertSameGeometry(expected, actual);
    }

    [Theory]
    [InlineData("classic_camera")]
    [InlineData("card_frame")]
    [InlineData("bury_frame")]
    public void Hiding_the_connector_leaves_the_normal_gap_between_both_logos(string templateName) {
        using var services = CreateServices();
        var template = Load(services, templateName);
        var actual = Compose(services, template, connectorActive: false);
        var withoutConnector = Copy(template, items => RemoveItems(items, "logo-connector"));
        var expected = Compose(services, withoutConnector);
        var logoTwo = Assert.Single(actual.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "secondary-logo");
        var logoOne = Assert.Single(actual.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>().Build(template, Overrides(template));
        var placement = Assert.Single(services.GetRequiredService<TemplateGeometryResolver>()
            .Resolve(effective, new RasterImageSize(1000, 600)).InfoBarPlacements);
        var expectedGap = (double)Assert.Single(template.InfoBars).ItemGapLogical * placement.LocalScale;

        Assert.DoesNotContain(actual.Items, item => item.Id == "logo-connector");
        Assert.Equal(expectedGap, logoOne.Bounds.X - Right(logoTwo), 6);
        AssertSameGeometry(expected, actual);
    }

    private static void AssertLogoSequence(NativeInfoBarPlan plan) {
        var logoTwo = Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "secondary-logo");
        var connector = Assert.Single(plan.Items.OfType<NativeConnectorInfoBarItem>(), item => item.Id == "logo-connector");
        var logoOne = Assert.Single(plan.Items.OfType<NativeLogoInfoBarItem>(), item => item.Id == "primary-logo");

        Assert.Equal("brand.sony.alpha", logoTwo.Logo.AssetId);
        Assert.Equal("brand.nikon", logoOne.Logo.AssetId);
        Assert.Equal("×", connector.Symbol);
        AssertBefore(logoTwo, connector);
        AssertBefore(connector, logoOne);
        var group = new[] { logoTwo.Id, connector.Id, logoOne.Id };
        Assert.DoesNotContain(plan.Items, item => !group.Contains(item.Id)
            && item.Bounds.X < Right(logoOne) && Right(item) > logoTwo.Bounds.X
            && item.Bounds.Y < logoOne.Bounds.Y + logoOne.Bounds.Height
            && item.Bounds.Y + item.Bounds.Height > logoOne.Bounds.Y);
    }

    private static void AssertBefore(NativeInfoBarItem left, NativeInfoBarItem right) =>
        Assert.True(Right(left) <= right.Bounds.X + 0.000001d,
            $"'{left.Id}' must precede '{right.Id}' without overlap: {left.Bounds}, {right.Bounds}.");

    private static double Right(NativeInfoBarItem item) => item.Bounds.X + item.Bounds.Width;

    private static void AssertSameGeometry(NativeInfoBarPlan expected, NativeInfoBarPlan actual) {
        var expectedItems = expected.Items.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        var actualItems = actual.Items.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedItems.Select(item => item.Id), actualItems.Select(item => item.Id));
        for (var index = 0; index < expectedItems.Length; index++) {
            Assert.Equal(expectedItems[index].Bounds, actualItems[index].Bounds);
            Assert.Equal(expectedItems[index].ClipBounds, actualItems[index].ClipBounds);
        }
    }

    private static NativeInfoBarPlan Compose(ServiceProvider services, WatermarkTemplate template,
        LogoSource? logoOne = null, LogoSource? logoTwo = null, bool connectorActive = true) {
        var effective = services.GetRequiredService<EffectiveTemplateBuilder>()
            .Build(template, Overrides(template, logoOne, logoTwo, connectorActive));
        var source = new LoadedImage(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
            ImageFileFormat.Png, new RasterImageSize(1000, 600), null, new ImageMetadata {
                CameraMake = "NIKON", CameraModel = "Z6", LensModel = "50mm",
                FocalLengthMillimeters = 50, Aperture = 2.8, ShutterSpeedSeconds = 0.004m,
                Iso = 100, DateTimeOriginal = new DateTime(2025, 1, 2, 3, 4, 0),
            });
        return Assert.Single(services.GetRequiredService<NativeRenderRequestBuilder>()
            .CreatePreviewCompositionWithDiagnostics(effective, source).Composition.InfoBarPlacements);
    }

    private static RuntimeTemplateOverrides Overrides(WatermarkTemplate template,
        LogoSource? logoOne = null, LogoSource? logoTwo = null, bool connectorActive = true) {
        var infoBar = Assert.Single(template.InfoBars);
        var logos = new List<LogoSourceRuntimeOverride>();
        if (infoBar.Items.Any(item => item.Id == "primary-logo")) {
            logos.Add(new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1, InfoBarId = infoBar.Id, ItemId = "primary-logo",
                Source = logoOne ?? LogoSource.Registered("brand.nikon"),
            });
        }
        if (infoBar.Items.Any(item => item.Id == "secondary-logo")) {
            logos.Add(new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = infoBar.Id, ItemId = "secondary-logo",
                Source = logoTwo ?? LogoSource.Registered("brand.sony.alpha"),
            });
        }
        return new RuntimeTemplateOverrides {
            Logos = logos,
            InfoBars = infoBar.Items.Any(item => item.Id == "logo-connector")
                ? [new InfoBarRuntimeOverride {
                    InfoBarId = infoBar.Id,
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "logo-connector", Active = connectorActive, ConnectorText = "×",
                    }],
                }]
                : [],
        };
    }

    private static WatermarkTemplate Copy(WatermarkTemplate template, Action<JsonArray> editItems) {
        var serializer = new TemplateJsonSerializer();
        var document = JsonNode.Parse(serializer.Serialize(template))!;
        editItems(document["infoBars"]![0]!["items"]!.AsArray());
        return serializer.Deserialize(document.ToJsonString());
    }

    private static void RemoveItems(JsonArray items, params string[] ids) {
        foreach (var item in items.Where(item => ids.Contains(GetId(item!))).ToArray()) {
            items.Remove(item);
        }
    }

    private static bool IsLogoGroupItem(JsonNode item) =>
        GetId(item) is "primary-logo" or "secondary-logo" or "logo-connector";

    private static string GetId(JsonNode item) => item["id"]!.GetValue<string>();

    private static WatermarkTemplate Load(ServiceProvider services, string templateName) =>
        services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", templateName, "template.json")).Template;

    private static ServiceProvider CreateServices() => new ServiceCollection().AddWatermarkApplication()
        .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null)).BuildServiceProvider();
}
