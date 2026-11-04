using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryFontSizeConverterTests {
    [Theory]
    [InlineData(6000, 4000, 28.8)]
    [InlineData(4000, 6000, 28.8)]
    [InlineData(4000, 3000, 19.2)]
    public void Du_values_display_in_points_at_the_photo_resolution_and_output_ppi(int width, int height, double expected) {
        var context = Context(width, height, 300);
        Assert.Equal(expected, GalleryFontSizeConverter.ToPoints(Size(20, FontSizeUnit.Du), context), 12);
        Assert.Equal(20, GalleryFontSizeConverter.FromPoints(expected, FontSizeUnit.Du, context), 12);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(0.5)]
    [InlineData(double.MaxValue)]
    [InlineData(double.Epsilon)]
    public void Native_point_values_are_preserved_exactly(double points) {
        var context = Context(6000, 4000, 300);
        Assert.Equal(points, GalleryFontSizeConverter.ToPoints(Size(points, FontSizeUnit.Pt), context));
        Assert.Equal(points, GalleryFontSizeConverter.FromPoints(points, FontSizeUnit.Pt, context));
    }

    [Theory]
    [InlineData(20, FontSizeUnit.Du)]
    [InlineData(0.1, FontSizeUnit.Du)]
    [InlineData(1e150, FontSizeUnit.Du)]
    [InlineData(1e-150, FontSizeUnit.Du)]
    [InlineData(24, FontSizeUnit.Pt)]
    public void Converting_the_display_value_back_preserves_the_stored_unit_and_magnitude(double value, FontSizeUnit unit) {
        var context = Context(6000, 4000, 300);
        var points = GalleryFontSizeConverter.ToPoints(Size(value, unit), context);
        var restored = GalleryFontSizeConverter.FromPoints(points, unit, context);
        Assert.InRange(Math.Abs(restored / value - 1), 0, 2e-15);
    }

    [Fact]
    public void Target_photo_size_determines_the_scale_when_the_source_is_larger() {
        var context = new ContainerOutputContext(new(6000, 4000), new(3000, 2000), 300);
        Assert.Equal(14.4, GalleryFontSizeConverter.ToPoints(Size(20, FontSizeUnit.Du), context), 12);
        Assert.Equal(20, GalleryFontSizeConverter.FromPoints(14.4, FontSizeUnit.Du, context), 12);
    }

    [Fact]
    public void Growing_the_canvas_frame_does_not_change_the_photo_context_or_point_size() {
        var context = Context(6000, 4000, 300);
        var resolver = new ContainerPlacementResolver(new ContainerLayoutEngine());
        var plain = resolver.Resolve(new ContainerLayoutDocument(), context.TargetPhotoSize, new NoLeaves());
        var points = GalleryFontSizeConverter.ToPoints(Size(20, FontSizeUnit.Du), context);
        var framed = resolver.Resolve(new ContainerLayoutDocument {
            Frame = new ContainerFrame {
                Left = ContainerFrameEdge.Border(new LayoutLength(100)),
                Right = ContainerFrameEdge.Border(new LayoutLength(100)),
                Bottom = ContainerFrameEdge.Border(new LayoutLength(200)),
            },
        }, context.TargetPhotoSize, new NoLeaves());

        Assert.NotEqual(plain.CanvasPixelSize, framed.CanvasPixelSize);
        Assert.Equal(plain.Photo.Width, framed.Photo.Width);
        Assert.Equal(plain.Photo.Height, framed.Photo.Height);
        Assert.Equal(points, GalleryFontSizeConverter.ToPoints(Size(20, FontSizeUnit.Du), context));
        Assert.Equal(20, GalleryFontSizeConverter.FromPoints(points, FontSizeUnit.Du, context), 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Nonpositive_or_nonfinite_values_are_rejected_for_both_units(double value) {
        var context = Context(6000, 4000, 300);
        foreach (var unit in new[] { FontSizeUnit.Du, FontSizeUnit.Pt }) {
            Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.ToPoints(Size(value, unit), context));
            Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.FromPoints(value, unit, context));
        }
    }

    [Fact]
    public void Unknown_storage_units_are_rejected_in_both_directions() {
        var context = Context(6000, 4000, 300);
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.ToPoints(Size(20, (FontSizeUnit)99), context));
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.FromPoints(20, (FontSizeUnit)99, context));
    }

    [Theory]
    [InlineData(FontSizeUnit.Du)]
    [InlineData(FontSizeUnit.Pt)]
    public void Missing_output_ppi_is_reported_without_assuming_screen_dpi(FontSizeUnit unit) {
        var context = Context(6000, 4000);
        Assert.Equal("fontSize", Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.ToPoints(Size(20, unit), context)).Path);
        Assert.Equal("fontSize", Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.FromPoints(20, unit, context)).Path);
    }

    [Fact]
    public void Representable_results_survive_intermediate_overflow_and_subnormal_factors() {
        var context = Context(1000, 1000, 72);
        Assert.Equal(double.MaxValue, GalleryFontSizeConverter.ToPoints(Size(double.MaxValue, FontSizeUnit.Du), context));
        Assert.Equal(double.MaxValue, GalleryFontSizeConverter.FromPoints(72, FontSizeUnit.Du, Context(1000, 1000, double.MaxValue)));
        Assert.Equal(72, GalleryFontSizeConverter.ToPoints(Size(double.Epsilon, FontSizeUnit.Du), Context(1000, 1000, double.Epsilon)));
        Assert.Equal(double.Epsilon, GalleryFontSizeConverter.FromPoints(72, FontSizeUnit.Du, Context(1000, 1000, double.Epsilon)));
    }

    [Fact]
    public void Final_overflow_or_underflow_is_reported_instead_of_returning_an_invalid_size() {
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.ToPoints(Size(double.MaxValue, FontSizeUnit.Du), Context(1000, 1000, 1)));
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.FromPoints(144, FontSizeUnit.Du, Context(1000, 1000, double.MaxValue)));
        Assert.Equal(double.Epsilon, GalleryFontSizeConverter.ToPoints(Size(double.Epsilon, FontSizeUnit.Du), Context(1000, 1000, 72)));
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.ToPoints(Size(double.Epsilon, FontSizeUnit.Du), Context(1000, 1000, 144)));
        Assert.Throws<ContainerLayoutException>(() => GalleryFontSizeConverter.FromPoints(double.Epsilon, FontSizeUnit.Du, Context(1000, 1000, 1)));
    }

    private static DesignFontSize Size(double value, FontSizeUnit unit) => new() { Value = value, Unit = unit };
    private static ContainerOutputContext Context(int width, int height, double? ppi = null) {
        var size = new RasterImageSize(width, height);
        return new(size, size, ppi);
    }

    private sealed class NoLeaves : ILayoutLeafMeasurer {
        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) => throw new InvalidOperationException("A plain frame has no content leaves.");
    }
}
