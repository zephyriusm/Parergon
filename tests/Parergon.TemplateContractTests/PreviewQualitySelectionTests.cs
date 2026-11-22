using Avalonia;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PreviewQualitySelectionTests
{
    [Fact]
    public void Resolution_evaluator_uses_the_complete_canvas_for_fit()
    {
        var evaluator = new PreviewResolutionEvaluator(new PreviewQualitySettings());

        var requirement = evaluator.Evaluate(
            new PreviewViewportState { Mode = PreviewZoomMode.Fit },
            new Size(1000d, 1000d),
            new PixelSize(1920, 1080),
            new RasterImageSize(1920, 1080),
            renderScaling: 1d);

        Assert.True(requirement.IsValid);
        Assert.Equal(1000d / 1920d, requirement.CanvasPhysicalScale, 12);
        Assert.Equal(1250, requirement.RequiredCanvasWidth);
        Assert.Equal(704, requirement.RequiredCanvasHeight);
        Assert.Equal(1250, requirement.RequiredSourceLongEdge);
    }

    [Fact]
    public void Resolution_evaluator_preserves_actual_size_physical_pixel_semantics()
    {
        var evaluator = new PreviewResolutionEvaluator(new PreviewQualitySettings());

        var requirement = evaluator.Evaluate(
            new PreviewViewportState { Mode = PreviewZoomMode.ActualSize },
            new Size(2000d, 2000d),
            new PixelSize(1920, 1080),
            new RasterImageSize(1920, 1080),
            renderScaling: 2d);

        Assert.True(requirement.IsValid);
        Assert.Equal(1d, requirement.CanvasPhysicalScale, 12);
        Assert.Equal(2400, requirement.RequiredCanvasWidth);
        Assert.Equal(1350, requirement.RequiredCanvasHeight);
        Assert.Equal(2400, requirement.RequiredSourceLongEdge);
    }

    [Fact]
    public void Resolution_evaluator_scales_custom_zoom_relative_to_actual_size()
    {
        var evaluator = new PreviewResolutionEvaluator(new PreviewQualitySettings());

        var requirement = evaluator.Evaluate(
            new PreviewViewportState { Mode = PreviewZoomMode.Custom, CustomZoom = 2d },
            new Size(4000d, 4000d),
            new PixelSize(1920, 1080),
            new RasterImageSize(1920, 1080),
            renderScaling: 2d);

        Assert.True(requirement.IsValid);
        Assert.Equal(2d, requirement.CanvasPhysicalScale, 12);
        Assert.Equal(4800, requirement.RequiredSourceLongEdge);
    }

    [Fact]
    public void Level_selector_uses_asymmetric_hysteresis()
    {
        var selector = new PreviewLevelSelector(new PreviewQualitySettings());

        var remainsAt1024    = selector.Select(Requirement(1100), 5000, PreviewProxyLevel.LongEdge1024);
        var upgradesTo1536   = selector.Select(Requirement(1127), 5000, PreviewProxyLevel.LongEdge1024);
        var remainsAt1536    = selector.Select(Requirement(800), 5000, PreviewProxyLevel.LongEdge1536);
        var downgradesTo1024 = selector.Select(Requirement(716), 5000, PreviewProxyLevel.LongEdge1536);

        Assert.Equal(PreviewProxyLevel.LongEdge1024, remainsAt1024);
        Assert.Equal(PreviewProxyLevel.LongEdge1536, upgradesTo1536);
        Assert.Equal(PreviewProxyLevel.LongEdge1536, remainsAt1536);
        Assert.Equal(PreviewProxyLevel.LongEdge1024, downgradesTo1024);
    }

    [Fact]
    public void Level_selector_uses_original_when_required_resolution_exceeds_configured_levels()
    {
        var selector = new PreviewLevelSelector(new PreviewQualitySettings());

        var level = selector.Select(Requirement(7000), 8000, currentLevel: null);

        Assert.Equal(PreviewProxyLevel.Original, level);
    }

    private static PreviewResolutionRequirement Requirement(int requiredSourceLongEdge)
    {
        return new PreviewResolutionRequirement(
            true,
            1d,
            requiredSourceLongEdge,
            requiredSourceLongEdge,
            requiredSourceLongEdge);
    }
}
