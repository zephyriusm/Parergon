using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Settings;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Settings;
using Parergon.App.Views.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class ApplicationLoggingAndDeveloperModeTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ParergonLoggingTests-" + Guid.NewGuid().ToString("N"));

    public ApplicationLoggingAndDeveloperModeTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch
            {
                // 忽略临时目录清理竞争。
            }
        }
    }

    [Fact]
    public void Log_formatter_aligns_columns_indents_continuations_and_sanitizes_user_paths()
    {
        var sessionTime = new DateTimeOffset(2026, 12, 2, 20, 50, 3, 112, TimeSpan.FromHours(8));
        var header      = DiagnosticLogFormatter.FormatSessionHeader(DiagnosticSeverity.Info, sessionTime, "v10");
        Assert.Contains("================================================================================", header);
        Assert.Contains("Parergon ", header);
        Assert.Contains("Native Contract: v10 | MinLevel: INFO", header);

        var fakeProfile  = @"C:\Users\DemoPhotographer";
        var fakeAppData  = @"C:\Users\DemoPhotographer\AppData\Local";
        var rawException = CreateSampleException(@"Failed reading C:\Users\DemoPhotographer\Pictures\DSC001.JPG");

        var entry = new DiagnosticEntry(
            DiagnosticSeverity.Error,
            DiagnosticCategory.ExecutionError,
            "Studio.Preview",
            @"预览失败：C:\Users\DemoPhotographer\AppData\Local\Parergon\template-library\broken.json",
            targetPath: "$.definition.infoBars[0].background",
            contextSummary: @"C:/Users/DemoPhotographer/Pictures/DSC001.JPG · 1536x1024",
            details: ["First detail line"],
            exception: rawException,
            timestamp: sessionTime,
            threadTag: "W#0011");

        var formatted = DiagnosticLogFormatter.FormatEntry(entry, fakeAppData, fakeProfile);
        var lines     = formatted.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("[ERROR] [W#0011] [Studio.Preview]", lines[0]);
        Assert.Contains(@"%LOCALAPPDATA%\Parergon\template-library\broken.json", lines[0]);
        Assert.DoesNotContain("DemoPhotographer", formatted);
        Assert.Contains(lines, line => line == "    | path: $.definition.infoBars[0].background");
        Assert.Contains(lines, line => line == "    | context: ~/Pictures/DSC001.JPG · 1536x1024");
        Assert.Contains(lines, line => line == "    | detail: First detail line");
        Assert.Contains(lines, line => line.StartsWith("    | System.InvalidOperationException: Failed reading ~\\Pictures\\DSC001.JPG", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("    |   at ", StringComparison.Ordinal) && line.Contains(nameof(CreateSampleException)));
    }

    [Fact]
    public void ApplicationLogService_rotates_by_size_prunes_old_files_and_flushes_critical_entries_synchronously()
    {
        var logDir   = Path.Combine(_root, "logs");
        var reporter = new AppDiagnosticReporter(DiagnosticSeverity.Info);

        // 启动文件会话前产生的早期诊断应被缓存并在 StartSession 时补写入盘。
        reporter.ReportInfo("App.Bootstrap", "Early startup note before log file opened.");

        using (var logService = new ApplicationLogService(reporter, new ApplicationLogOptions
               {
                   LogDirectory     = logDir,
                   MaxFileBytes     = 1400,
                   MaxRetainedFiles = 3,
               }))
        {
            logService.StartSession();
            for (var i = 0; i < 18; i++)
            {
                reporter.ReportInfo("Gallery.Export", $"Batch export progress record #{i:00} with padding text to trigger rotation.");
            }

            logService.Flush();
            var filesAfterRotation = Directory.GetFiles(logDir, "parergon-*.log");
            Assert.True(filesAfterRotation.Length <= 3, $"Expected at most 3 retained log files, actual {filesAfterRotation.Length}.");
            Assert.True(filesAfterRotation.Length >= 2, "Expected size rotation to produce multiple log segments.");

            // Critical 致命崩溃记录不经过异步等待，直接同步刷入当前活跃日志文件。
            var crash = CreateSampleException("Simulated fatal renderer invariant failure.");
            reporter.ReportCritical("App.Crash", "Unhandled fatal exception.", crash);

            var activePath = logService.ActiveLogFilePath!;
            Assert.True(File.Exists(activePath));
            using var sharedStream = new FileStream(activePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader       = new StreamReader(sharedStream);
            var       activeText   = reader.ReadToEnd();
            Assert.Contains("[CRIT ]", activeText);
            Assert.Contains("[App.Crash] Unhandled fatal exception.", activeText);
            Assert.Contains("Simulated fatal renderer invariant failure.", activeText);
        }
    }

    [Fact]
    public void Developer_mode_three_way_synchronization_links_cli_settings_json_and_about_version_taps()
    {
        var settingsPath = Path.Combine(_root, "settings.json");
        var config       = new ApplicationConfigurationService(null, settingsPath);
        Assert.False(config.Configuration.Global.DeveloperMode);
        Assert.False(File.Exists(settingsPath));

        // 1. 通过 CLI 参数 --dev-mode on 开启，验证写入 settings.json 且新诊断器默认进入 DEBUG。
        var appliedOn = DeveloperModeCommandLineOptions.ApplyIfPresent(
            ["--dev-mode", "on", "extra.jpg"],
            config,
            out var remaining);
        Assert.True(appliedOn);
        Assert.Equal(["extra.jpg"], remaining);
        Assert.True(config.Configuration.Global.DeveloperMode);
        Assert.Contains("\"developerMode\": true", File.ReadAllText(settingsPath));

        var reporter = new AppDiagnosticReporter(config);
        Assert.Equal(DiagnosticSeverity.Debug, reporter.MinimumLogSeverity);
        Assert.True(reporter.IsDebugLoggingEnabled);

        // 2. 在设置“关于”页通过连击版本号 5 次将其关闭，验证 settings.json 稀疏移除该键并同步回 INFO。
        using var settingsVm = new SettingsViewModel(
            LocalizationService.English,
            ThemeService.CreateInMemory(),
            SettingsSection.About,
            config,
            reporter);
        var baseTime = DateTimeOffset.UtcNow;

        // 先测试超时断连：点 3 下后间隔 2 秒再点，不会误触第 5 下。
        for (var i = 0; i < 3; i++)
        {
            settingsVm.RegisterVersionTap(baseTime.AddMilliseconds(i * 200));
        }

        Assert.True(config.Configuration.Global.DeveloperMode);
        settingsVm.RegisterVersionTap(baseTime.AddSeconds(3));
        Assert.True(config.Configuration.Global.DeveloperMode);

        // 接着在窗口期内补齐剩余 4 次连击（共满 5 次），翻转关闭开发者模式。
        for (var i = 1; i <= 4; i++)
        {
            settingsVm.RegisterVersionTap(baseTime.AddSeconds(3).AddMilliseconds(i * 150));
        }

        Assert.False(config.Configuration.Global.DeveloperMode);
        Assert.False(settingsVm.IsDeveloperMode);
        Assert.False(reporter.IsDebugLoggingEnabled);
        Assert.Equal(DiagnosticSeverity.Info, reporter.MinimumLogSeverity);
        Assert.DoesNotContain("developerMode", File.ReadAllText(settingsPath));

        // 3. 模拟外部手动在 settings.json 写入 "developerMode": true 重新加载，再用 --dev-mode=off 关闭。
        File.WriteAllText(settingsPath, """
        {
          "schemaVersion": 1,
          "global": {
            "developerMode": true
          }
        }
        """);
        var reloaded = new ApplicationConfigurationService(null, settingsPath);
        Assert.True(reloaded.Configuration.Global.DeveloperMode);

        var appliedOff = DeveloperModeCommandLineOptions.ApplyIfPresent(["--dev-mode=off"], reloaded, out _);
        Assert.False(appliedOff);
        Assert.False(reloaded.Configuration.Global.DeveloperMode);
        Assert.DoesNotContain("developerMode", File.ReadAllText(settingsPath));
    }

    [Fact]
    public Task Settings_diagnostics_card_and_main_window_dev_badge_sync_live_and_navigate_to_general_section() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var localization = new LocalizationService(LocalizationService.ChineseCultureName, preferencePath: null);
            localization.Initialize();

            var settingsPath = Path.Combine(_root, "ui-settings.json");
            var logsDir      = Path.Combine(_root, "ui-logs");
            var config       = new ApplicationConfigurationService(null, settingsPath);

            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(config)
                .AddSingleton(new ApplicationLogOptions { LogDirectory = logsDir })
                .AddSingleton(new TemplateLibraryStoreOptions
                {
                    DirectoryPath = Path.Combine(_root, "empty-lib")
                })
                .BuildServiceProvider();

            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            var window    = new MainWindow(localization)
            {
                DataContext   = workspace,
                Width         = 1280,
                Height        = 800,
                ShowInTaskbar = false,
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                var devBadge       = window.FindControl<Button>("DeveloperModeBadgeButton")!;
                var settingsButton = window.FindControl<Button>("SettingsButton")!;
                Assert.False(workspace.IsDeveloperMode);
                Assert.False(devBadge.IsVisible);

                // 点击设置按钮打开设置窗口（默认进入主题页），切换至关于页连点 5 次开启开发者模式。
                settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var settingsWindow = Assert.IsType<SettingsWindow>(window.ActiveSettingsWindow);
                Assert.True(settingsWindow.ViewModel.IsThemeSection);

                settingsWindow.ViewModel.SelectSection(SettingsSection.About);
                settingsWindow.UpdateLayout();
                var aboutBadge = settingsWindow.FindControl<Border>("AboutDeveloperBadge")!;
                Assert.False(aboutBadge.IsVisible);

                var tapNow = DateTimeOffset.UtcNow;
                for (var i = 0; i < SettingsViewModel.DeveloperModeTapThreshold; i++)
                {
                    settingsWindow.ViewModel.RegisterVersionTap(tapNow.AddMilliseconds(i * 100));
                }

                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                settingsWindow.UpdateLayout();

                // 验证关于页 DEV 徽标与主窗口设置按钮左侧 DEV 徽标同步亮起，且几何位置严格位于设置按钮左侧。
                Assert.True(workspace.IsDeveloperMode);
                Assert.True(aboutBadge.IsVisible);
                Assert.True(devBadge.IsVisible);
                var header       = window.FindControl<Grid>("WorkspaceHeader")!;
                var badgeBounds  = GalleryWorkspaceLayoutTests.BoundsIn(devBadge, header);
                var gearBounds   = GalleryWorkspaceLayoutTests.BoundsIn(settingsButton, header);
                Assert.True(badgeBounds.Right <= gearBounds.Left + 0.5,
                    $"Expected DEV badge ({badgeBounds}) to sit left of SettingsButton ({gearBounds}).");

                // 切到通用页验证调试日志开关、级别徽标与“打开日志目录”按钮。
                settingsWindow.ViewModel.SelectSection(SettingsSection.General);
                settingsWindow.UpdateLayout();
                var debugToggle = settingsWindow.FindControl<ToggleSwitch>("DebugLoggingToggleSwitch")!;
                var levelText   = settingsWindow.FindControl<TextBlock>("SettingsLogLevelBadgeText")!;
                var openBtn     = settingsWindow.FindControl<Button>("OpenLogFolderButton")!;
                Assert.True(debugToggle.IsChecked);
                Assert.Equal("Level: DEBUG", levelText.Text);

                // 会话内临时关闭调试开关不影响持久化的开发者模式徽标。
                debugToggle.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("Level: INFO", levelText.Text);
                Assert.True(workspace.IsDeveloperMode);
                Assert.True(devBadge.IsVisible);

                string? openedFolder = null;
                settingsWindow.OpenFolderOverride = folder => openedFolder = folder;
                openBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Path.GetFullPath(logsDir), openedFolder);
                Assert.True(Directory.Exists(logsDir));

                // 关闭设置窗口后，直接点击主窗口顶栏 DEV 徽标应直接进入“通用”页而非默认的“主题”页。
                settingsWindow.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.Null(window.ActiveSettingsWindow);

                devBadge.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var reopened = Assert.IsType<SettingsWindow>(window.ActiveSettingsWindow);
                Assert.True(reopened.ViewModel.IsGeneralSection);
                reopened.Close();
            }
            finally
            {
                window.DataContext = null;
                window.Close();
            }

            return Task.CompletedTask;
        });

    private static InvalidOperationException CreateSampleException(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }
}
