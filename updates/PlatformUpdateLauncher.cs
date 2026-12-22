using System.Diagnostics;

namespace Parergon.Updates;

/// <summary>准备完成后的平台安装执行计划。</summary>
public sealed record UpdateInstallPlan(
    PlatformPackageFormat Format,
    bool RequiresHostExit,
    string? HelperExecutablePath,
    IReadOnlyList<string> HelperArguments,
    string? ManualCommand,
    string? OpenPath);

/// <summary>
/// 跨平台安装启动器：Windows 便携包解压至暂存后移交原生 parergon-updater 覆写，
/// macOS 与 Linux 分别交由系统挂载 .dmg 或包管理器引导安装。
/// </summary>
public static class PlatformUpdateLauncher
{
    public static string UpdaterExecutableName =>
        OperatingSystem.IsWindows() ? "parergon-updater.exe" : "parergon-updater";

    public const string PackageManifestRelativePath = "tools/package-manifest.txt";

    public static UpdateInstallPlan PrepareInstallPlan(
        UpdateReleaseInfo release,
        string downloadedPackagePath,
        UpdateOptions options,
        int currentProcessId)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentException.ThrowIfNullOrWhiteSpace(downloadedPackagePath);
        ArgumentNullException.ThrowIfNull(options);

        var fullPackagePath = Path.GetFullPath(downloadedPackagePath);
        if (!File.Exists(fullPackagePath))
        {
            throw new FileNotFoundException("Downloaded update package was not found.", fullPackagePath);
        }

        return release.PackageFormat switch
        {
            PlatformPackageFormat.PortableZip => PreparePortableZipPlan(release, fullPackagePath, options,
                currentProcessId),
            PlatformPackageFormat.MacOsDmg => new UpdateInstallPlan(
                PlatformPackageFormat.MacOsDmg,
                RequiresHostExit: false,
                HelperExecutablePath: null,
                HelperArguments: [],
                ManualCommand: null,
                OpenPath: fullPackagePath),
            PlatformPackageFormat.LinuxDeb => new UpdateInstallPlan(
                PlatformPackageFormat.LinuxDeb,
                RequiresHostExit: false,
                HelperExecutablePath: null,
                HelperArguments: [],
                ManualCommand: $"sudo apt install \"{fullPackagePath}\"",
                OpenPath: Path.GetDirectoryName(fullPackagePath)),
            _ => throw new NotSupportedException($"Unsupported package format '{release.PackageFormat}'."),
        };
    }

    public static void ExecuteInstallPlan(UpdateInstallPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        switch (plan.Format)
        {
            case PlatformPackageFormat.PortableZip:
            {
                if (string.IsNullOrWhiteSpace(plan.HelperExecutablePath))
                {
                    throw new InvalidOperationException("HelperExecutablePath is required for PortableZip install.");
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = plan.HelperExecutablePath, UseShellExecute = false, CreateNoWindow = true,
                };
                foreach (var arg in plan.HelperArguments)
                {
                    startInfo.ArgumentList.Add(arg);
                }

                Process.Start(startInfo);
                break;
            }

            case PlatformPackageFormat.MacOsDmg:
            {
                if (string.IsNullOrWhiteSpace(plan.OpenPath))
                {
                    throw new InvalidOperationException("OpenPath is required for MacOsDmg install.");
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = "open", UseShellExecute = false, CreateNoWindow = true,
                };
                startInfo.ArgumentList.Add(plan.OpenPath);
                Process.Start(startInfo);
                break;
            }

            case PlatformPackageFormat.LinuxDeb:
            {
                if (string.IsNullOrWhiteSpace(plan.OpenPath))
                {
                    return;
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = "xdg-open", UseShellExecute = false, CreateNoWindow = true,
                };
                startInfo.ArgumentList.Add(plan.OpenPath);
                Process.Start(startInfo);
                break;
            }

            default:
                throw new NotSupportedException($"Unsupported package format '{plan.Format}'.");
        }
    }

    private static UpdateInstallPlan PreparePortableZipPlan(
        UpdateReleaseInfo release,
        string fullPackagePath,
        UpdateOptions options,
        int currentProcessId)
    {
        var fullUpdatesDir = Path.GetFullPath(options.UpdatesDirectory);
        var fullTargetDir  = Path.GetFullPath(options.ApplicationDirectory);
        var stagingRoot    = Path.Combine(fullUpdatesDir, $"staging-{release.Version}");
        var stagingPayload = PackageDownloader.ExtractPortableZipToStaging(fullPackagePath, stagingRoot);

        var helperName = UpdaterExecutableName;
        var sourceHelper = ResolveUpdaterHelperPath(stagingPayload, fullTargetDir, helperName)
                           ?? throw new FileNotFoundException(
                               $"Native updater helper '{helperName}' was not found in target or staging directory.",
                               Path.Combine(fullTargetDir, "tools", helperName));

        var runnerDir = Path.Combine(fullUpdatesDir, "runner");
        Directory.CreateDirectory(runnerDir);
        CleanupPreviousRunners(runnerDir);

        var ext        = Path.GetExtension(helperName);
        var runnerPath = Path.Combine(runnerDir, $"parergon-updater-{Guid.NewGuid():N}{ext}");
        File.Copy(sourceHelper, runnerPath, overwrite: true);

        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(sourceHelper);
            File.SetUnixFileMode(runnerPath, mode | UnixFileMode.UserExecute);
        }

        var logPath = Path.Combine(fullUpdatesDir, "parergon-updater.log");
        var args = new List<string>
        {
            "--pid",
            currentProcessId.ToString(),
            "--staging",
            stagingPayload,
            "--target",
            fullTargetDir,
            "--cleanup-staging",
            "--log",
            logPath,
        };

        var stagingManifestPath = Path.Combine(stagingPayload, "tools", "package-manifest.txt");
        if (File.Exists(stagingManifestPath))
        {
            args.Add("--manifest");
            args.Add(PackageManifestRelativePath);
        }

        if (!string.IsNullOrWhiteSpace(options.ExecutablePath))
        {
            args.Add("--launch");
            args.Add(Path.GetFullPath(options.ExecutablePath));
        }

        return new UpdateInstallPlan(
            PlatformPackageFormat.PortableZip,
            RequiresHostExit: true,
            HelperExecutablePath: runnerPath,
            HelperArguments: args,
            ManualCommand: null,
            OpenPath: null);
    }

    private static string? ResolveUpdaterHelperPath(string stagingPayload, string targetDirectory, string helperName)
    {
        // 优先使用已通过 SHA-256 校验的新版本更新器（确保具备新版本清单清理与参数支持），
        // 再依次回退至当前安装目录的 tools/ 以及历史根目录布局。
        string[] candidates =
        [
            Path.Combine(stagingPayload, "tools", helperName),
            Path.Combine(targetDirectory, "tools", helperName),
            Path.Combine(stagingPayload, helperName),
            Path.Combine(targetDirectory, helperName),
        ];
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static void CleanupPreviousRunners(string runnerDir)
    {
        foreach (var file in Directory.GetFiles(runnerDir))
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
