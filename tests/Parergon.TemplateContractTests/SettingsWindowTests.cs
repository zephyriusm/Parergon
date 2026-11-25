using Avalonia.Controls;
using Avalonia.LogicalTree;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class SettingsWindowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ParergonSettingsTests-" + Guid.NewGuid().ToString("N"));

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
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var localization = new LocalizationService(LocalizationService.ChineseCultureName, preferencePath: null);
            localization.Initialize();

            var themeService = new ThemeService(
                Path.Combine(_root, "ui-theme.txt"),
                Path.Combine(_root, "ui-theme-preset.txt"),
                Path.Combine(_root, "themes"));
            themeService.Initialize();

            var window = new SettingsWindow(localization, themeService);
            try
            {
                window.Show();
                var vm = window.ViewModel;

                // 默认展示主题页，包含 5 套内置主题及中文本地化名称。
                Assert.True(vm.IsThemeSection);
                Assert.Equal(5, vm.ThemePresets.Count);
                Assert.Contains(vm.ThemePresets, item => item.Id == BuiltInThemes.DefaultThemeId && item.DisplayName == "曜石单色" && item.IsSelected);

                // 切换左侧导航栏至「通用」和「关于」，并在通用页切换英文实时刷新全部文案。
                vm.SelectSectionCommand.Execute(SettingsSection.General);
                Assert.True(vm.IsGeneralSection);
                Assert.True(window.FindControl<StackPanel>("SettingsGeneralPage")!.IsVisible);
                vm.ChangeLanguageCommand.Execute(LocalizationService.EnglishCultureName);
                Assert.True(vm.IsEnglishLanguage);
                Assert.Equal("Obsidian Monochrome", vm.ActiveThemeDisplayName);

                vm.SelectSectionCommand.Execute(SettingsSection.About);
                Assert.True(vm.IsAboutSection);
                Assert.True(window.FindControl<StackPanel>("SettingsAboutPage")!.IsVisible);

                // 回到主题页切换外观与预设。
                vm.SelectSectionCommand.Execute(SettingsSection.Theme);
                vm.ChangeThemeCommand.Execute(ApplicationTheme.Light);
                vm.SelectThemeCommand.Execute(BuiltInThemes.AmberThemeId);
                Assert.Equal(ApplicationTheme.Light, themeService.Theme);
                Assert.Equal(BuiltInThemes.AmberThemeId, themeService.ActiveThemeId);

                // 导出当前主题为合法文件，并拦截错误格式导入。
                var exportPath = Path.Combine(_root, "amber.parergon-theme.json");
                Assert.True(vm.ExportActiveThemeToFile(exportPath));
                Assert.False(vm.IsFeedbackError);
                Assert.True(File.Exists(exportPath));

                var invalidPath = Path.Combine(_root, "broken.json");
                File.WriteAllText(invalidPath, """{"formatVersion":99,"id":"bad"}""");
                Assert.False(vm.ImportThemeFromFile(invalidPath));
                Assert.True(vm.IsFeedbackError);
                Assert.True(window.FindControl<Border>("ThemeFeedbackBanner")!.IsVisible);

                // 导入刚导出的主题并验证删除回退。
                Assert.True(vm.ImportThemeFromFile(exportPath));
                Assert.False(vm.IsFeedbackError);
                Assert.Equal("user.amber-custom", themeService.ActiveThemeId);
                Assert.Equal(6, vm.ThemePresets.Count);

                vm.DeleteThemeCommand.Execute("user.amber-custom");
                Assert.Equal(BuiltInThemes.DefaultThemeId, themeService.ActiveThemeId);
                Assert.Equal(5, vm.ThemePresets.Count);
            }
            finally
            {
                window.Close();
            }
        });
}
