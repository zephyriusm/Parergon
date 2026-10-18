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

public sealed class LogoContainerSizingTests {
    [Fact]
    public void Standard_square_nikon_keeps_the_75_by_75_default() {
        var logo = BuildLogo("brand.nikon");

        Assert.Equal(75d, logo.Bounds.Width, 8);
        Assert.Equal(75d, logo.Bounds.Height, 8);
    }

    [Theory]
    [InlineData("brand.lumix")]
    [InlineData("brand.olympus")]
    [InlineData("brand.oppo")]
    [InlineData("brand.panasonic")]
    public void Standard_wordmarks_fit_the_wide_container_and_preserve_their_ratio(string assetId) {
        var logo = BuildLogo(assetId);
        var aspect = (double)(logo.Logo.IntrinsicSize.WidthPx / logo.Logo.IntrinsicSize.HeightPx);
        var expectedHeight = Math.Min(40d, 160d / aspect);

        Assert.InRange(logo.Bounds.Width, 0d, 160d);
        Assert.InRange(logo.Bounds.Height, 0d, 40d);
        AssertFittedSize(logo, expectedHeight);
    }

    [Theory]
    [InlineData("brand.nikon")]
    [InlineData("brand.lumix")]
    [InlineData("brand.olympus")]
    [InlineData("brand.oppo")]
    [InlineData("brand.panasonic")]
    public void User_enlargement_scales_the_fitted_default_instead_of_capping_it_at_the_base_container(string assetId) {
        var enlarged = BuildLogo(assetId, logoScalePercent: 75m);
        var expectedHeight = ExpectedStandardHeight(enlarged.Logo.IntrinsicSize) * 1.75d;

        AssertFittedSize(enlarged, expectedHeight);
        if (assetId != "brand.nikon") {
            Assert.True(enlarged.Bounds.Width > 160d);
        }
    }

    [Theory]
    [InlineData(1000, 1d)]
    [InlineData(2000, 0.5d)]
    [InlineData(2000, 1d)]
    [InlineData(500, 2d)]
    public void Container_sizing_uses_photo_visual_scale_and_the_placement_local_scale(int longEdge, double localScale) {
        var scaled = BuildLogo("brand.lumix", longEdge: longEdge, localScale: localScale);
        var factor = longEdge / 1000d * localScale;

        AssertFittedSize(scaled, ExpectedStandardHeight(scaled.Logo.IntrinsicSize) * factor);
    }

    [Fact]
    public void Black_and_white_wordmark_variants_share_the_same_container_geometry() {
        var onWhite = BuildLogo("brand.lumix", background: BackgroundMode.White);
        var onBlack = BuildLogo("brand.lumix", background: BackgroundMode.Black);
        var black = Assert.IsType<LogoVariantResource>(onWhite.Logo.BlackVariant);
        var white = Assert.IsType<LogoVariantResource>(onBlack.Logo.WhiteVariant);

        Assert.True(black.IsAvailable);
        Assert.True(white.IsAvailable);
        Assert.NotEqual(black.AbsolutePath, white.AbsolutePath);
        Assert.Equal(black.IntrinsicSize, white.IntrinsicSize);
        Assert.Equal(onWhite.Bounds, onBlack.Bounds);
        Assert.Equal(onWhite.ClipBounds, onBlack.ClipBounds);
    }

    [Fact]
    public void An_explicit_legacy_logo_height_retains_its_height_based_size() {
        var logo = BuildLogo("brand.lumix", legacyHeight: 75m);
        var aspect = (double)(logo.Logo.IntrinsicSize.WidthPx / logo.Logo.IntrinsicSize.HeightPx);

        Assert.Equal(75d, logo.Bounds.Height, 8);
        Assert.Equal(75d * aspect, logo.Bounds.Width, 8);
        Assert.True(logo.Bounds.Width > 160d);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(75)]
    public void Two_wordmarks_size_their_connector_from_the_taller_normalized_logo(int percent) {
        var plan = BuildPlan("brand.lumix", logoScalePercent: percent, items: [
            new LogoInfoBarItem {
                Id = "primary-logo", AssetId = "brand.lumix", Order = 100,
                Row = 0, RowSpan = 2, Column = InfoBarColumn.Left,
            },
            new ConnectorInfoBarItem {
                Id = "logo-connector", Symbol = "×", VisualScale = 0.7m, Order = 200,
                Row = 0, RowSpan = 2, Column = InfoBarColumn.Left,
            },
            new LogoInfoBarItem {
                Id = "secondary-logo", AssetId = "brand.panasonic", Order = 300,
                Row = 0, RowSpan = 2, Column = InfoBarColumn.Left,
            },
            new IconInfoBarItem {
                Id = "row-one-anchor", AssetId = "icon.camera.aperture", HeightLogical = 150,
                Order = 400, Row = 0, Column = InfoBarColumn.Right,
            },
            new IconInfoBarItem {
                Id = "row-two-anchor", AssetId = "icon.camera.aperture", HeightLogical = 150,
                Order = 500, Row = 1, Column = InfoBarColumn.Right,
            },
        ]);
        var logos = plan.Items.OfType<ResolvedLogoInfoBarItem>()
            .Where(item => item.Id is "primary-logo" or "secondary-logo").ToArray();
        var connector = Assert.Single(plan.Items.OfType<ResolvedConnectorInfoBarItem>());
        var scale = 1d + percent / 100d;
        var expectedReference = logos.Max(logo => ExpectedStandardHeight(logo.Logo.IntrinsicSize)) * scale;

        Assert.Equal(2, logos.Length);
        foreach (var logo in logos) {
            Assert.Equal(ExpectedStandardHeight(logo.Logo.IntrinsicSize) * scale, logo.Bounds.Height, 8);
        }
        Assert.Equal(expectedReference, logos.Max(logo => logo.Bounds.Height), 8);
        Assert.True(connector.ClipBounds.Height > 75d * scale);
        Assert.Equal(expectedReference * 0.7d, connector.FontSizePx!.Value, 8);
    }

    private static double ExpectedStandardHeight(LogoIntrinsicSize intrinsicSize) {
        var aspect = (double)(intrinsicSize.WidthPx / intrinsicSize.HeightPx);
        return aspect < 1.9d ? Math.Min(75d, 75d / aspect) : Math.Min(40d, 160d / aspect);
    }

    private static void AssertFittedSize(ResolvedLogoInfoBarItem logo, double targetHeight) {
        // A natural row's fractional pixel edges can reduce its contained logo by less than one pixel.
        Assert.InRange(logo.Bounds.Height, targetHeight - 1d, targetHeight + 0.00000001d);
        var aspect = (double)(logo.Logo.IntrinsicSize.WidthPx / logo.Logo.IntrinsicSize.HeightPx);
        Assert.Equal(logo.Bounds.Height * aspect, logo.Bounds.Width, 8);
    }

    private static ResolvedLogoInfoBarItem BuildLogo(string assetId, decimal logoScalePercent = 0m,
        int longEdge = 1000, double localScale = 1d, BackgroundMode background = BackgroundMode.White,
        decimal? legacyHeight = null) => Assert.IsType<ResolvedLogoInfoBarItem>(Assert.Single(
            BuildPlan(assetId, logoScalePercent, longEdge, localScale, background, legacyHeight).Items));

    private static ResolvedInfoBarRenderPlan BuildPlan(string assetId, decimal logoScalePercent = 0m,
        int longEdge = 1000, double localScale = 1d, BackgroundMode background = BackgroundMode.White,
        decimal? legacyHeight = null, List<InfoBarItem>? items = null) {
        var registry = new LogoRegistry();
        items ??= [new LogoInfoBarItem {
            Id = "logo", AssetId = assetId, Order = 0, Row = 0,
            Column = InfoBarColumn.Left, LogoHeightLogical = legacyHeight,
        }];
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(new WatermarkTemplate {
            FormatVersion = legacyHeight is null ? 7 : 6,
            Id = "logo-container-sizing",
            Name = "Logo container sizing",
            Background = new TemplateBackgroundSettings { Mode = background },
            Canvas = new CanvasDefinition {
                CoordinateSystem = CoordinateSystem.Percent,
                VisualReference = VisualReference.LongEdge,
            },
            Frame = new FrameDefinition {
                Top = new FrameSideSpec { Type = FrameSideType.None },
                Right = new FrameSideSpec { Type = FrameSideType.None },
                Bottom = new FrameSideSpec { Type = FrameSideType.InfoBar, Percent = 20, InfoBarId = "logos" },
                Left = new FrameSideSpec { Type = FrameSideType.None },
            },
            InfoBars = [new InfoBar {
                Id = "logos",
                DefaultFontId = "font.source-han-sans-sc.regular",
                LogoScalePercent = legacyHeight is null ? logoScalePercent : null,
                AutoForeground = true,
                Items = items,
            }],
        }, new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "logos",
                Items = items.OfType<LogoInfoBarItem>().Select(item => new InfoBarItemRuntimeOverride {
                    ItemId = item.Id, AssetId = item.AssetId,
                }).ToList(),
            }],
        });
        // Leave ample physical room so boundary fitting cannot hide container or slider errors.
        var placement = new ResolvedInfoBarPlacement("test", "logos", Assert.Single(effective.InfoBars),
            new PixelRect(0, 0, 2000, 400), 400, 400, localScale);
        var builder = new InfoBarPlanBuilder(new MetadataTextResolver(), new FontRegistry(), registry,
            new LogoBrandResolver(registry), new InfoBarGridResolver(), new StubTextMeasurementService());
        return Assert.Single(builder.CreateContentPlans(effective, [placement], new ImageMetadata(),
            new VisualScale(longEdge)).Plans);
    }
}
