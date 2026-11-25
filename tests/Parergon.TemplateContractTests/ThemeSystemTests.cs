using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ThemeSystemTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ParergonThemeTests-" + Guid.NewGuid().ToString("N"));

    public ThemeSystemTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void BuiltInThemes_include_all_five_presets_with_obsidian_as_default_and_accessible_derived_palettes()
    {
        Assert.Equal(5, BuiltInThemes.All.Count);
        Assert.Equal(BuiltInThemes.DefaultThemeId, BuiltInThemes.All[0].Id);

        foreach (var theme in BuiltInThemes.All)
        {
            Assert.True(ThemeSerializer.Validate(theme, allowBuiltInPrefix: true).IsValid);

            foreach (var mode in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            {
                var palette = ThemeService.BuildPalette(theme, mode);
                var fgLc    = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentForeground, palette.AccentDefault));
                Assert.True(fgLc >= 60.0, $"{theme.Id} ({mode}) primary button |Lc|={fgLc:F1} < 60");

                var surfaceL = PerceptualColor.FromArgb(palette.Surface).L;
                var softL    = PerceptualColor.FromArgb(palette.AccentSoft).L;
                var deltaL   = Math.Abs(surfaceL - softL);
                Assert.True(deltaL >= 0.06, $"{theme.Id} ({mode}) soft deltaL={deltaL:F3} < 0.06");
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("[]")]
    [InlineData("""{"formatVersion":2,"id":"user.bad","name":"Bad","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Bad","accent":{"light":"#111111","dark":"#EEEEEE"},"unknownField":1}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","id":"user.dup","name":"Bad","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"builtin.spoof","name":"Spoof","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"../escape","name":"Bad","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"CON","name":"Bad","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Line\nBreak","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Alpha","accent":{"light":"#80111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"BadSurface","accent":{"light":"#111111","dark":"#EEEEEE"},"surfaces":{"light":{"badKey":"#FFFFFF"}}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"BadToken","accent":{"light":"#111111","dark":"#EEEEEE"},"tokens":{"dark":{"WindowBackground":"#111111"}}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"BadMetric","accent":{"light":"#111111","dark":"#EEEEEE"},"metrics":{"radiusControl":99}}""")]
    public void ParseAndValidate_rejects_malformed_or_unauthorized_user_theme_inputs(string payload)
    {
        var result = ThemeSerializer.ParseAndValidate(payload, allowBuiltInPrefix: false);
        Assert.False(result.Success);
        Assert.Null(result.Theme);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void ParseAndValidate_rejects_oversized_payloads()
    {
        var huge   = new string('a', ThemeSerializer.MaxFileSizeBytes + 16);
        var result = ThemeSerializer.ParseAndValidate(huge, allowBuiltInPrefix: false);
        Assert.False(result.Success);
    }

    [Fact]
    public Task ThemeService_supports_import_export_delete_persistence_and_live_resource_injection() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var themePref  = Path.Combine(_root, "ui-theme.txt");
            var presetPref = Path.Combine(_root, "ui-theme-preset.txt");
            var userDir    = Path.Combine(_root, "themes");

            var service = new ThemeService(themePref, presetPref, userDir);
            service.Initialize();
            Assert.Equal(BuiltInThemes.DefaultThemeId, service.ActiveThemeId);
            Assert.Equal(ApplicationTheme.Dark, service.Theme);

            // 导出内置主题自动转为 user.* 前缀，且可合法再导入并激活。
            var exportedPath = Path.Combine(_root, "amber-export.parergon-theme.json");
            service.ExportThemeToFile(BuiltInThemes.AmberThemeId, exportedPath);
            Assert.True(File.Exists(exportedPath));

            var reimported = service.ImportThemeFromFile(exportedPath, activate: true);
            Assert.True(reimported.Success, reimported.ErrorMessage);
            Assert.Equal("user.amber-custom", reimported.Theme!.Id);
            Assert.Equal(ThemeSourceKind.User, reimported.Theme.Source);
            Assert.Equal("user.amber-custom", service.ActiveThemeId);
            Assert.Equal(6, service.AvailableThemes.Count);

            // 切换为浅色主题时，Application.Current.Resources 动态注入对应浅色对比色。
            service.SetTheme(ApplicationTheme.Light);
            Assert.True(Application.Current!.TryFindResource("Brush.Accent.Default", out var accentObj));
            var accentBrush = Assert.IsAssignableFrom<ISolidColorBrush>(accentObj);
            var expected    = ThemeService.BuildPalette(reimported.Theme, ApplicationTheme.Light);
            Assert.Equal(Color.FromArgb(expected.AccentDefault.Alpha, expected.AccentDefault.Red,
                expected.AccentDefault.Green, expected.AccentDefault.Blue), accentBrush.Color);

            // 重建服务验证持久化恢复。
            var reloaded = new ThemeService(themePref, presetPref, userDir);
            Assert.Equal(ApplicationTheme.Light, reloaded.Theme);
            Assert.Equal("user.amber-custom", reloaded.ActiveThemeId);

            // 删除当前正在使用的用户主题后安全回退到默认曜石单色。
            Assert.False(reloaded.DeleteUserTheme(BuiltInThemes.DefaultThemeId));
            Assert.True(reloaded.DeleteUserTheme("user.amber-custom"));
            Assert.Equal(BuiltInThemes.DefaultThemeId, reloaded.ActiveThemeId);
            Assert.Equal(5, reloaded.AvailableThemes.Count);
        });
}
