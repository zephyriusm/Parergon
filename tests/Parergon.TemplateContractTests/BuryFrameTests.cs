using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BuryFrameTests {
    private readonly WatermarkTemplateValidator _validator = new();
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly TemplateGeometryResolver _geometryResolver = new();

    [Fact]
    public void PresetResolvesTwoEditableTextTargetsAndTheClassicFrameControls() {
        var loaded = LoadBury();
        var content = loaded.Capabilities.Where(capability => capability.PropertyKey is ContentSourceKey).ToArray();

        Assert.Equal("bury-frame", loaded.Template.Id);
        Assert.Equal(["camera-make", "shooting-params"], content.Select(capability => capability.Target!.ItemId));
        Assert.Equal(["Primary", "Details"], content.Select(capability => capability.DisplayName));
        Assert.All(content, capability => {
            Assert.True(capability.Editable);
            Assert.True(capability.AllowLiteralText);
            Assert.Contains(MetadataFieldNames.CameraMake, capability.AllowedMetadataFields!);
            Assert.Equal(CapabilityItemKind.Text, capability.Target!.ItemKind);
            Assert.Null(capability.Target.CombinationItemId);
        });
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo1, out _));
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo2, out _));
        Assert.All(loaded.Capabilities, capability => Assert.NotNull(capability.Target));
        foreach (var key in new WatermarkPropertyKey[] {
            new InfoBarPositionKey(), new InfoBarSizeKey(), new SidebarWidthKey(),
            new BackgroundModeKey(), new BackgroundBlurKey(), new BackgroundShadowKey(),
        }) {
            Assert.True(Assert.Single(loaded.Capabilities, capability => capability.PropertyKey == key).Editable);
        }
    }

    [Theory]
    [InlineData("NIKON CORPORATION", "Nikon", "brand.nikon")]
    [InlineData("SONY", "Sony", "brand.sony-alpha")]
    [InlineData("CANON INC.", "Canon", "brand.canon")]
    public void ManufacturerAndLogoShareTheCenteredFirstRowAboveCenteredShootingParameters(
        string make, string name, string assetId) {
        var effective = BuildEffective();
        var plan = BuildPlan(effective, new RasterImageSize(2000, 1500), ShootingMetadata(make));
        var logo = Assert.Single(plan.Items.OfType<ResolvedLogoInfoBarItem>());
        var manufacturer = Assert.IsType<ResolvedTextInfoBarItem>(plan.Items.Single(item => item.Id == "camera-make"));
        var parameters = Assert.IsType<ResolvedTextInfoBarItem>(plan.Items.Single(item => item.Id == "shooting-params"));

        Assert.Equal(3, plan.Items.Count);
        Assert.Equal(assetId, logo.Logo.AssetId);
        Assert.Equal(name, manufacturer.Text);
        Assert.Equal("50mm f/2.8 1/125s ISO400", parameters.Text);
        Assert.Equal(manufacturer.FontPath, parameters.FontPath);
        Assert.Equal(manufacturer.FontSizePx, parameters.FontSizePx);
        Assert.True(logo.Bounds.X + logo.Bounds.Width < manufacturer.Bounds.X);
        Assert.True(manufacturer.Bounds.Y + manufacturer.Bounds.Height <= parameters.Bounds.Y);
        AssertCentered(plan, "primary-logo", "camera-make");
        AssertCentered(plan, "shooting-params");
    }

    [Theory]
    [InlineData(2000, 1000, 60, 100, 80, 120)]
    [InlineData(1000, 2000, 60, 200, 80, 240)]
    [InlineData(2000, 2000, 60, 200, 80, 240)]
    [InlineData(2005, 997, 60, 100, 80, 120)]
    public void GeometryUsesDistinctPresetThicknessesWithTheSamePhotoAndAxisSizing(
        int width, int height, int classicBorder, int classicInfoHeight, int buryBorder, int buryInfoHeight) {
        var sourceSize = new RasterImageSize(width, height);
        var classic = _serializer.Deserialize(File.ReadAllText(TemplatePath("classic_camera")));
        var classicGeometry = _geometryResolver.Resolve(new EffectiveTemplateBuilder(_validator).Build(classic), sourceSize);
        var effective = BuildEffective();
        var geometry = _geometryResolver.Resolve(effective, sourceSize);

        // Both presets preserve the photo and axis sizing; their contracts use 3%/10% and 4%/12%, respectively.
        AssertPresetGeometry(classicGeometry, classicBorder, classicInfoHeight);
        AssertPresetGeometry(geometry, buryBorder, buryInfoHeight);
        Assert.NotEqual(classicGeometry.CanvasSize, geometry.CanvasSize);
        Assert.NotEqual(classicGeometry.ImageBounds, geometry.ImageBounds);
        Assert.Equal(geometry.CanvasSize, _geometryResolver.ResolveCanvasSize(effective, sourceSize));
        Assert.Equal(1d, Assert.Single(geometry.InfoBarPlacements).LocalScale);

        void AssertPresetGeometry(ResolvedTemplateGeometry candidate, int border, int infoHeight) {
            var canvasHeight = height + border + infoHeight;
            Assert.Equal(new RasterImageSize(width + 2 * border, canvasHeight), candidate.CanvasSize);
            Assert.Equal(new PixelRect(border, border, width, height), candidate.ImageBounds);
            Assert.Equal(new PixelRect(border, 0, width, border), candidate.Top.Bounds);
            Assert.Equal(new PixelRect(0, 0, border, canvasHeight), candidate.Left.Bounds);
            Assert.Equal(new PixelRect(width + border, 0, border, canvasHeight), candidate.Right.Bounds);
            Assert.Equal(new PixelRect(border, height + border, width, infoHeight), candidate.Bottom.Bounds);
        }
    }

    [Fact]
    public void DefaultBackgroundBecomesAnImageBlurInTheNativeComposition() {
        var effective = BuildEffective();
        var builder = new NativeRenderRequestBuilder(CreatePlanBuilder(), _geometryResolver, new VisualScaleResolver());
        var source = new LoadedImage("sample.png", ImageFileFormat.Png,
            new RasterImageSize(2000, 1500), null, ShootingMetadata("NIKON"));
        var request = builder.Create(effective, source, new NativeOutputImage("bury-frame.png", NativeImageFormat.Png));

        Assert.Equal(NativeBackgroundMode.Image, request.Composition.Background.Mode);
        Assert.Equal(0.5d, request.Composition.Background.BlurIntensity);
        Assert.Equal(_geometryResolver.Resolve(effective, source.PixelSize).ImageBounds,
            request.Composition.Layout.ImageBounds);
        Assert.Equal(3, Assert.Single(request.Composition.InfoBarPlacements).Items.Count);
    }

    [Fact]
    public void OptionalSecondLogoAndConnectorRemainTogetherInTheCenteredFirstRow() {
        var effective = BuildEffective(new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo2, InfoBarId = "bottom-info", ItemId = "secondary-logo",
                Source = LogoSource.Registered("brand.sony-alpha"),
            }],
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true }],
            }],
        });
        var plan = BuildPlan(effective, new RasterImageSize(2000, 1500), ShootingMetadata("NIKON"));
        var firstRow = plan.Items.Where(item => item.Id != "shooting-params").OrderBy(item => item.Bounds.X).ToArray();

        Assert.Equal(["primary-logo", "logo-connector", "secondary-logo", "camera-make"],
            firstRow.Select(item => item.Id));
        Assert.Equal("brand.sony-alpha", Assert.IsType<ResolvedLogoInfoBarItem>(firstRow[2]).Logo.AssetId);
        Assert.Equal("×", Assert.Single(plan.Items.OfType<ResolvedConnectorInfoBarItem>()).Symbol);
        AssertCentered(plan, firstRow.Select(item => item.Id).ToArray());
        AssertCentered(plan, "shooting-params");
        var parameters = plan.Items.Single(item => item.Id == "shooting-params");
        Assert.All(firstRow, item => Assert.True(item.Bounds.Y + item.Bounds.Height <= parameters.Bounds.Y));
    }

    [Fact]
    public void MissingMetadataHidesBothTextItemsAndCentersTheFallbackLogo() {
        var plan = BuildPlan(BuildEffective(), new RasterImageSize(2000, 1500), new ImageMetadata());
        var logo = Assert.IsType<ResolvedLogoInfoBarItem>(Assert.Single(plan.Items));

        Assert.Equal("brand.nikon", logo.Logo.AssetId);
        AssertCentered(plan, "primary-logo");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Unlisted Maker", "Unlisted Maker")]
    public void PartialMetadataOmitsMissingParametersAndUsesTheFallbackForUnmatchedManufacturers(
        string? make, string? manufacturerName) {
        var plan = BuildPlan(BuildEffective(), new RasterImageSize(2000, 1500), new ImageMetadata {
            CameraMake = make, Aperture = 2.8, Iso = 400,
        });
        var logo = Assert.Single(plan.Items.OfType<ResolvedLogoInfoBarItem>());
        var parameters = Assert.IsType<ResolvedTextInfoBarItem>(plan.Items.Single(item => item.Id == "shooting-params"));

        Assert.Equal("brand.nikon", logo.Logo.AssetId);
        Assert.Equal("f/2.8 ISO400", parameters.Text);
        AssertCentered(plan, "shooting-params");
        if (manufacturerName is null) {
            Assert.DoesNotContain(plan.Items, item => item.Id == "camera-make");
            AssertCentered(plan, "primary-logo");
        }
        else {
            Assert.Equal(manufacturerName,
                Assert.IsType<ResolvedTextInfoBarItem>(plan.Items.Single(item => item.Id == "camera-make")).Text);
            AssertCentered(plan, "primary-logo", "camera-make");
        }
    }

    private TemplateLoadResult LoadBury() => new TemplateLoader(_serializer, _validator)
        .LoadWithCapabilities(TemplatePath("bury_frame"));

    private EffectiveTemplate BuildEffective(RuntimeTemplateOverrides? overrides = null) =>
        new EffectiveTemplateBuilder(_validator).Build(LoadBury().Template, overrides);

    private BuryPlan BuildPlan(EffectiveTemplate effective, RasterImageSize sourceSize, ImageMetadata metadata) {
        var geometry = _geometryResolver.Resolve(effective, sourceSize);
        var plan = Assert.Single(CreatePlanBuilder().CreateContentPlans(effective, geometry.InfoBarPlacements,
            metadata, new VisualScaleResolver().Resolve(sourceSize)).Plans);
        return new BuryPlan(plan.Items, Assert.Single(geometry.InfoBarPlacements).Bounds);
    }

    private static InfoBarPlanBuilder CreatePlanBuilder() {
        var registry = new LogoRegistry();
        return new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), new StubTextMeasurementService());
    }

    private static ImageMetadata ShootingMetadata(string make) => new() {
        CameraMake = make, FocalLengthMillimeters = 50, Aperture = 2.8,
        ShutterSpeedSeconds = 1m / 125m, Iso = 400,
    };

    private static void AssertCentered(BuryPlan plan, params string[] ids) {
        var items = plan.Items.Where(item => ids.Contains(item.Id)).ToArray();
        Assert.Equal(ids.Length, items.Length);
        var left = items.Min(item => item.Bounds.X);
        var right = items.Max(item => item.Bounds.X + item.Bounds.Width);
        Assert.Equal(plan.Bounds.X + plan.Bounds.Width / 2d, (left + right) / 2d, 10);
    }

    private static string TemplatePath(string folder) =>
        Path.Combine(AppContext.BaseDirectory, "templates", folder, "template.json");

    private sealed record BuryPlan(IReadOnlyList<ResolvedInfoBarItem> Items, PixelRect Bounds);
}
