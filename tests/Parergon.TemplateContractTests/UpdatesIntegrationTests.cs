using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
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
using Parergon.Updates;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class UpdatesIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ParergonUpdatesIntegrationTests-" + Guid.NewGuid().ToString("N"));

    public UpdatesIntegrationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void UpdateConfiguration_defaults_to_autoCheck_off_persists_sparsely_and_validates_inputs()
    {
        var settingsPath = Path.Combine(_root, "settings.json");
        var service      = new ApplicationConfigurationService(defaultsPath: null, settingsPath);

        Assert.False(service.Configuration.Update.AutoCheck);
        Assert.Null(service.Configuration.Update.SkippedVersion);
        Assert.Null(service.Configuration.Update.MirrorPrefix);

        service.SetUpdateAutoCheck(true);
        service.SetUpdateMirrorPrefix("  https://mirror.example.invalid/proxy?url={url}  ");
        service.SetSkippedUpdateVersion("v1.2.0");

        var reloaded = new ApplicationConfigurationService(defaultsPath: null, settingsPath);
        Assert.True(reloaded.Configuration.Update.AutoCheck);
        Assert.Equal("https://mirror.example.invalid/proxy?url={url}", reloaded.Configuration.Update.MirrorPrefix);
        Assert.Equal("1.2.0", reloaded.Configuration.Update.SkippedVersion);

        var doc = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.True(doc["update"]!["autoCheck"]!.GetValue<bool>());
        Assert.Equal("1.2.0", doc["update"]!["skippedVersion"]!.GetValue<string>());

        Assert.Throws<ArgumentException>(() => reloaded.SetUpdateMirrorPrefix("ftp://invalid.example.invalid/"));
        Assert.Throws<ArgumentException>(() => reloaded.SetUpdateMirrorPrefix("not-a-url"));
        Assert.Throws<ArgumentException>(() => reloaded.SetSkippedUpdateVersion("1.2.0-beta.1"));

        reloaded.SetUpdateAutoCheck(false);
        reloaded.SetUpdateMirrorPrefix("   ");
        reloaded.SetSkippedUpdateVersion(null);

        var clearedDoc = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.Null(clearedDoc["update"]);
    }

    [Fact]
    public void Invalid_update_section_in_settings_falls_back_to_defaults_with_warning()
    {
        var settingsPath = Path.Combine(_root, "invalid-update-settings.json");
        File.WriteAllText(settingsPath, """{"schemaVersion":1,"update":{"mirrorPrefix":"ftp://bad.invalid"}}""");

        var service = new ApplicationConfigurationService(defaultsPath: null, settingsPath);
        Assert.Single(service.Warnings);
        Assert.False(service.Configuration.Update.AutoCheck);
        Assert.Null(service.Configuration.Update.MirrorPrefix);
        Assert.Null(service.Configuration.Update.SkippedVersion);
    }

    [Fact]
    public void AddWatermarkApplication_keeps_cli_free_of_update_services_while_desktop_registers_them()
    {
        using var cliServices = new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .BuildServiceProvider();

        Assert.Null(cliServices.GetService<UpdateManager>());
        Assert.Null(cliServices.GetService<UpdatesViewModel>());

        using var desktopServices = new ServiceCollection()
            .AddWatermarkApplication()
            .AddWatermarkDesktopServices()
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .BuildServiceProvider();

        Assert.NotNull(desktopServices.GetService<UpdateManager>());
        Assert.NotNull(desktopServices.GetService<UpdatesViewModel>());
    }

    [Fact]
    public Task End_to_end_settings_badge_dialog_and_safe_exit_guard_work_together() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var appDir       = Path.Combine(_root, "app");
            var updatesDir   = Path.Combine(_root, "updates");
            var settingsPath = Path.Combine(_root, "settings.json");
            Directory.CreateDirectory(appDir);
            await File.WriteAllTextAsync(
                Path.Combine(appDir, PlatformUpdateLauncher.UpdaterExecutableName),
                "stub-helper",
                TestContext.Current.CancellationToken);

            var       zipBytes      = BuildPortableZipBytes();
            var       sha256        = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
            var       pkgName       = "Parergon-1.2.0-win-x64.zip";
            var       requestedUrls = new List<string>();
            using var http          = CreateMockServer("v1.2.0", pkgName, zipBytes, sha256, requestedUrls);

            var config       = new ApplicationConfigurationService(null, settingsPath);
            var localization = new LocalizationService("zh-CN", preferencePath: null);
            var diagnostics  = new AppDiagnosticReporter(config);

            var options = new UpdateOptions
            {
                UpdatesDirectory          = updatesDir,
                ApplicationDirectory      = appDir,
                ExecutablePath            = Path.Combine(appDir, "Parergon.exe"),
                RuntimeIdentifierOverride = "win-x64",
            };

            using var updateManager = new UpdateManager(new AppVersion(1, 0, 0), options, http);
            using var updatesVm = new UpdatesViewModel(
                updateManager,
                config,
                localization,
                diagnostics,
                processIdProvider: static () => 24680);

            using var appServices = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(StudioTestFixtures.Document()))
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton(config)
                .AddSingleton<IDiagnosticReporter>(diagnostics)
                .AddSingleton<IThemeService>(ThemeService.CreateInMemory())
                .BuildServiceProvider();

            var workspace = appServices.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow(localization, updatesVm)
            {
                DataContext = workspace, Width = 1280, Height = 800, ShowInTaskbar = false,
            };

            UpdateInstallPlan? firstWindowApprovedPlan = null;
            window.InstallPlanApprovedForExit += plan => firstWindowApprovedPlan = plan;

            try
            {
                window.Show();
                window.UpdateLayout();

                var header         = window.FindControl<Grid>("WorkspaceHeader")!;
                var updateBadge    = window.FindControl<Button>("UpdateAvailableBadgeButton")!;
                var settingsButton = window.FindControl<Button>("SettingsButton")!;
                var dialogOverlay  = window.FindControl<Border>("UpdateDialogOverlay")!;

                Assert.False(updateBadge.IsVisible);
                Assert.False(dialogOverlay.IsVisible);

                // 1. 打开设置窗口，验证通用页自动检查默认关闭、镜像校验/保存，以及关于页 DEV 连击与检查更新。
                settingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var settingsWindow = Assert.IsType<SettingsWindow>(window.ActiveSettingsWindow);

                settingsWindow.ViewModel.SelectSection(SettingsSection.General);
                settingsWindow.UpdateLayout();
                var autoCheckSwitch = settingsWindow.FindControl<ToggleSwitch>("UpdateAutoCheckToggleSwitch")!;
                var mirrorErrorText = settingsWindow.FindControl<TextBlock>("UpdateMirrorErrorText")!;
                var mirrorSavedText = settingsWindow.FindControl<TextBlock>("UpdateMirrorSavedText")!;
                var aboutViewBtn    = settingsWindow.FindControl<Button>("AboutViewUpdateButton")!;

                Assert.False(autoCheckSwitch.IsChecked);

                updatesVm.MirrorPrefixInput = "invalid-mirror";
                updatesVm.ApplyMirrorPrefixCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.True(mirrorErrorText.IsVisible);
                Assert.Null(config.Configuration.Update.MirrorPrefix);

                updatesVm.MirrorPrefixInput = "https://mirror.example.invalid/fetch?u={url}";
                updatesVm.ApplyMirrorPrefixCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.False(mirrorErrorText.IsVisible);
                Assert.True(mirrorSavedText.IsVisible);
                Assert.Equal("https://mirror.example.invalid/fetch?u={url}", config.Configuration.Update.MirrorPrefix);

                // 关于页保留 5 连击 DEV 彩蛋不受影响，同时可触发手动检查更新。
                settingsWindow.ViewModel.SelectSection(SettingsSection.About);
                settingsWindow.UpdateLayout();
                var tapNow = DateTimeOffset.UtcNow;
                for (var i = 0; i < SettingsViewModel.DeveloperModeTapThreshold; i++)
                {
                    settingsWindow.ViewModel.RegisterVersionTap(tapNow.AddMilliseconds(i * 100));
                }

                Assert.True(workspace.IsDeveloperMode);

                await updatesVm.CheckForUpdatesCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();
                settingsWindow.UpdateLayout();
                Assert.Equal(UpdateStatus.UpdateAvailable, updatesVm.Status);
                Assert.True(aboutViewBtn.IsVisible);

                // 2. 验证主窗口顶栏徽标亮起且位于 SettingsButton 左侧。
                settingsWindow.Close();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.True(updateBadge.IsVisible);
                Assert.Equal("v1.2.0", updatesVm.HeaderUpdateBadgeText);
                var badgeBounds = GalleryWorkspaceLayoutTests.BoundsIn(updateBadge, header);
                var gearBounds  = GalleryWorkspaceLayoutTests.BoundsIn(settingsButton, header);
                Assert.True(badgeBounds.Right <= gearBounds.Left + 0.5,
                    $"Expected update badge ({badgeBounds}) to sit left of SettingsButton ({gearBounds}).");

                // 3. 打开更新弹窗并下载至 ReadyToInstall（验证镜像前缀已实际用于包下载请求）。
                Assert.Same(updatesVm.OpenUpdateDialogCommand, updateBadge.Command);
                ((IInvokeProvider)new ButtonAutomationPeer(updateBadge)).Invoke();
                Dispatcher.UIThread.RunJobs();
                Assert.True(dialogOverlay.IsVisible);
                Assert.Equal("v1.0.0 → v1.2.0", updatesVm.VersionTransitionText);

                await updatesVm.DownloadUpdateCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(UpdateStatus.ReadyToInstall, updatesVm.Status);
                Assert.Contains(requestedUrls, url =>
                    url.StartsWith("https://mirror.example.invalid/fetch?u=", StringComparison.Ordinal));

                // 4. 安全退出测试 A：Studio 有未保存草稿时安装将被拦截并弹出退出确认；点击“继续工作”后普通关闭不得误启动更新器。
                var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
                workspace.Studio.OpenDraft(draft);
                draft.SetInputBuffer("name", "Unsaved studio edits");
                Assert.True(workspace.Studio.HasUnsavedChanges);

                updatesVm.InstallUpdateCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                Assert.False(dialogOverlay.IsVisible);
                Assert.True(workspace.IsCloseConfirmationOpen);
                Assert.Null(firstWindowApprovedPlan);

                workspace.CancelCloseCommand.Execute(null);
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
                Assert.False(workspace.IsCloseConfirmationOpen);

                // 清空草稿或走常规关闭：即使取消安装后的下一次关闭，也绝不能误触发 InstallPlanApprovedForExit。
                workspace.Studio.ActiveDraft?.Close();
                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.Null(firstWindowApprovedPlan);
            }
            finally
            {
                if (window.IsVisible)
                {
                    window.DataContext = null;
                    window.Close();
                }
            }

            // 5. 安全退出测试 B：在未保存草稿确认框中选择“放弃更改并关闭”，窗口关闭并准确触发退出安装计划。
            UpdateInstallPlan? secondWindowApprovedPlan = null;
            var secondWindow = new MainWindow(localization, updatesVm)
            {
                DataContext = workspace, Width = 1280, Height = 800, ShowInTaskbar = false,
            };
            secondWindow.InstallPlanApprovedForExit += plan => secondWindowApprovedPlan = plan;

            try
            {
                secondWindow.Show();
                var dirtyDraft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
                workspace.Studio.OpenDraft(dirtyDraft);
                dirtyDraft.SetInputBuffer("name", "Discard for update");

                updatesVm.InstallUpdateCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.True(workspace.IsCloseConfirmationOpen);
                Assert.Null(secondWindowApprovedPlan);

                workspace.DiscardAndCloseCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                Assert.NotNull(secondWindowApprovedPlan);
                Assert.Equal(PlatformPackageFormat.PortableZip, secondWindowApprovedPlan.Format);
                Assert.True(secondWindowApprovedPlan.RequiresHostExit);
                Assert.NotNull(secondWindowApprovedPlan.HelperExecutablePath);
                Assert.StartsWith(Path.Combine(updatesDir, "runner"), secondWindowApprovedPlan.HelperExecutablePath);
                Assert.Contains("--pid", secondWindowApprovedPlan.HelperArguments);
                Assert.Contains("24680", secondWindowApprovedPlan.HelperArguments);
                Assert.Contains("--staging", secondWindowApprovedPlan.HelperArguments);
                Assert.Contains("--target", secondWindowApprovedPlan.HelperArguments);
                Assert.Contains("--cleanup-staging", secondWindowApprovedPlan.HelperArguments);
            }
            finally
            {
                if (secondWindow.IsVisible)
                {
                    secondWindow.DataContext = null;
                    secondWindow.Close();
                }
            }
        });

    [Fact]
    public Task SkipVersion_persists_preference_and_silent_failure_recovers_to_idle() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var settingsPath = Path.Combine(_root, "skip-settings.json");
            var config       = new ApplicationConfigurationService(null, settingsPath);
            var localization = new LocalizationService("en-US", preferencePath: null);
            var diagnostics  = new AppDiagnosticReporter(config);
            var simulateFail = false;

            var zipBytes = BuildPortableZipBytes();
            var sha256   = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

            using var http = new HttpClient(new StubHandler(request =>
            {
                if (simulateFail)
                {
                    throw new HttpRequestException("Simulated offline network.");
                }

                var url = request.RequestUri!.AbsoluteUri;
                if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
                {
                    return JsonReleaseResponse("v1.2.0", "Parergon-1.2.0-win-x64.zip", zipBytes.Length);
                }

                if (url.EndsWith(".sha256", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent($"{sha256}  Parergon-1.2.0-win-x64.zip\n", Encoding.UTF8,
                            "text/plain"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes), };
            }));

            using var manager = new UpdateManager(
                new AppVersion(1, 0, 0),
                new UpdateOptions
                {
                    UpdatesDirectory          = Path.Combine(_root, "updates"),
                    ApplicationDirectory      = Path.Combine(_root, "app"),
                    RuntimeIdentifierOverride = "win-x64",
                },
                http);

            using var vm = new UpdatesViewModel(manager, config, localization, diagnostics);

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ShowHeaderUpdateBadge);

            vm.SkipVersionCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("1.2.0", config.Configuration.Update.SkippedVersion);
            Assert.False(vm.ShowHeaderUpdateBadge);
            Assert.Equal(UpdateStatus.Idle, vm.Status);

            // 静默检查应尊重跳过版本。
            await vm.CheckForUpdatesSilentAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.ShowHeaderUpdateBadge);
            Assert.Equal(UpdateStatus.UpToDate, vm.Status);

            // 静默检查断网失败时应静默回归 Idle 且不显示红字错误。
            simulateFail = true;
            await vm.CheckForUpdatesSilentAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(UpdateStatus.Idle, vm.Status);
            Assert.False(vm.HasError);

            // 手动检查可再次发现被跳过的版本（失败后再恢复网络）。
            simulateFail = false;
            await vm.CheckForUpdatesCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.ShowHeaderUpdateBadge);
            Assert.Equal(UpdateStatus.UpdateAvailable, vm.Status);
        });

    private byte[] BuildPortableZipBytes()
    {
        var tempZip = Path.Combine(_root, "fixture-" + Guid.NewGuid().ToString("N") + ".zip");
        using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
        {
            var       entry  = archive.CreateEntry("Parergon/Parergon.dll");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("updated-binary");
        }

        return File.ReadAllBytes(tempZip);
    }

    private static HttpClient CreateMockServer(
        string tagName,
        string pkgName,
        byte[] pkgBytes,
        string sha256,
        ICollection<string> requestedUrls)
    {
        return new HttpClient(new StubHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            requestedUrls.Add(url);
            if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
            {
                return JsonReleaseResponse(tagName, pkgName, pkgBytes.Length);
            }

            if (url.EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{sha256}  {pkgName}\n", Encoding.UTF8, "text/plain"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pkgBytes), };
        }));
    }

    private static HttpResponseMessage JsonReleaseResponse(string tagName, string pkgName, long size)
    {
        var json = $$"""
                     {
                       "tag_name": "{{tagName}}",
                       "draft": false,
                       "prerelease": false,
                       "html_url": "https://example.invalid/releases/tag/{{tagName}}",
                       "body": "## What's New\n- Faster rendering\n- Darkroom updater UI",
                       "assets": [
                         {
                           "name": "{{pkgName}}",
                           "browser_download_url": "https://example.invalid/download/{{pkgName}}",
                           "size": {{size}}
                         },
                         {
                           "name": "{{pkgName}}.sha256",
                           "browser_download_url": "https://example.invalid/download/{{pkgName}}.sha256",
                           "size": 96
                         }
                       ]
                     }
                     """;
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
