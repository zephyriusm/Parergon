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

        var helperName         = UpdaterExecutableName;
        var appHelperCandidate = Path.Combine(fullTargetDir, helperName);
        var stgHelperCandidate = Path.Combine(stagingPayload, helperName);
        var sourceHelper = File.Exists(appHelperCandidate)
            ? appHelperCandidate
            : File.Exists(stgHelperCandidate)
                ? stgHelperCandidate
                : throw new FileNotFoundException(
                    $"Native updater helper '{helperName}' was not found in target or staging directory.",
                    appHelperCandidate);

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
