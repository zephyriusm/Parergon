using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Settings;
using Parergon.App.Views.Settings;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class SettingsWindowTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "ParergonSettingsTests-" + Guid.NewGuid().ToString("N"));

    public SettingsWindowTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public Task SettingsWindow_navigates_sections_switches_themes_and_validates_import_export() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var localization = new LocalizationService(LocalizationService.ChineseCultureName, preferencePath: null);
            localization.Initialize();

            var settingsPath = Path.Combine(_root, "settings.json");
            var config       = new ApplicationConfigurationService(null, settingsPath);
            var themeService = new ThemeService(config);
            themeService.Initialize();

            var window = new SettingsWindow(localization, themeService);
            try
            {
                window.Show();
                window.UpdateLayout();
                var vm = window.ViewModel;

                // 左侧导航与选项卡片统一采用实心强调色选中态及四态中性底色。
                var classicDark = ThemeService.BuildPalette(themeService.ActiveTheme, ApplicationTheme.Dark);
                var navThemePresenter = window.FindControl<Button>("NavThemeButton")!.GetVisualDescendants()
                    .OfType<ContentPresenter>().First();
                var darkCardPresenter = window.FindControl<Button>("ThemeDarkCardButton")!.GetVisualDescendants()
                    .OfType<ContentPresenter>().First();
                var lightCardPresenter = window.FindControl<Button>("ThemeLightCardButton")!.GetVisualDescendants()
                    .OfType<ContentPresenter>().First();
                Assert.Equal(ToAvaloniaColor(classicDark.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(navThemePresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(classicDark.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(navThemePresenter.Foreground).Color);
                Assert.Equal(ToAvaloniaColor(classicDark.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(darkCardPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(classicDark.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(darkCardPresenter.Foreground).Color);
                Assert.Equal(ToAvaloniaColor(classicDark.StateIdle),
                    Assert.IsAssignableFrom<ISolidColorBrush>(lightCardPresenter.Background).Color);

                // 默认展示主题页，包含 5 套内置三色主题，默认选中「经典蓝」。
                Assert.True(vm.IsThemeSection);
                Assert.Equal(5, vm.ThemePresets.Count);
                Assert.Contains(vm.ThemePresets,
                    item => item.Id == BuiltInThemes.ClassicThemeId &&
                            item.DisplayName == "经典蓝" &&
                            item.IsSelected);
                Assert.Equal("#2575F0", vm.ActiveAccentHex);
                Assert.Equal("#232429", vm.ActiveBackgroundHex);
                Assert.Equal("#F4F5F7", vm.ActiveForegroundHex);

                // 切换左侧导航栏至「通用」和「关于」，并在通用页切换英文实时刷新全部文案。
                vm.SelectSectionCommand.Execute(SettingsSection.General);
                Assert.True(vm.IsGeneralSection);
                Assert.True(window.FindControl<StackPanel>("SettingsGeneralPage")!.IsVisible);
                vm.ChangeLanguageCommand.Execute(LocalizationService.EnglishCultureName);
                Assert.True(vm.IsEnglishLanguage);
                Assert.Equal("Classic Blue", vm.ActiveThemeDisplayName);

                vm.SelectSectionCommand.Execute(SettingsSection.About);
                Assert.True(vm.IsAboutSection);
                Assert.True(window.FindControl<StackPanel>("SettingsAboutPage")!.IsVisible);

                // 回到主题页切换外观与预设，并同步更新三色预览十六进制及实心选中态画刷（等待 120ms 过渡完成）。
                vm.SelectSectionCommand.Execute(SettingsSection.Theme);
                vm.ChangeThemeCommand.Execute(ApplicationTheme.Light);
                vm.SelectThemeCommand.Execute(BuiltInThemes.AmberThemeId);
                window.UpdateLayout();
                await Task.Delay(250);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ApplicationTheme.Light, themeService.Theme);
                Assert.Equal(BuiltInThemes.AmberThemeId, themeService.ActiveThemeId);
                Assert.Equal("#B45309", vm.ActiveAccentHex);
                Assert.Equal("#FAF9F6", vm.ActiveBackgroundHex);
                Assert.Equal("#1F1D1A", vm.ActiveForegroundHex);
                var amberLight = ThemeService.BuildPalette(themeService.ActiveTheme, ApplicationTheme.Light);
                Assert.Equal(ToAvaloniaColor(amberLight.AccentDefault),
                    Assert.IsAssignableFrom<ISolidColorBrush>(lightCardPresenter.Background).Color);
                Assert.Equal(ToAvaloniaColor(amberLight.AccentForeground),
                    Assert.IsAssignableFrom<ISolidColorBrush>(lightCardPresenter.Foreground).Color);
                Assert.Equal(ToAvaloniaColor(amberLight.StateIdle),
                    Assert.IsAssignableFrom<ISolidColorBrush>(darkCardPresenter.Background).Color);

                // 导出当前主题为合法文件，并拦截错误格式导入。
                var exportPath = Path.Combine(_root, "amber.parergon-theme.json");
                Assert.True(vm.ExportActiveThemeToFile(exportPath));
                Assert.False(vm.IsFeedbackError);
                Assert.True(File.Exists(exportPath));

                var invalidPath = Path.Combine(_root, "broken.json");
                File.WriteAllText(invalidPath, """{"formatVersion":99,"id":"bad"}""");
                Assert.False(vm.ImportThemeFromFile(invalidPath));
                Assert.True(vm.IsFeedbackError);
                var feedbackBanner = window.FindControl<Border>("ThemeFeedbackBanner")!;
                Assert.True(feedbackBanner.IsVisible);

                // P1 契约：单行选项卡片与反馈横幅统一引用 Padding.CardHeader.Standard (12,8)。
                Assert.Equal(new Thickness(12, 8), feedbackBanner.Padding);
                var optionCards = window.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("settings-option-card"))
                    .ToArray();
                Assert.NotEmpty(optionCards);
                Assert.All(optionCards, card => Assert.Equal(new Thickness(12, 8), card.Padding));
                Assert.Equal(new Thickness(12, 8), window.FindControl<Border>("AboutUpdatesBar")!.Padding);

                // P2 契约：顶栏主题徽章收口至 24px (Control.Small) / 6,0,8,0 / 12px 圆角。
                var activeThemeBadge = window.FindControl<Border>("SettingsActiveThemeBadgeHost")!;
                Assert.Equal(24d, activeThemeBadge.Height, 6);
                Assert.Equal(new Thickness(6, 0, 8, 0), activeThemeBadge.Padding);
                Assert.Equal(new CornerRadius(12), activeThemeBadge.CornerRadius);

                // 导入刚导出的主题写入 settings.json，并验证删除后回退默认。
                Assert.True(vm.ImportThemeFromFile(exportPath));
                Assert.False(vm.IsFeedbackError);
                Assert.Equal("user.amber-custom", themeService.ActiveThemeId);
                Assert.Equal(6, vm.ThemePresets.Count);
                Assert.True(File.Exists(settingsPath));

                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var deleteButtons = window.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("theme-preset-delete") && button.IsVisible)
                    .ToArray();
                Assert.NotEmpty(deleteButtons);
                Assert.All(deleteButtons, button =>
                {
                    Assert.Equal(20d, button.Width, 6);
                    Assert.Equal(20d, button.Height, 6);
                });

                vm.DeleteThemeCommand.Execute("user.amber-custom");
                Assert.Equal(BuiltInThemes.DefaultThemeId, themeService.ActiveThemeId);
                Assert.Equal(5, vm.ThemePresets.Count);
            }
            finally
            {
                window.Close();
            }
        });

    private static Color ToAvaloniaColor(ArgbColor color) =>
        Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);
}
