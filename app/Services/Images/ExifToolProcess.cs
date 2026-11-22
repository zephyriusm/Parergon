using System.Diagnostics;
using System.Text;

namespace Parergon.App.Services.Images;

/// <summary>
/// Launches the bundled ExifTool executable or Perl script using absolute paths
/// and UTF-8 standard input, without passing image paths through a shell.
/// </summary>
public sealed class ExifToolProcess
{
    private const int TimeoutMilliseconds = 30_000;

    private static readonly string[] RequestedTags =
    [
        "FileName",
        "Make",
        "Model",
        "UniqueCameraModel",
        "LensMake",
        "LensModel",
        "FocalLength",
        "FocalLengthIn35mmFormat",
        "ISO",
        "ISOSpeed",
        "SensitivityType",
        "StandardOutputSensitivity",
        "RecommendedExposureIndex",
        "FNumber",
        "ExposureTime",
        "ExposureCompensation",
        "ExposureMode",
        "ExposureProgram",
        "MeteringMode",
        "Flash",
        "WhiteBalance",
        "ColorSpace",
        "ProfileDescription",
        "ColorSpaceData",
        "InteropIndex",
        "SRGBRendering",
        "DateTimeOriginal",
        "OffsetTimeOriginal",
        "SubSecTimeOriginal",
        "GPSLatitude",
        "GPSLongitude",
        "GPSAltitude",
        "GPSImgDirection",
        "Orientation",
        "Software",
        "Artist",
        "Copyright",
    ];

    private readonly string _executablePath;

    public ExifToolProcess()
        : this(ResolveDefaultExecutablePath())
    {
    }

    public ExifToolProcess(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _executablePath = Path.GetFullPath(executablePath);
    }

    public ExifToolProcessResult Read(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        EnsureRuntimeIsAvailable();
        var fullImagePath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullImagePath))
        {
            throw new FileNotFoundException("The image file for ExifTool metadata reading was not found.",
                fullImagePath);
        }

        var       startInfo = CreateStartInfo();
        using var process   = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("ExifTool process did not start.");
        }

        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask  = process.StandardError.ReadToEndAsync();
        using (var standardInput = process.StandardInput)
        {
            standardInput.WriteLine(fullImagePath);
        }

        if (!process.WaitForExit(TimeoutMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("ExifTool metadata reading timed out.");
        }

        var standardOutput = standardOutputTask.GetAwaiter().GetResult();
        var standardError  = standardErrorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(
                $"ExifTool exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        return new ExifToolProcessResult(standardOutput, ParseWarnings(standardError));
    }

    internal ProcessStartInfo CreateStartInfo()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName               = IsPerlScript ? "/usr/bin/perl" : _executablePath,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            RedirectStandardInput  = true,
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            StandardInputEncoding  = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding  = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        if (IsPerlScript)
        {
            // Invoke the interpreter directly: no PATH lookup, shell, or script
            // executable permission is needed in the macOS application bundle.
            startInfo.ArgumentList.Add(_executablePath);
        }

        // Perl can warn about an unsupported inherited locale.
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.ArgumentList.Add("-a");
        startInfo.ArgumentList.Add("-G1");
        startInfo.ArgumentList.Add("-json");
        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add("-s");
        startInfo.ArgumentList.Add("-charset");
        startInfo.ArgumentList.Add("filename=UTF8");
        foreach (var tag in RequestedTags)
        {
            startInfo.ArgumentList.Add($"-{tag}");
        }

        startInfo.ArgumentList.Add("-@");
        startInfo.ArgumentList.Add("-");

        return startInfo;
    }

    public static string ResolveDefaultExecutablePath()
    {
        return ResolveDefaultExecutablePath(AppContext.BaseDirectory, OperatingSystem.IsWindows());
    }

    internal static string ResolveDefaultExecutablePath(string baseDirectory, bool isWindows)
    {
        return Path.Combine(
            baseDirectory,
            "tools",
            "exiftool-13.59",
            isWindows ? "win_x64" : "perl",
            isWindows ? "exiftool.exe" : "exiftool.pl");
    }

    private bool IsPerlScript => Path.GetExtension(_executablePath).Equals(".pl", StringComparison.OrdinalIgnoreCase);

    private void EnsureRuntimeIsAvailable()
    {
        if (!File.Exists(_executablePath))
        {
            throw new FileNotFoundException("ExifTool executable was not deployed.", _executablePath);
        }

        var runtimeDirectory = Path.GetDirectoryName(_executablePath)
                               ?? throw new InvalidOperationException(
                                   "ExifTool executable path has no parent directory.");
        if (IsPerlScript)
        {
            foreach (var relativePath in new[] { "Image/ExifTool.pm", "File/RandomAccess.pm" })
            {
                var modulePath = Path.Combine(runtimeDirectory, "lib", relativePath);
                if (!File.Exists(modulePath))
                {
                    throw new FileNotFoundException("ExifTool Perl support files were not deployed.", modulePath);
                }
            }

            if (!File.Exists("/usr/bin/perl"))
            {
                throw new FileNotFoundException("The system Perl interpreter required by ExifTool was not found.",
                    "/usr/bin/perl");
            }

            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var supportDirectory = Path.Combine(runtimeDirectory, "exiftool_files");
        if (!Directory.Exists(supportDirectory))
        {
            throw new DirectoryNotFoundException(
                "ExifTool support files were not deployed beside exiftool.exe.");
        }
    }

    private static IReadOnlyList<string> ParseWarnings(string standardError)
    {
        return standardError
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }
}

public sealed record ExifToolProcessResult(
    string Json,
    IReadOnlyList<string> Warnings);
