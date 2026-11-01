using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateGeometryResolverTests {
    private readonly TemplateJsonSerializer _serializer = new();
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder = new(new WatermarkTemplateValidator());
    private readonly TemplateGeometryResolver _resolver = new();

    [Fact]
    public void Resolve_uses_long_edge_for_borders_and_vertical_axis_for_bottom_info_bar() {
        var geometry = ResolveClassic(sourceSize: new RasterImageSize(2000, 1000));

        // The classic preset uses 3% of the long edge for borders and 10% of the image height for its bottom bar.
        Assert.Equal(new RasterImageSize(2120, 1160), geometry.CanvasSize);
        Assert.Equal(new PixelRect(60, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(60, 0, 2000, 60), geometry.Top.Bounds);
        Assert.Equal(new PixelRect(2060, 0, 60, 1160), geometry.Right.Bounds);
        Assert.Equal(new PixelRect(60, 1060, 2000, 100), geometry.Bottom.Bounds);
        Assert.Equal(new PixelRect(0, 0, 60, 1160), geometry.Left.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal("frame.bottom", placement.PlacementId);
        Assert.Equal(100, placement.DefaultThicknessPx);
        Assert.Equal(100, placement.ActualThicknessPx);
        Assert.Equal(1d, placement.LocalScale);
    }

    [Fact]
    public void Resolve_keeps_border_visual_scale_stable_for_equal_long_edges_across_orientation() {
        var landscape = ResolveClassic(sourceSize: new RasterImageSize(2000, 1000));
        var portrait = ResolveClassic(sourceSize: new RasterImageSize(1000, 2000));

        Assert.Equal(60, landscape.Top.Bounds.Height);
        Assert.Equal(60, portrait.Top.Bounds.Height);
        Assert.Equal(100, landscape.Bottom.Bounds.Height);
        Assert.Equal(200, portrait.Bottom.Bounds.Height);
    }

    [Fact]
    public void Resolve_moves_classic_info_bar_to_left_with_projected_frame_geometry() {
        var geometry = ResolveClassic(CanvasSide.Left);

        Assert.Equal(new RasterImageSize(2260, 1120), geometry.CanvasSize);
        Assert.Equal(new PixelRect(200, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(200, 1060, 2000, 60), geometry.Bottom.Bounds);
        Assert.Equal(new PixelRect(0, 0, 200, 1120), geometry.Left.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal("frame.left", placement.PlacementId);
        Assert.Equal(200, placement.DefaultThicknessPx);
        Assert.Equal(200, placement.ActualThicknessPx);
    }

    [Fact]
    public void Resolve_applies_logical_info_bar_size_to_bottom_geometry() {
        var geometry = _resolver.Resolve(
            _effectiveTemplateBuilder.Build(
                LoadClassic(),
                new RuntimeTemplateOverrides {
                    InfoBarSize = new InfoBarSizeRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Percent = 20m,
                    },
                }),
            new RasterImageSize(2000, 1000));

        Assert.Equal(new RasterImageSize(2120, 1260), geometry.CanvasSize);
        Assert.Equal(new PixelRect(60, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(60, 1060, 2000, 200), geometry.Bottom.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal(100, placement.DefaultThicknessPx);
        Assert.Equal(200, placement.ActualThicknessPx);
    }

    [Fact]
    public void Resolve_applies_logical_info_bar_size_after_moving_it_to_left() {
        var geometry = _resolver.Resolve(
            _effectiveTemplateBuilder.Build(
                LoadClassic(),
                new RuntimeTemplateOverrides {
                    InfoBarPosition = new InfoBarPositionRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Side = CanvasSide.Left,
                    },
                    InfoBarSize = new InfoBarSizeRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Percent = 20m,
                    },
                }),
            new RasterImageSize(2000, 1000));

        Assert.Equal(new RasterImageSize(2460, 1120), geometry.CanvasSize);
        Assert.Equal(new PixelRect(400, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(0, 0, 400, 1120), geometry.Left.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal("frame.left", placement.PlacementId);
        Assert.Equal(200, placement.DefaultThicknessPx);
        Assert.Equal(400, placement.ActualThicknessPx);
    }

    [Fact]
    public void Resolve_treats_zero_sidebar_size_as_zero_for_every_border_side() {
        var geometry = _resolver.Resolve(
            _effectiveTemplateBuilder.Build(
                LoadClassic(),
                new RuntimeTemplateOverrides {
                    SidebarWidth = new SidebarWidthRuntimeOverride {
                        Percent = 0m,
                    },
                }),
            new RasterImageSize(2000, 1000));

        Assert.Equal(new RasterImageSize(2000, 1100), geometry.CanvasSize);
        Assert.Equal(new PixelRect(0, 0, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(FrameSideType.None, geometry.Top.Type);
        Assert.Equal(FrameSideType.None, geometry.Right.Type);
        Assert.Equal(FrameSideType.None, geometry.Left.Type);
        Assert.Equal(FrameSideType.InfoBar, geometry.Bottom.Type);
        Assert.Single(geometry.InfoBarPlacements);
    }

    [Fact]
    public void Resolve_treats_zero_info_bar_size_as_a_hidden_frame_side() {
        var geometry = _resolver.Resolve(
            _effectiveTemplateBuilder.Build(
                LoadClassic(),
                new RuntimeTemplateOverrides {
                    InfoBarSize = new InfoBarSizeRuntimeOverride {
                        InfoBarId = "bottom-info",
                        Percent = 0m,
                    },
                }),
            new RasterImageSize(2000, 1000));

        Assert.Equal(new RasterImageSize(2120, 1060), geometry.CanvasSize);
        Assert.Equal(new PixelRect(60, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(FrameSideType.None, geometry.Bottom.Type);
        Assert.Empty(geometry.InfoBarPlacements);
    }

    [Fact]
    public void Resolve_moves_classic_info_bar_to_right_with_projected_frame_geometry() {
        var geometry = ResolveClassic(CanvasSide.Right);

        Assert.Equal(new RasterImageSize(2260, 1120), geometry.CanvasSize);
        Assert.Equal(new PixelRect(60, 60, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(60, 1060, 2000, 60), geometry.Bottom.Bounds);
        Assert.Equal(new PixelRect(2060, 0, 200, 1120), geometry.Right.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal("frame.right", placement.PlacementId);
        Assert.Equal(200, placement.DefaultThicknessPx);
    }

    [Fact]
    public void Resolve_moves_classic_info_bar_to_top_with_projected_frame_geometry() {
        var geometry = ResolveClassic(CanvasSide.Top);

        Assert.Equal(new RasterImageSize(2120, 1160), geometry.CanvasSize);
        Assert.Equal(new PixelRect(60, 100, 2000, 1000), geometry.ImageBounds);
        Assert.Equal(new PixelRect(60, 0, 2000, 100), geometry.Top.Bounds);
        Assert.Equal(new PixelRect(60, 1100, 2000, 60), geometry.Bottom.Bounds);

        var placement = Assert.Single(geometry.InfoBarPlacements);
        Assert.Equal("frame.top", placement.PlacementId);
        Assert.Equal(100, placement.DefaultThicknessPx);
    }

    [Fact]
    public void ResolveCanvasSize_matches_full_geometry_without_resolving_content_placements() {
        var definition = LoadClassic();
        var effective = _effectiveTemplateBuilder.Build(definition);
        var sourceSize = new RasterImageSize(2000, 1000);

        var canvasSize = _resolver.ResolveCanvasSize(effective, sourceSize);
        var fullGeometry = _resolver.Resolve(effective, sourceSize);

        Assert.Equal(fullGeometry.CanvasSize, canvasSize);
    }

    [Fact]
    public void Resolve_uses_x_width_and_y_height_axes_for_overlay_geometry() {
        var definition = LoadClassic();
        definition = new WatermarkTemplate {
            FormatVersion = definition.FormatVersion,
            Id = "classic-overlay",
            Name = "Classic Overlay",
            Canvas = definition.Canvas,
            Frame = definition.Frame,
            MetadataDefaults = definition.MetadataDefaults,
            InfoBars = definition.InfoBars,
            Overlays = [
                new TemplateOverlay {
                    Id = "bottom-overlay",
                    Anchor = OverlayAnchor.BottomRight,
                    OffsetX = -10m,
                    OffsetY = 5m,
                    Width = 20m,
                    Height = 10m,
                    InfoBarId = "bottom-info",
                },
            ],
        };

        var geometry = _resolver.Resolve(
            _effectiveTemplateBuilder.Build(definition),
            new RasterImageSize(2000, 1000));
        var overlay = Assert.Single(geometry.Overlays);
        var placement = geometry.InfoBarPlacements.Single(item => item.PlacementId == "overlay.bottom-overlay");

        Assert.Equal(new PixelRect(1460, 1010, 400, 100), overlay.Bounds);
        Assert.Equal(100, placement.DefaultThicknessPx);
        Assert.Equal(100, placement.ActualThicknessPx);
        Assert.Equal(1d, placement.LocalScale);
    }

    private ResolvedTemplateGeometry ResolveClassic(
        CanvasSide? position = null,
        RasterImageSize? sourceSize = null) {
        var overrides = position is { } side
            ? new RuntimeTemplateOverrides {
                InfoBarPosition = new InfoBarPositionRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Side = side,
                },
            }
            : null;
        return _resolver.Resolve(
            _effectiveTemplateBuilder.Build(LoadClassic(), overrides),
            sourceSize ?? new RasterImageSize(2000, 1000));
    }

    private WatermarkTemplate LoadClassic() {
        return _serializer.Deserialize(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json")));
    }
}
