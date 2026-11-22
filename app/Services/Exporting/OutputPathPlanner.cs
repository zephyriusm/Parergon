using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Exporting;

public enum FileNameSuffixValidationError
{
    None,
    TooLong,
    InvalidCharacters,
}

public sealed class OutputPathPlanner
{
    public const string DefaultFileNameSuffix   = "_watermarked";
    public const int    MaxFileNameSuffixLength = 64;

    private static readonly char[] ForbiddenFileNameCharacters =
    [
        '/', '\\', ':', '*', '?', '"', '<', '>', '|',
    ];

    public static FileNameSuffixValidationError ValidateFileNameSuffix(string? suffix)
    {
        if (string.IsNullOrEmpty(suffix))
        {
            return FileNameSuffixValidationError.None;
        }

        if (suffix.Length > MaxFileNameSuffixLength)
        {
            return FileNameSuffixValidationError.TooLong;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        foreach (var ch in suffix)
        {
            if (char.IsControl(ch)
                || Array.IndexOf(ForbiddenFileNameCharacters, ch) >= 0
                || Array.IndexOf(invalidChars, ch) >= 0)
            {
                return FileNameSuffixValidationError.InvalidCharacters;
            }
        }

        return FileNameSuffixValidationError.None;
    }

    public static bool IsValidFileNameSuffix(string? suffix) =>
        ValidateFileNameSuffix(suffix) == FileNameSuffixValidationError.None;

    public string CreateAvailablePath(
        string destinationFolder,
        string sourcePath,
        ImageFileFormat sourceFormat,
        NativeImageFormat outputFormat,
        OutputFormatMode formatMode,
        ISet<string> reservedPaths) =>
        CreateAvailablePath(destinationFolder, sourcePath, sourceFormat, outputFormat, formatMode, reservedPaths,
            DefaultFileNameSuffix);

    public string CreateAvailablePath(
        string destinationFolder,
        string sourcePath,
        ImageFileFormat sourceFormat,
        NativeImageFormat outputFormat,
        OutputFormatMode formatMode,
        ISet<string> reservedPaths,
        string? fileNameSuffix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(reservedPaths);
        if (!IsValidFileNameSuffix(fileNameSuffix))
        {
            throw new ArgumentException(
                "The output file name suffix contains invalid characters or exceeds the maximum length.",
                nameof(fileNameSuffix));
        }

        var extension      = ResolveExtension(sourcePath, sourceFormat, outputFormat, formatMode);
        var stem           = Path.GetFileNameWithoutExtension(sourcePath);
        var resolvedSuffix = fileNameSuffix ?? string.Empty;
        for (var suffix = 0; suffix < int.MaxValue; suffix++)
        {
            var suffixText = suffix == 0 ? string.Empty : $"_{suffix:00}";
            var candidate = Path.GetFullPath(Path.Combine(
                destinationFolder,
                $"{stem}{resolvedSuffix}{suffixText}{extension}"));
            if (File.Exists(candidate)
                || Directory.Exists(candidate)
                || !reservedPaths.Add(candidate))
            {
                continue;
            }

            return candidate;
        }

        throw new IOException($"No available output name could be found for '{sourcePath}'.");
    }

    public static ISet<string> CreateReservationSet()
    {
        return new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
    }

    private static string ResolveExtension(
        string sourcePath,
        ImageFileFormat sourceFormat,
        NativeImageFormat outputFormat,
        OutputFormatMode formatMode)
    {
        if (outputFormat == NativeImageFormat.Png)
        {
            return ".png";
        }

        if (formatMode == OutputFormatMode.Auto
            && sourceFormat == ImageFileFormat.Jpeg
            && string.Equals(Path.GetExtension(sourcePath), ".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return ".jpeg";
        }

        return ".jpg";
    }
}
