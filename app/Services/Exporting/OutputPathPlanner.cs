using Watermark.App.Models.Exporting;
using Watermark.App.Models.Images;
using Watermark.App.Models.Native;

namespace Watermark.App.Services.Exporting;

public sealed class OutputPathPlanner {
    public string CreateAvailablePath(
        string destinationFolder,
        string sourcePath,
        ImageFileFormat sourceFormat,
        NativeImageFormat outputFormat,
        OutputFormatMode formatMode,
        ISet<string> reservedPaths) {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(reservedPaths);

        var extension = ResolveExtension(sourcePath, sourceFormat, outputFormat, formatMode);
        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        for (var suffix = 0; suffix < int.MaxValue; suffix++) {
            var suffixText = suffix == 0 ? string.Empty : $"_{suffix:00}";
            var candidate = Path.GetFullPath(Path.Combine(
                destinationFolder,
                $"{stem}_watermarked{suffixText}{extension}"));
            if (File.Exists(candidate)
                || Directory.Exists(candidate)
                || !reservedPaths.Add(candidate)) {
                continue;
            }

            return candidate;
        }

        throw new IOException($"No available output name could be found for '{sourcePath}'.");
    }

    public static ISet<string> CreateReservationSet() {
        return new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
    }

    private static string ResolveExtension(
        string sourcePath,
        ImageFileFormat sourceFormat,
        NativeImageFormat outputFormat,
        OutputFormatMode formatMode) {
        if (outputFormat == NativeImageFormat.Png) {
            return ".png";
        }

        if (formatMode == OutputFormatMode.Auto
            && sourceFormat == ImageFileFormat.Jpeg
            && string.Equals(Path.GetExtension(sourcePath), ".jpeg", StringComparison.OrdinalIgnoreCase)) {
            return ".jpeg";
        }

        return ".jpg";
    }
}
