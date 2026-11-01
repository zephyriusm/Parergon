using System.Text.Json.Nodes;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class CardFrameTests {
    private readonly WatermarkTemplateValidator _validator = new();
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly TemplateGeometryResolver _geometryResolver = new();

    [Fact]
    public void PresetExposesEditableBrandTextAndBothLogoSlotsAtTheBottom() {
        var loaded = LoadCard();
        var content = Assert.Single(loaded.Capabilities, capability => capability.PropertyKey is ContentSourceKey);

        Assert.True(content.Editable);
        Assert.Contains(MetadataFieldNames.CameraMake, content.AllowedMetadataFields!);
        Assert.True(content.AllowLiteralText);
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo1, out _));
        Assert.True(LogoSlotResolver.TryResolve(loaded.Template, LogoSlot.Logo2, out _));
        Assert.DoesNotContain(loaded.Capabilities, capability => capability.PropertyKey is InfoBarPositionKey);
        Assert.Equal(FrameSideType.InfoBar, loaded.Template.Frame.Bottom.Type);
    }

    [Fact]
    public void ContentPickerExposesTheManufacturerAsAnEditableNamedField() {
        var loaded = LoadCard();
        var overrides = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(_validator).Build(loaded.Template, overrides);
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, overrides, loaded.Capabilities);
        var slot = Assert.Single(Assert.Single(editor.InfoBars).Slots);
        var option = Assert.Single(slot.PickerOptions,
            candidate => candidate.Key == MetadataFieldNames.CameraMake);

        Assert.Equal("Camera Manufacturer", option.DisplayName);
        Assert.Equal("Camera Manufacturer", Assert.Single(slot.Tokens).DisplayName);
        option.ToggleFieldCommand.Execute(null);
        Assert.Empty(slot.Tokens);
        option.ToggleFieldCommand.Execute(null);
        Assert.Equal(MetadataFieldNames.CameraMake, Assert.Single(slot.Tokens).Source);
    }

    [Theory]
    [InlineData(2000, 1000, 60, 160)]
    [InlineData(1000, 2000, 60, 160)]
    [InlineData(2000, 2000, 60, 160)]
    [InlineData(2005, 997, 60, 160)]
    public void GeometryUsesThePhotoLongEdgeForAllFrameThicknesses(
        int width, int height, int border, int infoHeight) {
        var template = LoadCard().Template;
        var effective = new EffectiveTemplateBuilder(_validator).Build(template);
        var sourceSize = new RasterImageSize(width, height);
        var geometry = _geometryResolver.Resolve(effective, sourceSize);

        // The card preset uses 3% borders and an 8% long-edge bar, rounded to physical pixels.
        Assert.Equal(new RasterImageSize(width + 2 * border, height + border + infoHeight), geometry.CanvasSize);
        Assert.Equal(new PixelRect(border, border, width, height), geometry.ImageBounds);
        Assert.Equal(border, geometry.Top.Bounds.Height);
        Assert.Equal(border, geometry.Left.Bounds.Width);
        Assert.Equal(border, geometry.Right.Bounds.Width);
        Assert.Equal(new PixelRect(border, height + border, width, infoHeight), geometry.Bottom.Bounds);
        Assert.Equal(geometry.CanvasSize, _geometryResolver.ResolveCanvasSize(effective, sourceSize));
        Assert.Equal(geometry.CanvasSize, new TemplateLayoutCalculator().Calculate(template, sourceSize).CanvasSize);
        Assert.Equal(1d, Assert.Single(geometry.InfoBarPlacements).LocalScale);
    }

    [Fact]
    public void RuntimeSpacingUsesTheSameReferenceForCanvasAndContentScale() {
        var sourceSize = new RasterImageSize(2000, 1000);
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template,
            new RuntimeTemplateOverrides {
                InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 15m },
                SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 3m },
            });
        var geometry = _geometryResolver.Resolve(effective, sourceSize);
        var placement = Assert.Single(geometry.InfoBarPlacements);
        var plan = BuildPlan(effective, sourceSize, new ImageMetadata { CameraMake = "NIKON CORPORATION" });
        var logo = Assert.Single(plan.Items.OfType<ResolvedLogoInfoBarItem>());

        Assert.Equal(new RasterImageSize(2120, 1360), geometry.CanvasSize);
        Assert.Equal(geometry.CanvasSize, _geometryResolver.ResolveCanvasSize(effective, sourceSize));
        // At long edge 2000: default 8% = 160, runtime 15% = 300, local scale = 15/8.
        Assert.Equal(160, placement.DefaultThicknessPx);
        Assert.Equal(300, placement.ActualThicknessPx);
        Assert.Equal(1.875d, placement.LocalScale);
        var targetLogoHeight = 75d * 2d * placement.LocalScale;
        Assert.InRange(logo.Bounds.Height, targetLogoHeight - 1d, targetLogoHeight);
    }

    [Theory]
    [InlineData("NIKON CORPORATION", "Nikon", "brand.nikon")]
    [InlineData("SONY", "Sony", "brand.sony.simple")]
    [InlineData("CANON INC.", "Canon", "brand.canon")]
    public void DefaultLogoAndBoldFriendlyNameFormOneCenteredRow(string make, string name, string assetId) {
        var sourceSize = new RasterImageSize(1000, 500);
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template);
        var plan = BuildPlan(effective, sourceSize, new ImageMetadata { CameraMake = make });
        var logo = Assert.Single(plan.Items.OfType<ResolvedLogoInfoBarItem>());
        var text = Assert.Single(plan.Items.OfType<ResolvedTextInfoBarItem>());

        Assert.Equal(2, plan.Items.Count);
        Assert.Equal(assetId, logo.Logo.AssetId);
        Assert.Equal(name, text.Text);
        Assert.Equal("SourceHanSans-VF.otf.ttc", Path.GetFileName(text.FontPath));
        Assert.Equal(2 | (6 << 16), text.FontFaceIndex); // SC collection face 2, named Bold instance 6.
        Assert.InRange(logo.Bounds.Height, 0.5d, 75d);
        Assert.Equal(40d, text.FontSizePx, 10); // 30 pt * 96/72 at a 1000-pixel long edge.
        Assert.Equal(12d, text.Bounds.X - logo.Bounds.X - logo.Bounds.Width, 10);
        var contentBounds = new LogoContentBoundsReader().Read(logo.Logo);
        Assert.InRange(Math.Abs(logo.Bounds.Y + logo.Bounds.Height * contentBounds.Center
            - CenterY(text.Bounds)), 0d, 1d);
        Assert.True(logo.Bounds.Y >= logo.ClipBounds.Y);
        Assert.True(logo.Bounds.Y + logo.Bounds.Height <= logo.ClipBounds.Y + logo.ClipBounds.Height);
        AssertCentered(plan);
    }

    [Fact]
    public void EnabledSecondLogoAndConnectorStayInTheCenteredGroup() {
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template, OptionalLogoOverrides());
        var plan = BuildPlan(effective, new RasterImageSize(1000, 500),
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "NIKON" });

        Assert.Equal(["secondary-logo", "logo-connector", "primary-logo", "camera-model"],
            plan.Items.OrderBy(item => item.Bounds.X).Select(item => item.Id));
        Assert.Equal("brand.sony.alpha", plan.Items.OfType<ResolvedLogoInfoBarItem>()
            .Single(item => item.Id == "secondary-logo").Logo.AssetId);
        Assert.Equal("×", Assert.Single(plan.Items.OfType<ResolvedConnectorInfoBarItem>()).Symbol);
        AssertCentered(plan);
    }

    [Fact]
    public void MissingManufacturerHidesTextAndRecentersTheRemainingLogo() {
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template);
        var plan = BuildPlan(effective, new RasterImageSize(1000, 500), new ImageMetadata());

        Assert.IsType<ResolvedLogoInfoBarItem>(Assert.Single(plan.Items));
        Assert.Equal(80, plan.Bounds.Height);
        AssertCentered(plan);
    }

    [Fact]
    public void ZeroInfoBarSizeRemovesItsPlacementWithoutChangingThePhoto() {
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template,
            new RuntimeTemplateOverrides {
                InfoBarSize = new InfoBarSizeRuntimeOverride { InfoBarId = "bottom-info", Percent = 0m },
            });
        var geometry = _geometryResolver.Resolve(effective, new RasterImageSize(1000, 500));

        Assert.Equal(new RasterImageSize(1060, 530), geometry.CanvasSize);
        Assert.Equal(new PixelRect(30, 30, 1000, 500), geometry.ImageBounds);
        Assert.Empty(geometry.InfoBarPlacements);
    }

    [Fact]
    public void EditingAndSavingRetainFriendlyNamesLongEdgeSizingAndOptionalContent() {
        var loaded = LoadCard();
        var overrides = OptionalLogoOverrides();
        overrides.InfoBars[0].Items.Add(new InfoBarItemRuntimeOverride {
            ItemId = "camera-make",
            ContentOverride = new TextContent { Segments = [
                new LiteralText { Value = "By " },
                new MetadataField { Source = MetadataFieldNames.CameraMake },
            ] },
        });
        var persistence = new UserTemplateSerializer();
        var savedAt = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var document = persistence.Create(Guid.NewGuid().ToString("N"), "My Card", loaded.Template.Id,
            loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard, overrides, savedAt, savedAt);
        var restored = persistence.Deserialize(persistence.Serialize(document));
        var effective = new EffectiveTemplateBuilder(_validator, restored.DefaultsSnapshot)
            .Build(restored.BaseTemplateSnapshot, restored.SavedOverrides);
        var plan = BuildPlan(effective, new RasterImageSize(1000, 500), new ImageMetadata { CameraMake = "NIKON CORPORATION" });

        Assert.Equal(InfoBarSizeReference.LongEdge, restored.BaseTemplateSnapshot.Canvas.InfoBarSizeReference);
        Assert.Equal(loaded.Capabilities.Count, persistence.ResolveCapabilities(restored).Count);
        Assert.Equal("By Nikon", Assert.Single(plan.Items.OfType<ResolvedTextInfoBarItem>()).Text);
        Assert.Equal(4, plan.Items.Count);
        AssertCentered(plan);
    }

    [Fact]
    public void PlainCustomTextReplacesTheManufacturerBinding() {
        var effective = new EffectiveTemplateBuilder(_validator).Build(LoadCard().Template,
            new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "camera-make",
                        ContentOverride = new TextContent { Segments = [new LiteralText { Value = "我的相机" }] },
                        FontId = "font.montserrat.bold",
                        FontSizePt = 18m,
                    }],
                }],
            });
        var plan = BuildPlan(effective, new RasterImageSize(1000, 500), new ImageMetadata { CameraMake = "NIKON" });
        var text = Assert.Single(plan.Items.OfType<ResolvedTextInfoBarItem>());

        Assert.Equal("我的相机", text.Text);
        Assert.Equal(24d, text.FontSizePx, 10);
        Assert.Equal("Montserrat-VariableFont_wght.ttf", Path.GetFileName(text.FontPath));
        Assert.Equal(458752, text.FontFaceIndex);
        AssertCentered(plan);
    }

    [Fact]
    public void SizeReferenceRoundTripsAndRejectsUnsupportedVersionOrReference() {
        var template = _serializer.Deserialize(_serializer.Serialize(LoadCard().Template));
        Assert.Equal(InfoBarSizeReference.LongEdge, template.Canvas.InfoBarSizeReference);

        var root = JsonNode.Parse(_serializer.Serialize(template))!;
        root["formatVersion"] = 5;
        Assert.Contains(_validator.Validate(_serializer.Deserialize(root.ToJsonString())),
            error => error.Path == "$.canvas.infoBarSizeReference");

        root["formatVersion"] = 6;
        root["canvas"]!["infoBarSizeReference"] = 99;
        Assert.Contains(_validator.Validate(_serializer.Deserialize(root.ToJsonString())),
            error => error.Path == "$.canvas.infoBarSizeReference");
    }

    [Fact]
    public void ClassicCameraRetainsAxisSizingAndOmitsTheNewField() {
        var classic = _serializer.Deserialize(File.ReadAllText(TemplatePath("classic_camera")));
        var effective = new EffectiveTemplateBuilder(_validator).Build(classic);
        var geometry = _geometryResolver.Resolve(effective, new RasterImageSize(2000, 1000));

        Assert.Equal(100, geometry.Bottom.Bounds.Height);
        Assert.DoesNotContain("infoBarSizeReference", _serializer.Serialize(classic), StringComparison.Ordinal);
        Assert.Equal("NIKON CORPORATION", new MetadataFormatter().Format(MetadataFieldNames.CameraMake,
            new ImageMetadata { CameraMake = "NIKON CORPORATION" }));
    }

    private TemplateLoadResult LoadCard() => new TemplateLoader(_serializer, _validator)
        .LoadWithCapabilities(TemplatePath("card_frame"));

    private CardPlan BuildPlan(
        EffectiveTemplate effective,
        RasterImageSize sourceSize,
        ImageMetadata metadata) {
        var registry = new LogoRegistry();
        var builder = new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), new StubTextMeasurementService());
        var geometry = _geometryResolver.Resolve(effective, sourceSize);
        var plan = Assert.Single(builder.CreateContentPlans(effective, geometry.InfoBarPlacements,
            metadata, new VisualScaleResolver().Resolve(sourceSize)).Plans);
        return new CardPlan(plan.Items, Assert.Single(geometry.InfoBarPlacements).Bounds);
    }

    private static RuntimeTemplateOverrides OptionalLogoOverrides() => new() {
        Logos = [new LogoSourceRuntimeOverride {
            Slot = LogoSlot.Logo2, InfoBarId = "bottom-info", ItemId = "secondary-logo",
            Source = LogoSource.Registered("brand.sony.alpha"),
        }],
        InfoBars = [new InfoBarRuntimeOverride {
            InfoBarId = "bottom-info",
            Items = [new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true }],
        }],
    };

    private static void AssertCentered(CardPlan plan) {
        var left = plan.Items.Min(item => item.Bounds.X);
        var right = plan.Items.Max(item => item.Bounds.X + item.Bounds.Width);
        Assert.Equal(plan.Bounds.X + plan.Bounds.Width / 2d, (left + right) / 2d, 10);
    }

    private static double CenterY(ContentPixelRect bounds) => bounds.Y + bounds.Height / 2d;

    private static string TemplatePath(string folder) =>
        Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", folder, "template.json");

    private sealed record CardPlan(IReadOnlyList<ResolvedInfoBarItem> Items, PixelRect Bounds);
}
