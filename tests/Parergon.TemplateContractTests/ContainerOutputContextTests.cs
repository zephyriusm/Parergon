using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerOutputContextTests
{
    [Theory]
    [InlineData(6000, 4000, 144)]
    [InlineData(3000, 2000, 72)]
    public void Du_font_size_keeps_the_photo_relative_intent(int width, int height, double expectedPixels)
    {
        var context = Context(width, height);
        var du      = context.ResolveFontSizeDu(new ContainerFontSize(24, ContainerFontSizeUnit.Du));

        Assert.Equal(24, du);
        Assert.Equal(expectedPixels, du * context.PixelsPerDu, 10);
        Assert.Null(context.OutputPpi);
    }

    [Theory]
    [InlineData(6000, 4000)]
    [InlineData(3000, 2000)]
    public void Pt_font_size_keeps_one_hundred_pixels_at_three_hundred_ppi(int width, int height)
    {
        var context = Context(width, height, 300);
        var du      = context.ResolveFontSizeDu(new ContainerFontSize(24, ContainerFontSizeUnit.Pt));

        Assert.Equal(100, du * context.PixelsPerDu, 10);
        Assert.Equal(300, context.OutputPpi);
    }

    [Fact]
    public void Target_photo_dimensions_determine_scale_before_any_frame_is_added()
    {
        var context = new ContainerOutputContext(new RasterImageSize(6000, 4000), new RasterImageSize(1500, 1000), 150);

        Assert.Equal(1.5, context.PixelsPerDu);
        Assert.Equal(1000, context.PhotoSizeDu.Width);
        Assert.Equal(2000d / 3, context.PhotoSizeDu.Height, 10);
        Assert.Equal(50,
            context.ResolveFontSizeDu(new ContainerFontSize(24, ContainerFontSizeUnit.Pt)) * context.PixelsPerDu, 10);
        Assert.Equal(new RasterImageSize(6000, 4000), context.OrientedSourceSize);
        Assert.Equal(new RasterImageSize(1500, 1000), context.TargetPhotoSize);
    }

    [Fact]
    public void Missing_ppi_is_reported_at_the_participating_pt_font_instead_of_assuming_screen_dpi()
    {
        var context = Context(3000, 2000);
        Assert.Equal(24, context.ResolveFontSizeDu(new ContainerFontSize(24, ContainerFontSizeUnit.Du)));

        var error = Assert.Throws<ContainerLayoutException>(() => context.ResolveFontSizeDu(
            new ContainerFontSize(24, ContainerFontSizeUnit.Pt), "infoBars[signature].fontSize"));

        Assert.Equal("infoBars[signature].fontSize", error.Path);
        Assert.Contains("PPI", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Explicit_ppi_must_be_positive_and_finite_even_before_fonts_are_resolved(double ppi)
    {
        var error = Assert.Throws<ContainerLayoutException>(() => Context(3000, 2000, ppi));
        Assert.Equal("outputContext.outputPpi", error.Path);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Default_source_or_target_size_is_rejected(bool defaultSource)
    {
        var valid = new RasterImageSize(1000, 500);
        var error = Assert.Throws<ContainerLayoutException>(() => new ContainerOutputContext(
            defaultSource ? default : valid, defaultSource ? valid : default));

        Assert.Contains(defaultSource ? "orientedSourceSize" : "targetPhotoSize", error.Path);
    }

    [Theory]
    [InlineData(6000, 4000, 3000, 2000)]
    [InlineData(6000, 4000, 1000, 667)]
    [InlineData(3, 2, 2, 1)]
    [InlineData(2, 1, 1, 1)]
    [InlineData(12, 7, 12, 7)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)]
    [InlineData(int.MaxValue, 1, int.MaxValue, 1)]
    public void One_uniform_scale_with_only_final_nearest_pixel_rounding_is_accepted(
        int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        var target  = new RasterImageSize(targetWidth, targetHeight);
        var context = new ContainerOutputContext(new RasterImageSize(sourceWidth, sourceHeight), target);

        Assert.Equal(target, context.TargetPhotoSize);
        Assert.Equal(1000, Math.Max(context.PhotoSizeDu.Width, context.PhotoSizeDu.Height), 10);
    }

    [Theory]
    [InlineData(6000, 4000, 3000, 1900)]
    [InlineData(4000, 6000, 3000, 2000)]
    [InlineData(1000, 1000, 1000, 1001)]
    [InlineData(3, 1, 1, 1)]
    [InlineData(3, 2, 1, 2)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue - 1)]
    public void Stretch_rotation_and_merely_touching_rounding_intervals_are_rejected(
        int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        var error = Assert.Throws<ContainerLayoutException>(() => new ContainerOutputContext(
            new RasterImageSize(sourceWidth, sourceHeight), new RasterImageSize(targetWidth, targetHeight)));

        Assert.Equal("outputContext.targetPhotoSize", error.Path);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_font_size_reports_the_supplied_node_path(double value)
    {
        var context = Context(3000, 2000, 300);
        var error = Assert.Throws<ContainerLayoutException>(() => context.ResolveFontSizeDu(
            new ContainerFontSize(value, ContainerFontSizeUnit.Du), "nodes[title].fontSize"));

        Assert.Equal("nodes[title].fontSize", error.Path);
    }

    [Fact]
    public void Unknown_font_size_unit_is_rejected()
    {
        Assert.Throws<ContainerLayoutException>(() => Context(1000, 1000, 300)
            .ResolveFontSizeDu(new ContainerFontSize(24, (ContainerFontSizeUnit)99)));
    }

    [Fact]
    public void Representable_pt_results_do_not_fail_from_an_intermediate_product_overflow()
    {
        var context = Context(1000, 1000, double.MaxValue);

        Assert.Equal(double.MaxValue, context.ResolveFontSizeDu(new ContainerFontSize(72, ContainerFontSizeUnit.Pt)));
    }

    [Fact]
    public void An_unrepresentable_pt_result_is_a_path_diagnostic()
    {
        var context = Context(1000, 1000, double.MaxValue);
        var error = Assert.Throws<ContainerLayoutException>(() => context.ResolveFontSizeDu(
            new ContainerFontSize(144, ContainerFontSizeUnit.Pt), "nodes[title].fontSize"));

        Assert.Equal("nodes[title].fontSize", error.Path);
    }

    [Fact]
    public void A_positive_subnormal_result_is_preserved_and_an_underflow_to_zero_is_rejected()
    {
        Assert.Equal(double.Epsilon, Context(1000, 1000, 72)
            .ResolveFontSizeDu(new ContainerFontSize(double.Epsilon, ContainerFontSizeUnit.Pt)));
        Assert.Throws<ContainerLayoutException>(() => Context(1000, 1000, 1)
            .ResolveFontSizeDu(new ContainerFontSize(double.Epsilon, ContainerFontSizeUnit.Pt)));
    }

    private static ContainerOutputContext Context(int width, int height, double? ppi = null)
    {
        var size = new RasterImageSize(width, height);
        return new ContainerOutputContext(size, size, ppi);
    }
}
