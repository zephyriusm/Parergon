using System.Diagnostics;
using System.Text;

namespace Parergon.App.Services.Images;

/// <summary>
/// Windows ExifTool launcher. It uses an absolute executable path and UTF-8
/// standard input so image paths never enter a shell command string.
/// </summary>
public sealed class ExifToolProcess {
    private const int TimeoutMilliseconds = 30_000;

    private static readonly string[] RequestedTags = [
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
        : this(ResolveDefaultExecutablePath()) {
    }

    public ExifToolProcess(string executablePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _executablePath = Path.GetFullPath(executablePath);
    }

    public ExifToolProcessResult Read(string imagePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        EnsureRuntimeIsAvailable();
        var fullImagePath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullImagePath)) {
            throw new FileNotFoundException("The image file for ExifTool metadata reading was not found.", fullImagePath);
        }

        var startInfo = new ProcessStartInfo {
            FileName = _executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        // The bundled Perl runtime can warn about an unsupported inherited locale.
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.ArgumentList.Add("-a");
        startInfo.ArgumentList.Add("-G1");
        startInfo.ArgumentList.Add("-json");
        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add("-s");
        startInfo.ArgumentList.Add("-charset");
        startInfo.ArgumentList.Add("filename=UTF8");
        foreach (var tag in RequestedTags) {
            startInfo.ArgumentList.Add($"-{tag}");
        }

        startInfo.ArgumentList.Add("-@");
        startInfo.ArgumentList.Add("-");

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start()) {
            throw new InvalidOperationException("ExifTool process did not start.");
        }

        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();
        using (var standardInput = process.StandardInput) {
            standardInput.WriteLine(fullImagePath);
        }

        if (!process.WaitForExit(TimeoutMilliseconds)) {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("ExifTool metadata reading timed out.");
        }

        var standardOutput = standardOutputTask.GetAwaiter().GetResult();
        var standardError = standardErrorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0) {
            throw new InvalidDataException(
                $"ExifTool exited with code {process.ExitCode}: {standardError.Trim()}");
        }

        return new ExifToolProcessResult(standardOutput, ParseWarnings(standardError));
    }

    public static string ResolveDefaultExecutablePath() {
        return Path.Combine(
            AppContext.BaseDirectory,
            "tools",
            "exiftool-13.59",
            "win_x64",
            "exiftool.exe");
    }

    private void EnsureRuntimeIsAvailable() {
        if (!File.Exists(_executablePath)) {
            throw new FileNotFoundException("ExifTool executable was not deployed.", _executablePath);
        }

        var runtimeDirectory = Path.GetDirectoryName(_executablePath)
            ?? throw new InvalidOperationException("ExifTool executable path has no parent directory.");
        var supportDirectory = Path.Combine(runtimeDirectory, "exiftool_files");
        if (!Directory.Exists(supportDirectory)) {
            throw new DirectoryNotFoundException(
                "ExifTool support files were not deployed beside exiftool.exe.");
        }
    }

    private static IReadOnlyList<string> ParseWarnings(string standardError) {
        return standardError
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }
}

public sealed record ExifToolProcessResult(
    string Json,
    IReadOnlyList<string> Warnings);
