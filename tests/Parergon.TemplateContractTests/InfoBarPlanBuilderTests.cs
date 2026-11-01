using Parergon.App.Models.Fonts;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class InfoBarPlanBuilderTests
{
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder = new(new WatermarkTemplateValidator());
    private readonly TemplateGeometryResolver _geometryResolver = new();
    private readonly VisualScaleResolver _visualScaleResolver = new();
    private readonly StubTextMeasurementService _measurementService = new();
    private readonly InfoBarPlanBuilder _builder;

    public InfoBarPlanBuilderTests()
    {
        _builder = new InfoBarPlanBuilder(
            new MetadataTextResolver(),
            new FontRegistry(),
            new LogoRegistry(),
            new LogoBrandResolver(new LogoRegistry()),
            new InfoBarGridResolver(),
            _measurementService);
    }

    [Fact]
    public void Create_content_plans_resolves_default_single_logo_right_group_and_combination()
    {
        var result = BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            CreateCompleteMetadata());
        var infoBar = Assert.Single(result.Plans);
        var lensModel = Assert.IsType<ResolvedTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "lens-model"));
        var cameraModel = Assert.IsType<ResolvedTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "camera-model"));
        var primary = Assert.IsType<ResolvedLogoInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "primary-logo"));
        var divider = Assert.IsType<ResolvedDividerInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "metadata-divider"));
        var parameters = Assert.IsType<ResolvedTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "shooting-params"));
        var shootTime = Assert.IsType<ResolvedTextInfoBarItem>(
            infoBar.Items.Single(item => item.Id == "shoot-time"));

        Assert.Equal("frame.bottom", infoBar.Id);
        Assert.Equal("NIKKOR Z 50mm f/1.8 S", lensModel.Text);
        Assert.Equal("Nikon Zf", cameraModel.Text);
        Assert.Equal(lensModel.Bounds.X, cameraModel.Bounds.X, 10);
        Assert.True(lensModel.Bounds.Y < cameraModel.Bounds.Y);
        Assert.Equal("brand.nikon", primary.Logo.AssetId);
        Assert.Equal(200m, primary.Logo.IntrinsicSize.WidthPx);
        Assert.Equal(200m, primary.Logo.IntrinsicSize.HeightPx);
        Assert.Equal(primary.Bounds.Width, primary.Bounds.Height, 10);
        Assert.True(primary.Bounds.X < divider.Bounds.X);
        Assert.True(divider.Bounds.X < parameters.Bounds.X);
        Assert.Equal(parameters.Bounds.X, shootTime.Bounds.X, 10);
        Assert.True(parameters.Bounds.Y < shootTime.Bounds.Y);
        Assert.Equal(parameters.ClipBounds, shootTime.ClipBounds);
        Assert.DoesNotContain(infoBar.Items, item => item.Id is "secondary-logo" or "logo-connector");
        Assert.DoesNotContain(infoBar.Items, item => item is ResolvedConnectorInfoBarItem);
        Assert.DoesNotContain(result.Warnings,
            warning => warning.Code == FontRegistryWarningCode.RequestedFontUnavailable);
    }

    [Fact]
    public void Create_content_plans_resolves_configured_auto_and_uses_nikon_for_unmatched_auto()
    {
        var autoOverride = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Auto,
            }],
        };

        var sony = Assert.Single(BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            new ImageMetadata { CameraMake = "sony" },
            autoOverride).Plans);
        var sonyLogo = Assert.IsType<ResolvedLogoInfoBarItem>(
            sony.Items.Single(item => item.Id == "primary-logo"));
        Assert.Equal("brand.sony.s", sonyLogo.Logo.AssetId);

        var unknown = Assert.Single(BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            new ImageMetadata { CameraMake = "unknown manufacturer" },
            autoOverride).Plans);
        Assert.Equal("brand.nikon", Assert.IsType<ResolvedLogoInfoBarItem>(
            unknown.Items.Single(item => item.Id == "primary-logo")).Logo.AssetId);
    }

    [Fact]
    public void Manual_nikon_wins_over_sony_metadata_and_none_never_uses_fallback() {
        var overrides = new RuntimeTemplateOverrides {
            Logos = [new LogoSourceRuntimeOverride {
                Slot = LogoSlot.Logo1,
                InfoBarId = "bottom-info",
                ItemId = "primary-logo",
                Source = LogoSource.Registered("brand.nikon"),
            }],
        };
        var manual = Assert.Single(BuildPlans("classic_camera", new RasterImageSize(1000, 500),
            new ImageMetadata { CameraMake = "SONY" }, overrides).Plans);
        Assert.Equal("brand.nikon", Assert.IsType<ResolvedLogoInfoBarItem>(
            manual.Items.Single(item => item.Id == "primary-logo")).Logo.AssetId);

        var none = Assert.Single(BuildPlans("classic_camera", new RasterImageSize(1000, 500),
            new ImageMetadata(), new RuntimeTemplateOverrides {
                Logos = [new LogoSourceRuntimeOverride {
                    Slot = LogoSlot.Logo1,
                    InfoBarId = "bottom-info",
                    ItemId = "primary-logo",
                    Source = LogoSource.None,
                }],
            }).Plans);
        Assert.DoesNotContain(none.Items, item => item is ResolvedLogoInfoBarItem);
    }

    [Fact]
    public void Create_content_plans_enables_secondary_logo_and_connector_only_through_runtime_override()
    {
        var sourceSize = new RasterImageSize(1000, 500);
        var defaultPlan = Assert.Single(BuildPlans("classic_camera", sourceSize, CreateCompleteMetadata()).Plans);
        var overrides = new RuntimeTemplateOverrides {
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
        };
        var enabledPlan = Assert.Single(BuildPlans(
            "classic_camera",
            sourceSize,
            CreateCompleteMetadata(),
            overrides).Plans);

        var defaultPrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            defaultPlan.Items.Single(item => item.Id == "primary-logo"));
        var primary = Assert.IsType<ResolvedLogoInfoBarItem>(
            enabledPlan.Items.Single(item => item.Id == "primary-logo"));
        var connector = Assert.IsType<ResolvedConnectorInfoBarItem>(
            enabledPlan.Items.Single(item => item.Id == "logo-connector"));
        var secondary = Assert.IsType<ResolvedLogoInfoBarItem>(
            enabledPlan.Items.Single(item => item.Id == "secondary-logo"));
        var divider = Assert.IsType<ResolvedDividerInfoBarItem>(
            enabledPlan.Items.Single(item => item.Id == "metadata-divider"));
        var parameters = Assert.IsType<ResolvedTextInfoBarItem>(
            enabledPlan.Items.Single(item => item.Id == "shooting-params"));

        Assert.True(primary.Bounds.X >= defaultPrimary.Bounds.X);
        Assert.Equal("brand.sony.alpha", secondary.Logo.AssetId);
        Assert.Equal(ConnectorRenderKind.Glyph, connector.RenderKind);
        Assert.Equal("×", connector.Symbol);
        Assert.True(secondary.Bounds.X < connector.Bounds.X);
        Assert.True(connector.Bounds.X < primary.Bounds.X);
        Assert.True(primary.Bounds.X < divider.Bounds.X);
        Assert.True(divider.Bounds.X < parameters.Bounds.X);
    }

    [Fact]
    public void Create_content_plans_keeps_metadata_empty_separate_from_optional_activity()
    {
        var complete = Assert.Single(BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            CreateCompleteMetadata()).Plans);
        var empty = Assert.Single(BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            new ImageMetadata()).Plans);
        var completePrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            complete.Items.Single(item => item.Id == "primary-logo"));
        var emptyPrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            empty.Items.Single(item => item.Id == "primary-logo"));

        Assert.DoesNotContain(empty.Items, item => item.Id is "lens-model" or "camera-model" or "shooting-params" or "shoot-time");
        Assert.Contains(empty.Items, item => item is ResolvedDividerInfoBarItem);
        Assert.Contains(empty.Items, item => item is ResolvedLogoInfoBarItem);
        Assert.DoesNotContain(empty.Items, item => item.Id is "secondary-logo" or "logo-connector");
        Assert.Equal(completePrimary.Bounds.Height, emptyPrimary.Bounds.Height, 10);
        Assert.Equal(completePrimary.Bounds.Y, emptyPrimary.Bounds.Y, 10);
    }

    [Fact]
    public void Create_content_plans_keeps_inactive_optional_items_out_of_native_facing_plan()
    {
        var sourceSize = new RasterImageSize(1000, 500);
        var defaultPlan = Assert.Single(BuildPlans("classic_camera", sourceSize, CreateCompleteMetadata()).Plans);
        var explicitInactive = Assert.Single(BuildPlans(
            "classic_camera",
            sourceSize,
            CreateCompleteMetadata(),
            new RuntimeTemplateOverrides {
                InfoBars = [
                    new InfoBarRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Items = [
                            new InfoBarItemRuntimeOverride { ItemId = "secondary-logo", Active = false },
                            new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = false },
                        ],
                    },
                ],
            }).Plans);

        Assert.Equal(
            defaultPlan.Items.Select(static item => item.Id).Order(),
            explicitInactive.Items.Select(static item => item.Id).Order());
        var defaultPrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            defaultPlan.Items.Single(item => item.Id == "primary-logo"));
        var inactivePrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            explicitInactive.Items.Single(item => item.Id == "primary-logo"));
        Assert.Equal(defaultPrimary.Bounds, inactivePrimary.Bounds);
    }

    [Fact]
    public void Create_content_plans_applies_local_scale_per_reused_placement()
    {
        var template = CreateReusedInfoBarTemplate();
        var effective = _effectiveTemplateBuilder.Build(
            template,
            new RuntimeTemplateOverrides {
                Frame = new FrameRuntimeOverrides {
                    Bottom = new FrameSideRuntimeOverride { Percent = 32m },
                },
            });
        var sourceSize = new RasterImageSize(1000, 500);
        var geometry = _geometryResolver.Resolve(effective, sourceSize);
        var result = _builder.CreateContentPlans(
            effective,
            geometry.InfoBarPlacements,
            CreateCompleteMetadata(),
            _visualScaleResolver.Resolve(sourceSize));

        var right = result.Plans.Single(plan => plan.Id == "frame.right");
        var bottom = result.Plans.Single(plan => plan.Id == "frame.bottom");
        var rightPrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            right.Items.Single(item => item.Id == "primary-logo"));
        var bottomPrimary = Assert.IsType<ResolvedLogoInfoBarItem>(
            bottom.Items.Single(item => item.Id == "primary-logo"));

        Assert.Equal(1d, geometry.InfoBarPlacements.Single(item => item.PlacementId == "frame.right").LocalScale);
        Assert.Equal(2d, geometry.InfoBarPlacements.Single(item => item.PlacementId == "frame.bottom").LocalScale);
        Assert.Equal(rightPrimary.Bounds.Height * 2d, bottomPrimary.Bounds.Height, 10);
    }

    [Fact]
    public void Create_content_plans_measures_runtime_enabled_glyph_connector_from_default_font()
    {
        var result = BuildPlans(
            "classic_camera",
            new RasterImageSize(1000, 500),
            CreateCompleteMetadata(),
            new RuntimeTemplateOverrides {
                InfoBars = [
                    new InfoBarRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Items = [
                            new InfoBarItemRuntimeOverride {
                                ItemId = "secondary-logo", Active = true, AssetId = "brand.sony.alpha",
                            },
                            new InfoBarItemRuntimeOverride { ItemId = "logo-connector", Active = true },
                        ],
                    },
                ],
            });
        var glyph = Assert.IsType<ResolvedConnectorInfoBarItem>(
            Assert.Single(result.Plans).Items.Single(item => item.Id == "logo-connector"));

        Assert.Equal(ConnectorRenderKind.Glyph, glyph.RenderKind);
        Assert.Equal("×", glyph.Symbol);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "assets", "fonts", "Montserrat-VariableFont_wght.ttf"), glyph.FontPath);
        Assert.NotNull(glyph.FontSizePx);
        Assert.Contains(_measurementService.Calls, call => call.Text == "×");
    }

    private InfoBarPlanBuildResult BuildPlans(
        string templateDirectory,
        RasterImageSize sourceSize,
        ImageMetadata metadata,
        RuntimeTemplateOverrides? runtimeOverrides = null)
    {
        var template = LoadTemplate(templateDirectory);
        var effective = _effectiveTemplateBuilder.Build(template, runtimeOverrides);
        var geometry = _geometryResolver.Resolve(effective, sourceSize);
        return _builder.CreateContentPlans(
            effective,
            geometry.InfoBarPlacements,
            metadata,
            _visualScaleResolver.Resolve(sourceSize));
    }

    private WatermarkTemplate CreateReusedInfoBarTemplate()
    {
        var source = LoadTemplate("classic_camera");
        var infoBar = Assert.Single(source.InfoBars);
        return new WatermarkTemplate {
            FormatVersion = source.FormatVersion,
            Id = "reused-info-bar",
            Name = "Reused InfoBar",
            Canvas = source.Canvas,
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.Border, Percent = 4m, Color = White },
                Right = new FrameSideSpec {
                    Type = FrameSideType.InfoBar,
                    Percent = 16m,
                    InfoBarId = infoBar.Id,
                },
                Bottom = new FrameSideSpec {
                    Type = FrameSideType.InfoBar,
                    Percent = 16m,
                    InfoBarId = infoBar.Id,
                },
                Left = new FrameSideSpec { Type = FrameSideType.Border, Percent = 4m, Color = White },
            },
            MetadataDefaults = source.MetadataDefaults,
            InfoBars = source.InfoBars,
            Overlays = [],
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

    private static ImageMetadata CreateCompleteMetadata()
    {
        return new ImageMetadata {
            CameraMake = "NIKON CORPORATION",
            CameraModel = "Nikon Zf",
            LensModel = "NIKKOR Z 50mm f/1.8 S",
            FocalLengthMillimeters = 50,
            Aperture = 2.8,
            ShutterSpeedSeconds = 1m / 125m,
            Iso = 400,
            DateTimeOriginal = new DateTime(2026, 8, 11, 9, 30, 15, DateTimeKind.Unspecified),
        };
    }

    private static readonly ArgbColor White = new(255, 255, 255, 255);
}
