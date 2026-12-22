using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Parergon.Updates;
using Xunit;

namespace Parergon.Updates.Tests;

public sealed class UpdateManagerAndLauncherTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ParergonUpdatesMgrTests-" + Guid.NewGuid().ToString("N"));

    public UpdateManagerAndLauncherTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Check_and_download_flow_transitions_states_and_prepares_portable_zip_install_plan()
    {
        var appDir     = Path.Combine(_root, "app");
        var updatesDir = Path.Combine(_root, "updates");
        Directory.CreateDirectory(appDir);

        var helperName = PlatformUpdateLauncher.UpdaterExecutableName;
        await File.WriteAllTextAsync(Path.Combine(appDir, helperName), "stub-helper",
            TestContext.Current.CancellationToken);

        var zipBytes = BuildPortableZipBytes();
        var sha256   = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
        var pkgName  = "Parergon-1.2.0-win-x64.zip";

        using var http = CreateMockReleaseServer("v1.2.0", pkgName, zipBytes, sha256);
        var       logs = new List<string>();
        var options = new UpdateOptions
        {
            UpdatesDirectory          = updatesDir,
            ApplicationDirectory      = appDir,
            ExecutablePath            = Path.Combine(appDir, "Parergon.exe"),
            RuntimeIdentifierOverride = "win-x64",
            Log                       = logs.Add,
        };

        using var manager          = new UpdateManager(new AppVersion(1, 0, 0), options, http);
        var       observedStatuses = new List<UpdateStatus>();
        manager.StateChanged += snapshot => observedStatuses.Add(snapshot.Status);

        var checkedState = await manager.CheckForUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.UpdateAvailable, checkedState.Status);
        Assert.Equal(new AppVersion(1, 2, 0), checkedState.AvailableRelease!.Version);

        var readyState = await manager.DownloadAvailableUpdateAsync(TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.ReadyToInstall, readyState.Status);
        Assert.NotNull(readyState.DownloadedPackagePath);
        Assert.True(File.Exists(readyState.DownloadedPackagePath));

        Assert.Contains(UpdateStatus.Checking, observedStatuses);
        Assert.Contains(UpdateStatus.UpdateAvailable, observedStatuses);
        Assert.Contains(UpdateStatus.Downloading, observedStatuses);
        Assert.Contains(UpdateStatus.Verifying, observedStatuses);
        Assert.Contains(UpdateStatus.ReadyToInstall, observedStatuses);

        var plan = manager.PrepareInstall(currentProcessId: 4242);
        Assert.Equal(PlatformPackageFormat.PortableZip, plan.Format);
        Assert.True(plan.RequiresHostExit);
        Assert.NotNull(plan.HelperExecutablePath);
        Assert.True(File.Exists(plan.HelperExecutablePath));
        Assert.StartsWith(Path.Combine(updatesDir, "runner"), plan.HelperExecutablePath);
        Assert.Contains("--pid", plan.HelperArguments);
        Assert.Contains("4242", plan.HelperArguments);
        Assert.Contains("--staging", plan.HelperArguments);
        Assert.Contains("--target", plan.HelperArguments);
        Assert.Contains("--cleanup-staging", plan.HelperArguments);
        Assert.Contains("--launch", plan.HelperArguments);
        Assert.NotEmpty(logs);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_respects_skipped_version_unless_forced()
    {
        var zipBytes = BuildPortableZipBytes();
        var sha256   = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = CreateMockReleaseServer("v1.2.0", "Parergon-1.2.0-win-x64.zip", zipBytes, sha256);
        using var manager = new UpdateManager(
            new AppVersion(1, 0, 0),
            new UpdateOptions
            {
                UpdatesDirectory          = Path.Combine(_root, "updates"),
                ApplicationDirectory      = Path.Combine(_root, "app"),
                RuntimeIdentifierOverride = "win-x64",
            },
            http);

        var skipped = await manager.CheckForUpdatesAsync(skippedVersion: "1.2.0", ignoreSkipped: false,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.UpToDate, skipped.Status);
        Assert.Null(skipped.AvailableRelease);

        var forced = await manager.CheckForUpdatesAsync(skippedVersion: "1.2.0", ignoreSkipped: true,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.UpdateAvailable, forced.Status);
        Assert.Equal(new AppVersion(1, 2, 0), forced.AvailableRelease?.Version);
    }

    [Fact]
    public async Task DownloadAvailableUpdateAsync_cancellation_restores_UpdateAvailable_without_error()
    {
        var       pkgName = "Parergon-1.2.0-win-x64.zip";
        var       sha256  = new string('b', 64);
        using var cts     = new CancellationTokenSource();

        using var http = new HttpClient(new StubHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            if (url.EndsWith("/releases/latest", StringComparison.Ordinal))
            {
                return JsonReleaseResponse("v1.2.0", pkgName, 1024);
            }

            if (url.EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{sha256}  {pkgName}\n", Encoding.UTF8, "text/plain"),
                };
            }

            cts.Cancel();
            throw new TaskCanceledException("Simulated user cancellation.");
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

        await manager.CheckForUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);
        var canceledState = await manager.DownloadAvailableUpdateAsync(cts.Token);

        Assert.Equal(UpdateStatus.UpdateAvailable, canceledState.Status);
        Assert.Null(canceledState.ErrorMessage);
    }

    [Fact]
    public void PrepareInstallPlan_builds_non_exiting_plans_for_macos_dmg_and_linux_deb()
    {
        var options = new UpdateOptions
        {
            UpdatesDirectory = Path.Combine(_root, "updates"), ApplicationDirectory = Path.Combine(_root, "app"),
        };

        var dmgPath = Path.Combine(_root, "Parergon-1.2.0-osx-arm64.dmg");
        File.WriteAllBytes(dmgPath, [1, 2, 3]);
        var dmgRelease = new UpdateReleaseInfo(
            new AppVersion(1, 2, 0), "v1.2.0", "https://example.invalid", string.Empty, null,
            new ReleaseAsset("Parergon-1.2.0-osx-arm64.dmg", "https://example.invalid/dmg", 3),
            new ReleaseAsset("Parergon-1.2.0-osx-arm64.dmg.sha256", "https://example.invalid/sha", 96),
            PlatformPackageFormat.MacOsDmg,
            "osx-arm64");

        var dmgPlan = PlatformUpdateLauncher.PrepareInstallPlan(dmgRelease, dmgPath, options, 100);
        Assert.Equal(PlatformPackageFormat.MacOsDmg, dmgPlan.Format);
        Assert.False(dmgPlan.RequiresHostExit);
        Assert.Equal(Path.GetFullPath(dmgPath), dmgPlan.OpenPath);

        var debPath = Path.Combine(_root, "Parergon-1.2.0-linux-x64.deb");
        File.WriteAllBytes(debPath, [1, 2, 3]);
        var debRelease = dmgRelease with
        {
            PackageFormat = PlatformPackageFormat.LinuxDeb, RuntimeIdentifier = "linux-x64",
        };

        var debPlan = PlatformUpdateLauncher.PrepareInstallPlan(debRelease, debPath, options, 100);
        Assert.Equal(PlatformPackageFormat.LinuxDeb, debPlan.Format);
        Assert.False(debPlan.RequiresHostExit);
        Assert.Equal(Path.GetFullPath(_root), debPlan.OpenPath);
        Assert.Contains("sudo apt install", debPlan.ManualCommand);
        Assert.Contains(Path.GetFullPath(debPath), debPlan.ManualCommand);
    }

    [Fact]
    public async Task MirrorPrefix_can_be_updated_at_runtime_and_applies_to_next_check()
    {
        var zipBytes = BuildPortableZipBytes();
        var sha256   = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = CreateMockReleaseServer("v1.2.0", "Parergon-1.2.0-win-x64.zip", zipBytes, sha256);
        using var manager = new UpdateManager(
            new AppVersion(1, 0, 0),
            new UpdateOptions
            {
                UpdatesDirectory          = Path.Combine(_root, "updates"),
                ApplicationDirectory      = Path.Combine(_root, "app"),
                RuntimeIdentifierOverride = "win-x64",
            },
            http);

        manager.MirrorPrefix = "https://mirror.example.invalid/";
        var state = await manager.CheckForUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.UpdateAvailable, state.Status);
        Assert.StartsWith("https://mirror.example.invalid/https://example.invalid/download/",
            state.AvailableRelease!.PackageAsset.DownloadUrl,
            StringComparison.Ordinal);

        manager.MirrorPrefix = "   ";
        var resetState = await manager.CheckForUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.StartsWith("https://example.invalid/download/",
            resetState.AvailableRelease!.PackageAsset.DownloadUrl,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResetToIdle_clears_available_release_and_errors_without_disturbing_version()
    {
        var zipBytes = BuildPortableZipBytes();
        var sha256   = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

        using var http = CreateMockReleaseServer("v1.2.0", "Parergon-1.2.0-win-x64.zip", zipBytes, sha256);
        using var manager = new UpdateManager(
            new AppVersion(1, 0, 0),
            new UpdateOptions
            {
                UpdatesDirectory          = Path.Combine(_root, "updates"),
                ApplicationDirectory      = Path.Combine(_root, "app"),
                RuntimeIdentifierOverride = "win-x64",
            },
            http);

        var discovered = await manager.CheckForUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(UpdateStatus.UpdateAvailable, discovered.Status);
        Assert.NotNull(discovered.AvailableRelease);

        manager.ResetToIdle();
        Assert.Equal(UpdateStatus.Idle, manager.State.Status);
        Assert.Null(manager.State.AvailableRelease);
        Assert.Null(manager.State.DownloadedPackagePath);
        Assert.Null(manager.State.ErrorMessage);
        Assert.Equal(new AppVersion(1, 0, 0), manager.State.CurrentVersion);
    }

    [Fact]
    public void PrepareInstallPlan_prefers_tools_staging_updater_and_passes_manifest_when_present()
    {
        var appDir     = Path.Combine(_root, "app-tools");
        var updatesDir = Path.Combine(_root, "updates-tools");
        Directory.CreateDirectory(Path.Combine(appDir, "tools"));

        var helperName = PlatformUpdateLauncher.UpdaterExecutableName;
        File.WriteAllText(Path.Combine(appDir, "tools", helperName), "old-tools-helper");
        File.WriteAllText(Path.Combine(appDir, helperName), "old-root-helper");

        var zipPath = Path.Combine(_root, "Parergon-1.3.0-win-x64.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            WriteZipText(archive, "Parergon/Parergon.exe", "new-singlefile");
            WriteZipText(archive, $"Parergon/tools/{helperName}", "new-staging-helper");
            WriteZipText(archive, "Parergon/tools/package-manifest.txt",
                $"Parergon.exe\ntools/{helperName}\ntools/package-manifest.txt\n");
        }

        var release = new UpdateReleaseInfo(
            new AppVersion(1, 3, 0), "v1.3.0", "https://example.invalid", string.Empty, null,
            new ReleaseAsset("Parergon-1.3.0-win-x64.zip", "https://example.invalid/zip", 10),
            new ReleaseAsset("Parergon-1.3.0-win-x64.zip.sha256", "https://example.invalid/sha", 96),
            PlatformPackageFormat.PortableZip,
            "win-x64");
        var options = new UpdateOptions
        {
            UpdatesDirectory     = updatesDir,
            ApplicationDirectory = appDir,
            ExecutablePath       = Path.Combine(appDir, "Parergon.exe"),
        };

        var plan = PlatformUpdateLauncher.PrepareInstallPlan(release, zipPath, options, currentProcessId: 9001);
        Assert.NotNull(plan.HelperExecutablePath);
        Assert.Equal("new-staging-helper", File.ReadAllText(plan.HelperExecutablePath));
        var manifestIdx = plan.HelperArguments.ToList().IndexOf("--manifest");
        Assert.True(manifestIdx >= 0 && manifestIdx + 1 < plan.HelperArguments.Count);
        Assert.Equal(PlatformUpdateLauncher.PackageManifestRelativePath, plan.HelperArguments[manifestIdx + 1]);
    }

    private static void WriteZipText(ZipArchive archive, string entryName, string content)
    {
        var       entry  = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private byte[] BuildPortableZipBytes()
    {
        var tempZip = Path.Combine(_root, "fixture-" + Guid.NewGuid().ToString("N") + ".zip");
        using (var archive = ZipFile.Open(tempZip, ZipArchiveMode.Create))
        {
            var       entry  = archive.CreateEntry("Parergon/Parergon.dll");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write("new-dll");
        }

        return File.ReadAllBytes(tempZip);
    }

    private static HttpClient CreateMockReleaseServer(string tagName, string pkgName, byte[] pkgBytes, string sha256)
    {
        return new HttpClient(new StubHandler(request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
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
                       "body": "Release notes",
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
