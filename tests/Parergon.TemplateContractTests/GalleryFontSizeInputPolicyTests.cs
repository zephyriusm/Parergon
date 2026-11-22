using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryFontSizeInputPolicyTests
{
    [Fact]
    public void Presets_have_the_requested_values_and_order()
    {
        Assert.Equal(new double[] { 5, 5.5, 6, 6.5, 7.5, 8, 9, 10.5, 11, 12, 14, 15, 16, 18, 22, 24, 26, 36, 42, 48 },
            GalleryFontSizeInputPolicy.Presets);
        Assert.Equal(5, GalleryFontSizeInputPolicy.Minimum);
        Assert.Equal(48, GalleryFontSizeInputPolicy.Maximum);
    }

    [Theory]
    [InlineData(11.05, 11.1)]
    [InlineData(6.15, 6.2)]
    [InlineData(5.05, 5.1)]
    [InlineData(5.04, 5)]
    [InlineData(5.14, 5.1)]
    [InlineData(5.15, 5.2)]
    [InlineData(47.94, 47.9)]
    [InlineData(47.95, 48)]
    [InlineData(48.222, 48)]
    [InlineData(72.222, 48)]
    [InlineData(4.95, 5)]
    [InlineData(4.9, 5)]
    [InlineData(0, 5)]
    [InlineData(-20, 5)]
    [InlineData(double.MaxValue, 48)]
    [InlineData(double.MinValue, 5)]
    [InlineData(double.Epsilon, 5)]
    public void Finite_values_round_as_decimal_midpoints_and_clamp(double value, double expected) =>
        Assert.Equal(expected, GalleryFontSizeInputPolicy.Normalize(value));

    [Theory]
    [InlineData(11.05, 11, 11.1)]
    [InlineData(6.15, 6.1, 6.2)]
    [InlineData(5.05, 5, 5.1)]
    [InlineData(47.95, 47.9, 48)]
    public void Values_on_either_side_of_a_midpoint_remain_distinct(double midpoint, double below, double above)
    {
        Assert.Equal(below, GalleryFontSizeInputPolicy.Normalize(Math.BitDecrement(midpoint)));
        Assert.Equal(above, GalleryFontSizeInputPolicy.Normalize(Math.BitIncrement(midpoint)));
    }

    [Theory]
    [InlineData(12.0, "12")]
    [InlineData(5.5, "5.5")]
    [InlineData(11.05, "11.1")]
    [InlineData(4.9, "5")]
    [InlineData(48.0, "48")]
    [InlineData(48.222, "48")]
    [InlineData(72.222, "48")]
    public void Formatting_omits_the_unnecessary_decimal_zero(double value, string expected) =>
        Assert.Equal(expected, GalleryFontSizeInputPolicy.Format(value));

    [Theory]
    [InlineData("4.90000", "5")]
    [InlineData("48.222", "48")]
    [InlineData("72.222", "48")]
    [InlineData("47.95", "48")]
    [InlineData("5.05", "5.1")]
    [InlineData("12.0", "12")]
    [InlineData("11.05", "11.1")]
    [InlineData("6.15", "6.2")]
    [InlineData("1.105e1", "11.1")]
    [InlineData("6.15e0", "6.2")]
    [InlineData("1e3", "48")]
    [InlineData("1e300", "48")]
    [InlineData("-1e300", "5")]
    [InlineData("1e-300", "5")]
    [InlineData("  +12.00  ", "12")]
    public void Decimal_and_finite_scientific_text_normalizes_without_binary_midpoint_errors(string text,
        string expected)
    {
        Assert.True(GalleryFontSizeInputPolicy.TryNormalize(text, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("unfinished")]
    [InlineData("5pt")]
    [InlineData("5,5")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e999")]
    [InlineData("1e")]
    public void Invalid_text_fails_without_silently_becoming_the_minimum(string? text)
    {
        Assert.False(GalleryFontSizeInputPolicy.TryNormalize(text, out var normalized));
        Assert.Equal("", normalized);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Nonfinite_numeric_values_cannot_be_normalized_or_formatted(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GalleryFontSizeInputPolicy.Normalize(value));
        Assert.Throws<ArgumentOutOfRangeException>(() => GalleryFontSizeInputPolicy.Format(value));
    }
}
