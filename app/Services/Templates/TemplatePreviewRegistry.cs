using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Resolves pre-rendered previews by stable template ID and exact saved-content
/// key. Missing or outdated assets leave the existing renderer available.
/// </summary>
public sealed class TemplatePreviewRegistry {
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private readonly Dictionary<string, PreviewResource> _resources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warnings = new(StringComparer.Ordinal);
    private readonly object _warningSync = new();

    public TemplatePreviewRegistry(TemplatePreviewRegistryOptions? options = null) {
        options ??= new TemplatePreviewRegistryOptions();
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DirectoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ManifestFileName);
        var directory = Path.GetFullPath(options.DirectoryPath);
        var manifestPath = ResolveContainedPath(directory, options.ManifestFileName);
        if (manifestPath is null) {
            throw new ArgumentException("The preview manifest must be inside its registry directory.", nameof(options));
        }
        LoadManifest(directory, manifestPath);
    }

    public IReadOnlyList<string> Warnings {
        get {
            lock (_warningSync) {
                return _warnings.ToArray();
            }
        }
    }

    /// <summary>
    /// Returns a caller-owned bitmap only when its registered content matches
    /// this request. It never enlarges a smaller registered image.
    /// </summary>
    public Bitmap? TryLoad(TemplateThumbnailRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Template);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.TargetLongEdge);
        if (!_resources.TryGetValue(request.Template.Definition.Id, out var resource)
            || !string.Equals(resource.ThumbnailKey, request.Key, StringComparison.Ordinal)
            || Math.Max(resource.Width, resource.Height) < request.TargetLongEdge) {
            return null;
        }

        Bitmap? bitmap = null;
        try {
            using var stream = File.OpenRead(resource.AbsolutePath);
            Span<byte> signature = stackalloc byte[8];
            if (stream.Read(signature) != signature.Length
                || !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) {
                AddWarning($"Template preview '{resource.Id}' is not a PNG: '{resource.AbsolutePath}'.");
                return null;
            }
            stream.Position = 0;
            bitmap = new Bitmap(stream);
            if (bitmap.PixelSize != new PixelSize(resource.Width, resource.Height)) {
                AddWarning($"Template preview '{resource.Id}' dimensions do not match its registration.");
                return null;
            }

            var longEdge = Math.Max(resource.Width, resource.Height);
            if (longEdge > request.TargetLongEdge) {
                var scale = request.TargetLongEdge / (double)longEdge;
                return bitmap.CreateScaledBitmap(new PixelSize(
                    Math.Max(1, (int)Math.Round(resource.Width * scale)),
                    Math.Max(1, (int)Math.Round(resource.Height * scale))),
                    BitmapInterpolationMode.HighQuality);
            }
            var result = bitmap;
            bitmap = null;
            return result;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException
            or FormatException or ExternalException) {
            AddWarning($"Template preview '{resource.Id}' could not be loaded: {exception.Message}");
            return null;
        }
        finally {
            bitmap?.Dispose();
        }
    }

    private void LoadManifest(string directory, string manifestPath) {
        PreviewManifest? manifest;
        try {
            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize<PreviewManifest>(stream, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
            AddWarning($"Template preview registry '{manifestPath}' could not be loaded: {exception.Message}");
            return;
        }
        if (manifest is null || manifest.Version != 1 || manifest.Previews is null) {
            AddWarning("Template preview registry must declare version 1 and a previews array.");
            return;
        }
        foreach (var entry in manifest.Previews) {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)
                || string.IsNullOrWhiteSpace(entry.ThumbnailKey)
                || entry.Width <= 0 || entry.Height <= 0) {
                AddWarning("Template preview registry contains an incomplete entry; it was ignored.");
                continue;
            }
            var path = ResolveContainedPath(directory, entry.File);
            if (path is null || !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)) {
                AddWarning($"Template preview '{entry.Id}' must name a PNG inside the registry directory.");
                continue;
            }
            if (!_resources.TryAdd(entry.Id, new PreviewResource(
                entry.Id, path, entry.ThumbnailKey, entry.Width, entry.Height))) {
                AddWarning($"Template preview registry contains duplicate id '{entry.Id}'; the later entry was ignored.");
            }
        }
    }

    private static string? ResolveContainedPath(string directory, string? relativePath) {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)
            || relativePath.Split('/', '\\').Contains("..", StringComparer.Ordinal)) {
            return null;
        }
        try {
            var absolutePath = Path.GetFullPath(Path.Combine(directory, relativePath));
            var prefix = Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return absolutePath.StartsWith(prefix, comparison) ? absolutePath : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }

    private void AddWarning(string warning) {
        lock (_warningSync) {
            if (_warnings.Add(warning)) {
                Trace.TraceWarning(warning);
            }
        }
    }

    private sealed record PreviewResource(string Id, string AbsolutePath, string ThumbnailKey, int Width, int Height);

    private sealed class PreviewManifest {
        public int Version { get; init; }
        public List<PreviewEntry?>? Previews { get; init; }
    }

    private sealed class PreviewEntry {
        public string? Id { get; init; }
        public string? File { get; init; }
        public string? ThumbnailKey { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
    }
}
