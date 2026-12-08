using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ThemeSerializerAndColorTests
{
    [Fact]
    public void ArgbColor_TryParse_handles_argb_rgb_trim_and_invalid_inputs()
    {
        Assert.True(ArgbColor.TryParse("#8012abEF", out var argb));
        Assert.Equal(new ArgbColor(0x80, 0x12, 0xAB, 0xEF), argb);
        Assert.Equal("#12ABEF", argb.ToRgbHexString());

        Assert.False(ArgbColor.TryParse("#12abef", out _, allowRgb: false));
        Assert.True(ArgbColor.TryParse(" #12abef ", out var rgb, allowRgb: true, trim: true));
        Assert.Equal(new ArgbColor(255, 0x12, 0xAB, 0xEF), rgb);
        Assert.Equal("#FF12ABEF", rgb.ToString());
        Assert.Equal("#12ABEF", rgb.ToRgbHexString());

        Assert.False(ArgbColor.TryParse(" #FF112233 ", out _, allowRgb: false, trim: false));
        Assert.False(ArgbColor.TryParse(null, out _));
        Assert.False(ArgbColor.TryParse("", out _));
        Assert.False(ArgbColor.TryParse("FF112233", out _));
        Assert.False(ArgbColor.TryParse("#12345", out _));
        Assert.False(ArgbColor.TryParse("#FFGG0000", out _));

        Assert.Throws<FormatException>(() => ArgbColor.Parse("#112233"));
    }

    [Fact]
    public void ThemeSerializer_color_helpers_enforce_opacity_when_requested_and_format_uppercase_rgb()
    {
        Assert.True(ThemeSerializer.TryParseArgb(" #80112233 ", out var translucent));
        Assert.Equal(new ArgbColor(0x80, 0x11, 0x22, 0x33), translucent);

        Assert.True(ThemeSerializer.TryNormalizeHex("#11aa22", requireOpaque: true, out var normalizedRgb));
        Assert.Equal("#FF11AA22", normalizedRgb);
        Assert.False(ThemeSerializer.TryNormalizeHex("#8011AA22", requireOpaque: true, out var rejected));
        Assert.Equal("", rejected);
        Assert.True(ThemeSerializer.TryNormalizeHex("#8011aa22", requireOpaque: false, out var acceptedAlpha));
        Assert.Equal("#8011AA22", acceptedAlpha);

        Assert.Equal("#11AA22", ThemeSerializer.FormatOpaque("#FF11aa22"));
        Assert.Equal("#8011aa22", ThemeSerializer.FormatOpaque("#8011aa22"));
    }

    [Fact]
    public void ParseAndValidate_rejects_top_and_nested_duplicate_keys_with_exact_casing()
    {
        const string topDuplicate =
            """{"formatVersion":1,"id":"user.a","id":"user.b","name":"A","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""";
        var topResult = ThemeSerializer.ParseAndValidate(topDuplicate, allowBuiltInPrefix: false);
        Assert.False(topResult.Success);
        Assert.False(string.IsNullOrWhiteSpace(topResult.ErrorMessage));
        Assert.Contains("duplicate", topResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        const string nestedDuplicate =
            """{"formatVersion":1,"id":"user.a","name":"A","light":{"accent":"#0064FA","accent":"#000000","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""";
        var nestedResult = ThemeSerializer.ParseAndValidate(nestedDuplicate, allowBuiltInPrefix: false);
        Assert.False(nestedResult.Success);
        Assert.Contains("duplicate", nestedResult.ErrorMessage!, StringComparison.OrdinalIgnoreCase);

        const string differentCasing =
            """{"formatVersion":1,"id":"user.a","Id":"user.b","name":"A","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""";
        var casingResult = ThemeSerializer.ParseAndValidate(differentCasing, allowBuiltInPrefix: false);
        Assert.False(casingResult.Success);
        Assert.Contains("Unsupported property 'Id'", casingResult.ErrorMessage!, StringComparison.Ordinal);
    }
}
