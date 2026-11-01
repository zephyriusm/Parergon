using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class NativeRenderRequestBuilderTests
{
    // These protocol assertions use the built-in 50% blur / 10% shadow,
    // independently of the repository's editable application defaults.
    private readonly TemplateJsonSerializer _serializer = new(new ApplicationConfigurationService(null, null));
    private readonly NativeRenderContractSerializer _contractSerializer = new();
    private readonly StubTextMeasurementService _measurementService = new();
    private readonly NativeRenderRequestBuilder _builder;
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder = new(new WatermarkTemplateValidator());

    public NativeRenderRequestBuilderTests()
    {
        _builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(
                new MetadataTextResolver(),
                new FontRegistry(),
                new LogoRegistry(),
                new LogoBrandResolver(new LogoRegistry()),
                new InfoBarGridResolver(),
                _measurementService),
            new TemplateGeometryResolver(),
            new VisualScaleResolver());
    }

    [Fact]
    public void Create_builds_a_current_request_with_registry_resolved_logo_divider_and_combination_text()
    {
        var request = _builder.Create(
            BuildEffectiveTemplate("classic_camera"),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\classic-camera.jpg", NativeImageFormat.Jpeg, 92));
        var infoBar = Assert.Single(request.Composition.InfoBarPlacements);
        var lensModel = Assert.IsType<NativeTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "lens-model"));
        var cameraModel = Assert.IsType<NativeTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "camera-model"));
        var primary = Assert.IsType<NativeLogoInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "primary-logo"));
        var divider = Assert.IsType<NativeDividerInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "metadata-divider"));
        var parameters = Assert.IsType<NativeTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "shooting-params"));
        var shootTime = Assert.IsType<NativeTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "shoot-time"));

        Assert.Equal(NativeRenderContract.Version, request.ContractVersion);
        Assert.Equal(NativeBackgroundMode.Solid, request.Composition.Background.Mode);
        Assert.Equal(0.5d, request.Composition.Background.BlurIntensity);
        Assert.Equal(0.1d, request.Composition.Background.ShadowIntensity);
        Assert.Equal(new RasterImageSize(1060, 580), request.Composition.Layout.CanvasSize);
        Assert.Equal(new PixelRect(30, 30, 1000, 500), request.Composition.Layout.ImageBounds);
        Assert.Equal(FrameSideType.InfoBar, request.Composition.Layout.Frame.Bottom.Type);
        Assert.Equal(new PixelRect(30, 530, 1000, 50), request.Composition.Layout.Frame.Bottom.Bounds);
        Assert.Equal("frame.bottom", infoBar.Id);
        Assert.Equal("NIKKOR Z 50mm f/1.8 S", lensModel.Text);
        Assert.Equal("Nikon Zf", cameraModel.Text);
        Assert.Equal(lensModel.Bounds.X, cameraModel.Bounds.X, 10);
        Assert.True(lensModel.Bounds.Y < cameraModel.Bounds.Y);
        Assert.Equal("brand.nikon", primary.Logo.AssetId);
        Assert.Equal(NativeLogoFormat.Svg, primary.Logo.Format);
        Assert.Equal(200m, primary.Logo.IntrinsicSize.WidthPx);
        Assert.Equal(200m, primary.Logo.IntrinsicSize.HeightPx);
        Assert.True(Path.IsPathFullyQualified(primary.Logo.ResourcePath));
        Assert.Equal(primary.Bounds.Width, primary.Bounds.Height, 10);
        Assert.True(primary.Bounds.X < divider.Bounds.X);
        Assert.True(divider.Bounds.X < parameters.Bounds.X);
        Assert.Equal(parameters.Bounds.X, shootTime.Bounds.X, 10);
        Assert.Equal("50mm f/2.8 1/125s ISO400", parameters.Text);
        Assert.Equal(16d, parameters.FontSizePx);
        Assert.Equal(new ArgbColor(255, 0, 0, 0), parameters.Color);
        Assert.True(parameters.AutoForeground);
        Assert.DoesNotContain(infoBar.Items, item => item.Id is "secondary-logo" or "logo-connector");
    }

    [Fact]
    public void Serialize_utf8_uses_v7_final_pixel_json_shape_with_resolved_logo_and_no_grid_semantics()
    {
        var request = _builder.Create(
            BuildEffectiveTemplate("classic_camera"),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\classic-camera.png", NativeImageFormat.Png));

        var utf8Json = _contractSerializer.SerializeUtf8(request);
        using var document = JsonDocument.Parse(utf8Json);
        var root = document.RootElement;
        var composition = root.GetProperty("composition");
        var infoBar = composition.GetProperty("infoBarPlacements")[0];
        var logo = infoBar.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "primary-logo");
        var divider = infoBar.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "metadata-divider");
        var text = infoBar.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "shooting-params");

        Assert.Equal(NativeRenderContract.Version, root.GetProperty("contractVersion").GetInt32());
        var background = composition.GetProperty("background");
        Assert.Equal("solid", background.GetProperty("mode").GetString());
        Assert.Equal(0.5d, background.GetProperty("blurIntensity").GetDouble());
        Assert.Equal(0.1d, background.GetProperty("shadowIntensity").GetDouble());
        Assert.False(composition.TryGetProperty("effectiveTemplate", out _));
        Assert.False(composition.TryGetProperty("infoBars", out _));
        foreach (var item in infoBar.GetProperty("items").EnumerateArray())
        {
            Assert.False(item.TryGetProperty("order", out _));
            Assert.False(item.TryGetProperty("row", out _));
            Assert.False(item.TryGetProperty("rowSpan", out _));
            Assert.False(item.TryGetProperty("column", out _));
        }

        Assert.Equal("logo", logo.GetProperty("type").GetString());
        Assert.False(logo.TryGetProperty("asset", out _));
        var resolvedLogo = logo.GetProperty("logo");
        Assert.Equal("brand.nikon", resolvedLogo.GetProperty("assetId").GetString());
        Assert.Equal("svg", resolvedLogo.GetProperty("format").GetString());
        Assert.True(Path.IsPathFullyQualified(resolvedLogo.GetProperty("resourcePath").GetString()!));
        Assert.Equal(200m, resolvedLogo.GetProperty("intrinsicSize").GetProperty("widthPx").GetDecimal());
        Assert.True(resolvedLogo.GetProperty("preserveColor").GetBoolean());
        Assert.Equal("divider", divider.GetProperty("type").GetString());
        Assert.Equal("text", text.GetProperty("type").GetString());
        Assert.True(text.TryGetProperty("fontSizePx", out _));

        var restored = _contractSerializer.Deserialize(utf8Json);
        var restoredLogo = Assert.IsType<NativeLogoInfoBarItem>(
            restored.Composition.InfoBarPlacements[0].Items.Single(item => item.Id == "primary-logo"));
        Assert.Equal("brand.nikon", restoredLogo.Logo.AssetId);
    }

    [Fact]
    public void Preview_composition_reuses_the_export_v7_composition_plan_without_request_wrappers()
    {
        var effectiveTemplate = BuildEffectiveTemplate("classic_camera");
        var sourceImage = CreateSourceImage();
        var exportRequest = _builder.Create(
            effectiveTemplate,
            sourceImage,
            new NativeOutputImage("tests\\TestsOutput\\classic-camera.png", NativeImageFormat.Png));
        var previewComposition = _builder.CreatePreviewCompositionWithDiagnostics(
            effectiveTemplate,
            sourceImage);

        var exportCompositionJson = _contractSerializer.SerializeCompositionUtf8(exportRequest.Composition);
        var previewCompositionJson = _contractSerializer.SerializeCompositionUtf8(previewComposition.Composition);
        Assert.Equal(exportCompositionJson, previewCompositionJson);

        using var document = JsonDocument.Parse(previewCompositionJson);
        var root = document.RootElement;
        Assert.True(root.TryGetProperty("layout", out _));
        Assert.True(root.TryGetProperty("infoBarPlacements", out _));
        Assert.False(root.TryGetProperty("contractVersion", out _));
        Assert.False(root.TryGetProperty("input", out _));
        Assert.False(root.TryGetProperty("output", out _));
    }

    [Fact]
    public void Create_maps_runtime_enabled_secondary_logo_and_connector_to_native_v7()
    {
        var request = _builder.Create(
            BuildEffectiveTemplate(
                "classic_camera",
                new RuntimeTemplateOverrides {
                    InfoBars = [
                        new InfoBarRuntimeOverride {
                            InfoBarId = "bottom-info",
                            Items = [
                                new InfoBarItemRuntimeOverride {
                                    ItemId = "secondary-logo",
                                    Active = true,
                                    AssetId = "brand.sony.alpha",
                                },
                                new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true },
                            ],
                        },
                    ],
                }),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\classic-camera-runtime.png", NativeImageFormat.Png));
        var items = Assert.Single(request.Composition.InfoBarPlacements).Items;
        var secondary = Assert.IsType<NativeLogoInfoBarItem>(
            items.Single(item => item.Id == "secondary-logo"));
        var connector = Assert.IsType<NativeConnectorInfoBarItem>(
            items.Single(item => item.Id == "logo-connector"));
        var primary = Assert.IsType<NativeLogoInfoBarItem>(
            items.Single(item => item.Id == "primary-logo"));

        Assert.Equal("brand.sony.alpha", secondary.Logo.AssetId);
        Assert.Equal(NativeConnectorRenderKind.Glyph, connector.RenderKind);
        Assert.Equal("×", connector.Symbol);
        Assert.True(secondary.Bounds.X < connector.Bounds.X);
        Assert.True(connector.Bounds.X < primary.Bounds.X);
    }

    [Theory]
    [InlineData(BackgroundMode.White, NativeBackgroundMode.Solid, 255, 255, 255)]
    [InlineData(BackgroundMode.Black, NativeBackgroundMode.Solid, 0, 0, 0)]
    [InlineData(BackgroundMode.Blurry, NativeBackgroundMode.Image, 255, 255, 255)]
    public void Create_maps_managed_background_modes_without_changing_the_v7_shape(
        BackgroundMode mode,
        NativeBackgroundMode nativeMode,
        byte expectedRed,
        byte expectedGreen,
        byte expectedBlue)
    {
        var request = _builder.Create(
            BuildEffectiveTemplate(
                "classic_camera",
                new RuntimeTemplateOverrides { BackgroundModeOverride = mode }),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\background-mode.png", NativeImageFormat.Png));

        Assert.Equal(nativeMode, request.Composition.Background.Mode);
        Assert.Equal(
            new ArgbColor(255, expectedRed, expectedGreen, expectedBlue),
            request.Composition.Layout.Frame.Top.Color);
        Assert.Equal(
            new ArgbColor(255, expectedRed, expectedGreen, expectedBlue),
            request.Composition.InfoBarPlacements.Single().BackgroundColor);
        Assert.Equal(0.5d, request.Composition.Background.BlurIntensity);
    }

    [Fact]
    public void Create_resolves_sidebar_and_overlay_to_independent_final_placements_without_native_flow()
    {
        var template = CreateSidebarOverlayTemplate();
        var request = _builder.Create(
            BuildEffectiveTemplate(template),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\sidebar-overlay.png", NativeImageFormat.Png));

        Assert.Equal(FrameSideType.InfoBar, request.Composition.Layout.Frame.Right.Type);
        Assert.Equal(new PixelRect(1030, 0, 160, 530), request.Composition.Layout.Frame.Right.Bounds);
        Assert.Equal(FrameSideType.None, request.Composition.Layout.Frame.Bottom.Type);
        var overlay = Assert.Single(request.Composition.Layout.Overlays);
        Assert.Equal("camera-overlay", overlay.Id);
        Assert.Equal(new PixelRect(380, 460, 200, 50), overlay.Bounds);
        Assert.Collection(
            request.Composition.InfoBarPlacements.OrderBy(item => item.Id),
            item => Assert.Equal("frame.right", item.Id),
            item => Assert.Equal("overlay.camera-overlay", item.Id));
    }

    [Fact]
    public void Create_accepts_render_contract_jpeg_quality_zero()
    {
        var request = _builder.Create(
            BuildEffectiveTemplate("minimal"),
            CreateSourceImage(),
            new NativeOutputImage("tests\\TestsOutput\\quality-zero.jpg", NativeImageFormat.Jpeg, 0));

        Assert.Equal(0, request.Output.JpegQuality);
    }

    private EffectiveTemplate BuildEffectiveTemplate(
        string templateDirectory,
        RuntimeTemplateOverrides? runtimeOverrides = null)
    {
        return BuildEffectiveTemplate(LoadTemplate(templateDirectory), runtimeOverrides);
    }

    private EffectiveTemplate BuildEffectiveTemplate(
        WatermarkTemplate template,
        RuntimeTemplateOverrides? runtimeOverrides = null)
    {
        return _effectiveTemplateBuilder.Build(template, runtimeOverrides);
    }

    private WatermarkTemplate CreateSidebarOverlayTemplate()
    {
        var template = LoadTemplate("classic_camera");
        var sourceInfoBar = Assert.Single(template.InfoBars);
        return new WatermarkTemplate {
            FormatVersion = template.FormatVersion,
            Id = "classic-camera-sidebar-overlay",
            Name = "Classic Camera Sidebar Overlay",
            Canvas = template.Canvas,
            Frame = new FrameDefinition {
                Top = template.Frame.Top,
                Right = new FrameSideSpec {
                    Type = FrameSideType.InfoBar,
                    Percent = 16m,
                    InfoBarId = sourceInfoBar.Id,
                },
                Bottom = new FrameSideSpec { Type = FrameSideType.None },
                Left = template.Frame.Left,
            },
            MetadataDefaults = template.MetadataDefaults,
            InfoBars = template.InfoBars,
            Overlays = [
                new TemplateOverlay {
                    Id = "camera-overlay",
                    Anchor = OverlayAnchor.BottomCenter,
                    OffsetX = -5m,
                    OffsetY = -4m,
                    Width = 20m,
                    Height = 10m,
                    InfoBarId = sourceInfoBar.Id,
                },
            ],
        };
    }

    private WatermarkTemplate LoadTemplate(string templateDirectory)
    {
        return _serializer.Deserialize(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            templateDirectory,
            "template.json")));
    }

    private static LoadedImage CreateSourceImage()
    {
        return new LoadedImage(
            "tests\\TestsPhotos\\source.png",
            ImageFileFormat.Png,
            new RasterImageSize(1000, 500),
            null,
            new ImageMetadata {
                CameraMake = "NIKON CORPORATION",
                CameraModel = "Nikon Zf",
                LensModel = "NIKKOR Z 50mm f/1.8 S",
                FocalLengthMillimeters = 50,
                Aperture = 2.8,
                ShutterSpeedSeconds = 1m / 125m,
                Iso = 400,
                DateTimeOriginal = new DateTime(2026, 8, 11, 9, 30, 15, DateTimeKind.Unspecified),
            });
    }
}
