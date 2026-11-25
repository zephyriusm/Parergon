using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PerceptualColorTests
{
    [Theory]
    [InlineData("#FF18181B")]
    [InlineData("#FFF8FAFC")]
    [InlineData("#FFF6F5F1")]
    [InlineData("#FFC83E37")]
    [InlineData("#FF3B6E8C")]
    public void Oklch_round_trip_preserves_srgb_colors(string hex)
    {
        var original = ArgbColor.Parse(hex);
        var oklch    = PerceptualColor.FromArgb(original);
        var restored = PerceptualColor.ToArgb(oklch, original.Alpha);

        Assert.InRange(Math.Abs(original.Red - restored.Red), 0, 1);
        Assert.InRange(Math.Abs(original.Green - restored.Green), 0, 1);
        Assert.InRange(Math.Abs(original.Blue - restored.Blue), 0, 1);
        Assert.Equal(original.Alpha, restored.Alpha);
    }

    [Fact]
    public void Out_of_gamut_oklch_clamps_chroma_into_srgb_without_hue_collapse()
    {
        var clamped = PerceptualColor.ToArgb(new OklchColor(0.7, 0.45, 145));
        var back    = PerceptualColor.FromArgb(clamped);
        Assert.InRange(back.L, 0.65, 0.75);
        Assert.True(back.C > 0.1);
    }

    [Theory]
    [InlineData("#FFFFFFFF", "#FF18181B")]
    [InlineData("#FFF6F5F1", "#FF18181B")]
    [InlineData("#FF000000", "#FFF8FAFC")]
    [InlineData("#FF2563EB", "#FFF8FAFC")] // WCAG 2.x 易误判的饱和蓝背景，APCA 应选亮白字
    [InlineData("#FFC26D1F", "#FFF8FAFC")] // 深琥珀色背景，APCA 应选亮白字
    public void Apca_select_readable_foreground_handles_polarity_accurately(string bgHex, string expectedHex)
    {
        var selected = PerceptualColor.SelectReadableForeground(ArgbColor.Parse(bgHex));
        Assert.Equal(ArgbColor.Parse(expectedHex), selected);
    }

    [Theory]
    [InlineData("#FFFFFFFF")]
    [InlineData("#FF1F2024")]
    public void Derive_soft_surface_ensures_perceptible_separation_from_background(string bgHex)
    {
        var bg   = ArgbColor.Parse(bgHex);
        var seed = ArgbColor.Parse("#FF0064FA");
        var soft = PerceptualColor.DeriveSoftSurface(seed, bg);

        var bgL   = PerceptualColor.FromArgb(bg).L;
        var softL = PerceptualColor.FromArgb(soft).L;
        Assert.True(Math.Abs(bgL - softL) >= 0.06, $"Expected |ΔL| >= 0.06, got {Math.Abs(bgL - softL):F4}");
    }

    [Theory]
    [InlineData("#FF60A5FA", "#FFFFFFFF")]
    [InlineData("#FF1E3A8A", "#FF18181B")]
    public void Adjust_lightness_for_contrast_reaches_target_apca_lc(string seedHex, string bgHex)
    {
        var bg       = ArgbColor.Parse(bgHex);
        var adjusted = PerceptualColor.AdjustLightnessForContrast(ArgbColor.Parse(seedHex), bg, targetMinAbsLc: 60.0);
        var absLc    = Math.Abs(PerceptualColor.ComputeApcaLc(adjusted, bg));
        Assert.True(absLc >= 60.0, $"Expected |Lc| >= 60, got {absLc:F2}");
    }
}
