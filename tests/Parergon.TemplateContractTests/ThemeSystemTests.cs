using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shape = Avalonia.Controls.Shapes.Shape;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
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
    public void BuiltInThemes_include_all_five_presets_with_classic_blue_as_default_and_accessible_derived_palettes()
    {
        Assert.Equal(5, BuiltInThemes.All.Count);
        Assert.Equal(BuiltInThemes.ClassicThemeId, BuiltInThemes.DefaultThemeId);
        Assert.Equal(BuiltInThemes.DefaultThemeId, BuiltInThemes.All[0].Id);

        foreach (var theme in BuiltInThemes.All)
        {
            Assert.True(ThemeSerializer.Validate(theme, allowBuiltInPrefix: true).IsValid);

            foreach (var mode in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
            {
                var palette = ThemeService.BuildPalette(theme, mode);

                var fgDefaultLc = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentForeground, palette.AccentDefault));
                var fgHoverLc   = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentForeground, palette.AccentHover));
                var fgPressedLc = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentForeground, palette.AccentPressed));
                Assert.True(fgDefaultLc >= 60.0, $"{theme.Id} ({mode}) primary button |Lc|={fgDefaultLc:F1} < 60");
                Assert.True(fgHoverLc >= 55.0, $"{theme.Id} ({mode}) primary hover |Lc|={fgHoverLc:F1} < 55");
                Assert.True(fgPressedLc >= 55.0, $"{theme.Id} ({mode}) primary pressed |Lc|={fgPressedLc:F1} < 55");

                var accentTextOnSoftLc = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentText, palette.AccentSoft));
                var accentTextOnSurfLc = Math.Abs(PerceptualColor.ComputeApcaLc(palette.AccentText, palette.BackgroundSurface));
                var bodyLc             = Math.Abs(PerceptualColor.ComputeApcaLc(palette.TextPrimary, palette.BackgroundSurface));
                Assert.True(accentTextOnSoftLc >= 60.0, $"{theme.Id} ({mode}) AccentText on Soft |Lc|={accentTextOnSoftLc:F1} < 60");
                Assert.True(accentTextOnSurfLc >= 58.0, $"{theme.Id} ({mode}) AccentText on Surface |Lc|={accentTextOnSurfLc:F1} < 58");
                Assert.True(bodyLc >= 75.0, $"{theme.Id} ({mode}) TextPrimary on Surface |Lc|={bodyLc:F1} < 75");

                var mutedL = PerceptualColor.FromArgb(palette.BackgroundMuted).L;
                var softL  = PerceptualColor.FromArgb(palette.AccentSoft).L;
                var deltaL = Math.Abs(mutedL - softL);
                Assert.True(deltaL >= 0.05, $"{theme.Id} ({mode}) soft vs muted deltaL={deltaL:F3} < 0.05");
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("[]")]
    [InlineData("""{"formatVersion":2,"id":"user.bad","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"LegacyAccent","accent":{"light":"#111111","dark":"#EEEEEE"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"},"surfaces":{}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","id":"user.dup","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"builtin.spoof","name":"Spoof","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"../escape","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"CON","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Line\nBreak","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"Alpha","light":{"accent":"#80111111","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"ExtraColor","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23","extra":"#000000"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
    [InlineData("""{"formatVersion":1,"id":"user.bad","name":"LowContrast","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#F5F5F5"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}""")]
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
    public Task ThemeService_persists_into_settings_json_keeps_exports_isolated_and_rejects_invalid_imports() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var settingsPath = Path.Combine(_root, "settings.json");
            var config       = new ApplicationConfigurationService(null, settingsPath);
            config.SetCameraModelSymbols(true);
            config.SetExportDefaults(null, OutputFormatMode.Jpeg, 88, appendSuffix: false, outputSuffix: "_custom");

            var service = new ThemeService(config);
            try
            {
                service.Initialize();
                Assert.Equal(BuiltInThemes.DefaultThemeId, service.ActiveThemeId);
                Assert.Equal(ApplicationTheme.Dark, service.Theme);

                // 导出仅包含配色主题，不泄露 settings.json 的 global/export 等配置。
                var exportedPath = Path.Combine(_root, "amber-export.parergon-theme.json");
                service.ExportThemeToFile(BuiltInThemes.AmberThemeId, exportedPath);
                Assert.True(File.Exists(exportedPath));

                var exportedDoc = JsonNode.Parse(File.ReadAllText(exportedPath))!.AsObject();
                Assert.Null(exportedDoc["global"]);
                Assert.Null(exportedDoc["export"]);
                Assert.Null(exportedDoc["schemaVersion"]);
                Assert.NotNull(exportedDoc["light"]);
                Assert.NotNull(exportedDoc["dark"]);

                // 非法主题导入必须被拦截且保持 settings.json 一字节不变。
                var settingsBeforeInvalid = File.ReadAllBytes(settingsPath);
                var badPath               = Path.Combine(_root, "bad-theme.json");
                File.WriteAllText(badPath, """{"formatVersion":1,"id":"user.bad"}""");
                var badResult = service.ImportThemeFromFile(badPath, activate: true);
                Assert.False(badResult.Success);
                Assert.Equal(settingsBeforeInvalid, File.ReadAllBytes(settingsPath));

                // 合法主题导入写入 settings.json appearance.customThemes 且不影响既有 global/export。
                var reimported = service.ImportThemeFromFile(exportedPath, activate: true);
                Assert.True(reimported.Success, reimported.ErrorMessage);
                Assert.Equal("user.amber-custom", reimported.Theme!.Id);
                Assert.Equal(ThemeSourceKind.User, reimported.Theme.Source);
                Assert.Equal("user.amber-custom", service.ActiveThemeId);
                Assert.Equal(6, service.AvailableThemes.Count);

                // 切换为浅色主题并重新加载 settings.json，验证全配置无损恢复。
                service.SetTheme(ApplicationTheme.Light);
                var app = Application.Current!;
                Assert.True(app.TryFindResource("Brush.Accent.Default", app.ActualThemeVariant, out var accentObj));
                var accentBrush = Assert.IsAssignableFrom<ISolidColorBrush>(accentObj);
                var expected    = ThemeService.BuildPalette(reimported.Theme, ApplicationTheme.Light);
                Assert.Equal(ToAvaloniaColor(expected.AccentDefault), accentBrush.Color);

                var reloadedConfig  = new ApplicationConfigurationService(null, settingsPath);
                var reloadedService = new ThemeService(reloadedConfig);
                Assert.True(reloadedConfig.Configuration.Global.CameraModelSymbols);
                Assert.Equal(88, reloadedConfig.Configuration.Export.DefaultJpegQuality);
                Assert.Equal(ApplicationTheme.Light, reloadedService.Theme);
                Assert.Equal("user.amber-custom", reloadedService.ActiveThemeId);

                // 删除当前正在使用的用户主题后安全回退到默认经典蓝。
                Assert.False(reloadedService.DeleteUserTheme(BuiltInThemes.DefaultThemeId));
                Assert.True(reloadedService.DeleteUserTheme("user.amber-custom"));
                Assert.Equal(BuiltInThemes.DefaultThemeId, reloadedService.ActiveThemeId);
                Assert.Equal(5, reloadedService.AvailableThemes.Count);

                // 验证超过 50 套自定义主题上限时拒绝写入 settings.json。
                for (var i = 0; i < AppearanceConfiguration.MaxCustomThemes; i++)
                {
                    var p = Path.Combine(_root, $"theme-{i}.json");
                    File.WriteAllText(p, $$"""
                    {
                      "formatVersion": 1,
                      "id": "user.batch-{{i}}",
                      "name": "Batch {{i}}",
                      "light": { "accent": "#0064FA", "background": "#FFFFFF", "foreground": "#1C1F23" },
                      "dark":  { "accent": "#2575F0", "background": "#232429", "foreground": "#F4F5F7" }
                    }
                    """);
                    Assert.True(reloadedService.ImportThemeFromFile(p, activate: false).Success);
                }

                var overflowPath = Path.Combine(_root, "theme-overflow.json");
                File.WriteAllText(overflowPath, """
                {
                  "formatVersion": 1,
                  "id": "user.overflow",
                  "name": "Overflow",
                  "light": { "accent": "#0064FA", "background": "#FFFFFF", "foreground": "#1C1F23" },
                  "dark":  { "accent": "#2575F0", "background": "#232429", "foreground": "#F4F5F7" }
                }
                """);
                var beforeOverflow = File.ReadAllBytes(settingsPath);
                var overflowResult = reloadedService.ImportThemeFromFile(overflowPath, activate: false);
                Assert.False(overflowResult.Success);
                Assert.Equal(beforeOverflow, File.ReadAllBytes(settingsPath));
            }
            finally
            {
                service.ResetToDefault();
            }
        });

    [Fact]
    public Task Live_controls_render_and_switch_accent_brushes_without_semi_blue_bleed() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var service = ThemeService.CreateInMemory();
            service.Initialize();

            // 1. 先切至暗房琥珀再挂载控件：验证 CheckBox / ToggleSwitch / Slider / ProgressBar / HyperlinkButton / TabItem
            //    及主按钮启用与禁用态、分段选中态全部读取动态主题色，零 Semi 默认蓝残留。
            service.SetActiveTheme(BuiltInThemes.AmberThemeId);

            var enabledPrimary  = new Button { Content = "Export 1", Classes = { "primary" } };
            var disabledPrimary = new Button { Content = "Export 0", Classes = { "primary" }, IsEnabled = false };
            var checkBox        = new CheckBox { Content = "Suffix", IsChecked = true };
            var toggleSwitch    = new ToggleSwitch { IsChecked = true };
            var slider          = new Slider { Minimum = 0, Maximum = 100, Value = 60 };
            var progressBar     = new ProgressBar { Minimum = 0, Maximum = 100, Value = 50 };
            var hyperlink       = new HyperlinkButton { Content = "Docs" };
            var segment = new RadioButton
            {
                Content     = "Auto",
                Classes     = { "inspector-segment" },
                IsChecked   = true,
            };
            var disabledSegment = new RadioButton
            {
                Content   = "Disabled",
                Classes   = { "inspector-segment" },
                IsEnabled = false,
            };
            var checkedTypographyToggle = new ToggleButton
            {
                Classes   = { "gallery-typography-button" },
                IsChecked = true,
            };
            var typographyTrack = new Border
            {
                Classes = { "segment-track" },
                Child   = checkedTypographyToggle,
            };
            var tabItem = new TabItem { Header = "Export" };
            var tabs    = new TabControl { ItemsSource = new[] { tabItem } };

            var window = new Window
            {
                Width  = 600,
                Height = 500,
                Content = new StackPanel
                {
                    Children =
                    {
                        enabledPrimary, disabledPrimary, checkBox, toggleSwitch, slider, progressBar, hyperlink,
                        segment, disabledSegment, typographyTrack, tabs
                    },
                },
            };

            window.Show();
            try
            {
                window.UpdateLayout();

                var amberPalette    = ThemeService.BuildPalette(service.ActiveTheme, service.Theme);
                var semiDefaultBlue = Color.Parse("#0064FA");
                var semiDarkBlue    = Color.Parse("#54A9FF");

                // 启用/禁用态主按钮底色与前景色必须分明，禁用态不得保留亮强调底。
                var enabledPresenter  = enabledPrimary.GetVisualDescendants().OfType<ContentPresenter>().First();
                var disabledPresenter = disabledPrimary.GetVisualDescendants().OfType<ContentPresenter>().First();
                Assert.Equal(ToAvaloniaColor(amberPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(enabledPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(amberPalette.DisabledSurface),
                    Assert.IsAssignableFrom<ISolidColorBrush>(disabledPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(amberPalette.TextDisabled),
                    Assert.IsAssignableFrom<ISolidColorBrush>(disabledPresenter.Foreground).Color);

                // 分段选中态与轨道字形开关统一使用实心强调色与反色前景且无描边，禁用态保持 TextDisabled。
                var segPresenter = segment.GetVisualDescendants().OfType<ContentPresenter>().First();
                Assert.Equal(ToAvaloniaColor(amberPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(segPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(amberPalette.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(segPresenter.Foreground).Color);
                Assert.Equal(new Thickness(0), segPresenter.BorderThickness);

                var disabledSegPresenter = disabledSegment.GetVisualDescendants().OfType<ContentPresenter>().First();
                Assert.Equal(ToAvaloniaColor(amberPalette.TextDisabled),
                    Assert.IsAssignableFrom<ISolidColorBrush>(disabledSegPresenter.Foreground).Color);

                var typoPresenter = checkedTypographyToggle.GetVisualDescendants().OfType<ContentPresenter>().First();
                Assert.Equal(ToAvaloniaColor(amberPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(typoPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(amberPalette.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(typoPresenter.Foreground).Color);

                // 验证 5 套内置主题在深/浅色模式下均注入了四态表面与嵌套反色资源键。
                var app = Application.Current!;
                foreach (var builtIn in BuiltInThemes.All)
                {
                    service.SetActiveTheme(builtIn.Id);
                    foreach (var mode in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
                    {
                        service.SetTheme(mode);
                        var expectedPalette = ThemeService.BuildPalette(builtIn, mode);
                        AssertResourceColor(app, "Brush.State.Idle", expectedPalette.StateIdle);
                        AssertResourceColor(app, "Brush.State.Hover", expectedPalette.StateHover);
                        AssertResourceColor(app, "Brush.State.Pressed", expectedPalette.StatePressed);
                        AssertResourceColor(app, "Brush.State.Disabled", expectedPalette.StateDisabled);
                        AssertResourceColor(app, "Brush.Accent.OnSurfaceBadge", expectedPalette.AccentOnSurfaceBadge);
                        AssertResourceColor(app, "Brush.Accent.OnSurfaceBorder", expectedPalette.AccentOnSurfaceBorder);
                        AssertResourceColor(app, "Brush.Accent.OnSurfaceRing", expectedPalette.AccentOnSurfaceRing);
                    }
                }
                service.SetTheme(ApplicationTheme.Dark);
                service.SetActiveTheme(BuiltInThemes.AmberThemeId);
                window.UpdateLayout();

                void AssertHasAccentAndNoSemiBlue(Control control, string name, DerivedThemePalette palette)
                {
                    var colors = CollectFillAndBackgroundColors(control);
                    Assert.DoesNotContain(semiDefaultBlue, colors);
                    Assert.DoesNotContain(semiDarkBlue, colors);
                    Assert.True(
                        colors.Contains(ToAvaloniaColor(palette.AccentDefault)) ||
                        colors.Contains(ToAvaloniaColor(palette.AccentText)),
                        $"{name} did not render expected theme accent ({palette.AccentDefault} / {palette.AccentText}). Found: {string.Join(", ", colors)}");
                }

                AssertHasAccentAndNoSemiBlue(checkBox, nameof(CheckBox), amberPalette);
                AssertHasAccentAndNoSemiBlue(toggleSwitch, nameof(ToggleSwitch), amberPalette);
                AssertHasAccentAndNoSemiBlue(slider, nameof(Slider), amberPalette);
                AssertHasAccentAndNoSemiBlue(progressBar, nameof(ProgressBar), amberPalette);
                AssertHasAccentAndNoSemiBlue(hyperlink, nameof(HyperlinkButton), amberPalette);
                AssertHasAccentAndNoSemiBlue(tabItem, nameof(TabItem), amberPalette);

                // 2. 运行期热切换到胶片朱红并刷新布局：主要控件实时同步更新（等待 120ms 颜色过渡完成）。
                service.SetActiveTheme(BuiltInThemes.CrimsonThemeId);
                window.UpdateLayout();
                await Task.Delay(250);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var crimsonPalette = ThemeService.BuildPalette(service.ActiveTheme, service.Theme);
                Assert.Equal(ToAvaloniaColor(crimsonPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(enabledPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(crimsonPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(segPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(crimsonPalette.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(segPresenter.Foreground).Color);
                Assert.Equal(ToAvaloniaColor(crimsonPalette.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(typoPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(crimsonPalette.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(typoPresenter.Foreground).Color);
                AssertHasAccentAndNoSemiBlue(checkBox, $"{nameof(CheckBox)}-LiveSwitch", crimsonPalette);
                AssertHasAccentAndNoSemiBlue(slider, $"{nameof(Slider)}-LiveSwitch", crimsonPalette);
                AssertHasAccentAndNoSemiBlue(progressBar, $"{nameof(ProgressBar)}-LiveSwitch", crimsonPalette);
                AssertHasAccentAndNoSemiBlue(hyperlink, $"{nameof(HyperlinkButton)}-LiveSwitch", crimsonPalette);
                AssertHasAccentAndNoSemiBlue(tabItem, $"{nameof(TabItem)}-LiveSwitch", crimsonPalette);
            }
            finally
            {
                window.Close();
                service.ResetToDefault();
            }
        });

    private static List<Color> CollectFillAndBackgroundColors(Visual root)
    {
        var result = new List<Color>();
        foreach (var visual in root.GetVisualDescendants().Append(root))
        {
            switch (visual)
            {
                case Border border:
                    AddBrushColor(border.Background);
                    AddBrushColor(border.BorderBrush);
                    break;
                case ContentPresenter presenter:
                    AddBrushColor(presenter.Background);
                    AddBrushColor(presenter.Foreground);
                    break;
                case Shape shape:
                    AddBrushColor(shape.Fill);
                    AddBrushColor(shape.Stroke);
                    break;
                case Panel panel:
                    AddBrushColor(panel.Background);
                    break;
                case TemplatedControl templated:
                    AddBrushColor(templated.Background);
                    AddBrushColor(templated.BorderBrush);
                    AddBrushColor(templated.Foreground);
                    break;
            }
        }

        return result;

        void AddBrushColor(IBrush? brush)
        {
            if (brush is ISolidColorBrush solid && solid.Color.A > 0)
            {
                result.Add(solid.Color);
            }
        }
    }

    private static Color ToAvaloniaColor(ArgbColor color) =>
        Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    private static void AssertResourceColor(Application app, string key, ArgbColor expected)
    {
        Assert.True(app.TryFindResource(key, app.ActualThemeVariant, out var obj), $"Missing resource {key}");
        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(obj);
        Assert.Equal(ToAvaloniaColor(expected), brush.Color);
    }
}
