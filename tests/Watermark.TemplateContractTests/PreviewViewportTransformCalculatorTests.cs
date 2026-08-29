using Avalonia;
using Watermark.App.Models.Rendering;
using Watermark.App.Services.Rendering;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class PreviewViewportTransformCalculatorTests
{
    private readonly PreviewViewportTransformCalculator _calculator = new();

    [Fact]
    public void Calculate_fit_scales_landscape_bitmap_to_contain_viewport()
    {
        var transform = Calculate(
            PreviewZoomMode.Fit,
            new Size(1000d, 1000d),
            new PixelSize(1920, 1080));

        AssertValid(transform);
        Assert.Equal(1000d / 1920d, transform.EffectiveScale, 12);
        Assert.Equal(1000d, transform.ScaledWidth, 12);
        Assert.Equal(562.5d, transform.ScaledHeight, 12);
        Assert.Equal(0d, transform.OffsetX, 12);
        Assert.Equal(218.75d, transform.OffsetY, 12);
    }

    [Fact]
    public void Calculate_fit_scales_portrait_bitmap_to_contain_viewport()
    {
        var transform = Calculate(
            PreviewZoomMode.Fit,
            new Size(1000d, 500d),
            new PixelSize(1000, 2000));

        AssertValid(transform);
        Assert.Equal(0.25d, transform.EffectiveScale, 12);
        Assert.Equal(250d, transform.ScaledWidth, 12);
        Assert.Equal(500d, transform.ScaledHeight, 12);
        Assert.Equal(375d, transform.OffsetX, 12);
        Assert.Equal(0d, transform.OffsetY, 12);
    }

    [Theory]
    [InlineData(1d, 1d)]
    [InlineData(1.5d, 2d / 3d)]
    [InlineData(2d, 0.5d)]
    public void Calculate_actual_size_maps_one_bitmap_pixel_to_one_physical_pixel(
        double renderScaling,
        double expectedScale)
    {
        var transform = Calculate(
            PreviewZoomMode.ActualSize,
            new Size(2000d, 2000d),
            new PixelSize(1000, 500),
            renderScaling);

        AssertValid(transform);
        Assert.Equal(expectedScale, transform.EffectiveScale, 12);
    }

    [Fact]
    public void Calculate_custom_scales_relative_to_actual_size()
    {
        var transform = Calculate(
            PreviewZoomMode.Custom,
            new Size(2000d, 2000d),
            new PixelSize(1000, 500),
            renderScaling: 2d,
            customZoom: 2d);

        AssertValid(transform);
        Assert.Equal(1d, transform.EffectiveScale, 12);
    }

    [Fact]
    public void Calculate_centers_each_axis_that_fits_the_viewport()
    {
        var transform = Calculate(
            PreviewZoomMode.ActualSize,
            new Size(1000d, 800d),
            new PixelSize(200, 100),
            renderScaling: 1d,
            offsetX: -20d,
            offsetY: 30d);

        AssertValid(transform);
        Assert.Equal(400d, transform.OffsetX, 12);
        Assert.Equal(350d, transform.OffsetY, 12);
    }

    [Fact]
    public void Calculate_clamps_each_axis_that_overflows_the_viewport()
    {
        var transform = Calculate(
            PreviewZoomMode.ActualSize,
            new Size(1000d, 500d),
            new PixelSize(2000, 1000),
            renderScaling: 1d,
            offsetX: 100d,
            offsetY: -800d);

        AssertValid(transform);
        Assert.Equal(0d, transform.OffsetX, 12);
        Assert.Equal(-500d, transform.OffsetY, 12);
    }

    [Fact]
    public void Calculate_clamps_overflowing_x_and_centers_non_overflowing_y_independently()
    {
        var transform = Calculate(
            PreviewZoomMode.ActualSize,
            new Size(1000d, 500d),
            new PixelSize(2000, 100),
            renderScaling: 1d,
            offsetX: -1200d,
            offsetY: -80d);

        AssertValid(transform);
        Assert.Equal(-1000d, transform.OffsetX, 12);
        Assert.Equal(200d, transform.OffsetY, 12);
    }

    [Theory]
    [InlineData(0d, 100d, 1d)]
    [InlineData(-1d, 100d, 1d)]
    [InlineData(100d, 0d, 1d)]
    [InlineData(100d, -1d, 1d)]
    [InlineData(double.NaN, 100d, 1d)]
    [InlineData(double.NegativeInfinity, 100d, 1d)]
    [InlineData(100d, double.PositiveInfinity, 1d)]
    [InlineData(100d, 100d, 0d)]
    [InlineData(100d, 100d, -1d)]
    [InlineData(100d, 100d, double.NaN)]
    [InlineData(100d, 100d, double.PositiveInfinity)]
    public void Calculate_returns_invalid_transform_for_invalid_viewport_or_render_scaling(
        double viewportWidth,
        double viewportHeight,
        double renderScaling)
    {
        var transform = Calculate(
            PreviewZoomMode.Fit,
            new Size(viewportWidth, viewportHeight),
            new PixelSize(100, 100),
            renderScaling);

        Assert.Equal(PreviewViewportTransform.Invalid, transform);
    }

    [Fact]
    public void Calculate_does_not_mutate_viewport_state()
    {
        var state = new PreviewViewportState
        {
            Mode = PreviewZoomMode.Fit,
            CustomZoom = 2d,
            OffsetX = -400d,
            OffsetY = 300d,
        };

        _ = _calculator.Calculate(state, new Size(1000d, 1000d), new PixelSize(1920, 1080), 1.5d);

        Assert.Equal(PreviewZoomMode.Fit, state.Mode);
        Assert.Equal(2d, state.CustomZoom);
        Assert.Equal(-400d, state.OffsetX);
        Assert.Equal(300d, state.OffsetY);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(100, 0)]
    [InlineData(100, -1)]
    public void Calculate_returns_invalid_transform_for_non_positive_bitmap_dimensions(
        int bitmapWidth,
        int bitmapHeight)
    {
        var transform = Calculate(
            PreviewZoomMode.Fit,
            new Size(100d, 100d),
            new PixelSize(bitmapWidth, bitmapHeight));

        Assert.Equal(PreviewViewportTransform.Invalid, transform);
    }

    [Theory]
    [InlineData(double.NaN, 0d)]
    [InlineData(0d, double.NegativeInfinity)]
    public void Calculate_returns_invalid_transform_for_non_finite_offsets(double offsetX, double offsetY)
    {
        var transform = Calculate(
            PreviewZoomMode.ActualSize,
            new Size(100d, 100d),
            new PixelSize(100, 100),
            offsetX: offsetX,
            offsetY: offsetY);

        Assert.Equal(PreviewViewportTransform.Invalid, transform);
    }

    [Fact]
    public void Custom_zoom_rejects_non_positive_or_non_finite_values()
    {
        var state = new PreviewViewportState();

        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = 0d);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = -1d);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = 0.049d);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = 64.001d);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.CustomZoom = double.PositiveInfinity);
    }

    private PreviewViewportTransform Calculate(
        PreviewZoomMode mode,
        Size viewportSize,
        PixelSize bitmapSize,
        double renderScaling = 1d,
        double customZoom = 1d,
        double offsetX = 0d,
        double offsetY = 0d)
    {
        return _calculator.Calculate(
            new PreviewViewportState
            {
                Mode = mode,
                CustomZoom = customZoom,
                OffsetX = offsetX,
                OffsetY = offsetY,
            },
            viewportSize,
            bitmapSize,
            renderScaling);
    }

    private static void AssertValid(PreviewViewportTransform transform)
    {
        Assert.True(transform.IsValid);
    }
}
