using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Resolves fixed built-in previews by template ID. Legacy registries also
/// match the saved-content key. Missing assets leave the renderer available.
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
        if (options.ManifestFileName == "template-previews.json" && !File.Exists(manifestPath)) {
            var legacyPath = Path.Combine(directory, "previews.json");
            if (File.Exists(legacyPath)) {
                manifestPath = legacyPath;
            }
        }
        LoadManifest(directory, manifestPath);
        var libraryManifestPath = Path.Combine(directory, "library-previews.json");
        if (options.ManifestFileName == "template-previews.json" && File.Exists(libraryManifestPath)) {
            LoadManifest(directory, libraryManifestPath);
        }
    }

    public IReadOnlyList<string> Warnings {
        get {
            lock (_warningSync) {
                return _warnings.ToArray();
            }
        }
    }

    public TemplatePreviewSample? TryGetSample(string presetId) =>
        _resources.TryGetValue(presetId, out var resource) ? resource.Sample : null;

    /// <summary>
    /// Returns a caller-owned bitmap for a built-in request. It never enlarges
    /// a smaller registered image.
    /// </summary>
    public Bitmap? TryLoad(TemplateThumbnailRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Template);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.TargetLongEdge);
        if (!request.UseRegisteredPreview
            || !_resources.TryGetValue(request.Template.Definition.Id, out var resource)
            || (!resource.FixedPreview && !string.Equals(resource.ThumbnailKey, request.Key, StringComparison.Ordinal))
            || Math.Max(resource.Width, resource.Height) < request.TargetLongEdge) {
            return null;
        }

        return LoadBitmap(resource, request.TargetLongEdge);
    }

    /// <summary>Loads the developer-selected library card, independently of a design's editable content.</summary>
    public Bitmap? TryLoadFixedPreview(string thumbnailId, int targetLongEdge = 320) {
        ArgumentException.ThrowIfNullOrWhiteSpace(thumbnailId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetLongEdge);
        return _resources.TryGetValue(thumbnailId, out var resource) && resource.FixedPreview
            ? LoadBitmap(resource, targetLongEdge) : null;
    }

    private Bitmap? LoadBitmap(PreviewResource resource, int targetLongEdge) {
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
            if (longEdge > targetLongEdge) {
                var scale = targetLongEdge / (double)longEdge;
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
        if (manifest is null || manifest.Version is not (1 or 2 or 3 or 4) || manifest.Previews is null) {
            AddWarning("Template preview registry must declare version 1, 2, 3 or 4 and a previews array.");
            return;
        }
        if (manifest.Version >= 2 && manifest.Samples.ValueKind != JsonValueKind.Object) {
            AddWarning("Template preview registry version 2, 3 or 4 requires a samples object.");
            return;
        }
        var samples = manifest.Version >= 2
            ? LoadSamples(directory, manifest.Samples, requireHash: manifest.Version < 4)
            : new Dictionary<string, TemplatePreviewSample>(StringComparer.Ordinal);
        foreach (var entry in manifest.Previews) {
            var width = manifest.Version == 4 && entry?.Size is { Length: 2 } size ? size[0] : entry?.Width ?? 0;
            var height = manifest.Version == 4 && entry?.Size is { Length: 2 } sizeValue ? sizeValue[1] : entry?.Height ?? 0;
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)
                || (manifest.Version < 4 && string.IsNullOrWhiteSpace(entry.ThumbnailKey))
                || (manifest.Version == 4 && entry.Size is not { Length: 2 })
                || width <= 0 || height <= 0) {
                AddWarning("Template preview registry contains an incomplete entry; it was ignored.");
                continue;
            }
            var path = ResolveContainedPath(directory, entry.File);
            if (path is null || !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase)) {
                AddWarning($"Template preview '{entry.Id}' must name a PNG inside the registry directory.");
                continue;
            }
            TemplatePreviewSample? sample = null;
            if (manifest.Version >= 2) {
                if (string.IsNullOrWhiteSpace(entry.SampleId) || !samples.TryGetValue(entry.SampleId, out sample)) {
                    AddWarning($"Template preview '{entry.Id}' must reference a valid sampleId.");
                    continue;
                }
            }
            else if (entry.Sample is { } registration) {
                sample = LoadSample(directory, entry.Id, registration, requireHash: true);
                if (sample is null) {
                    continue;
                }
            }
            if (!_resources.TryAdd(entry.Id, new PreviewResource(
                entry.Id, path, entry.ThumbnailKey, width, height, sample, manifest.Version == 4))) {
                AddWarning($"Template preview registry contains duplicate id '{entry.Id}'; the later entry was ignored.");
            }
        }
    }

    private Dictionary<string, TemplatePreviewSample> LoadSamples(
        string directory, JsonElement registrations, bool requireHash) {
        var samples = new Dictionary<string, TemplatePreviewSample>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in registrations.EnumerateObject()) {
            if (string.IsNullOrWhiteSpace(item.Name) || !seen.Add(item.Name)) {
                samples.Remove(item.Name);
                AddWarning($"Template preview registry contains an empty or duplicate sample id '{item.Name}'; it was ignored.");
                continue;
            }
            try {
                var registration = item.Value.Deserialize<TemplatePreviewSampleRegistration>(JsonOptions);
                var sample = LoadSample(directory, item.Name, registration, requireHash);
                if (sample is not null) {
                    samples.Add(item.Name, sample);
                }
            }
            catch (JsonException exception) {
                AddWarning($"Template preview sample '{item.Name}' is invalid: {exception.Message}");
            }
        }
        return samples;
    }

    private TemplatePreviewSample? LoadSample(
        string directory, string id, TemplatePreviewSampleRegistration? registration, bool requireHash) {
        if (requireHash && registration?.Sha256 is null) {
            AddWarning($"Template preview sample '{id}' requires a SHA-256 hash in this registry version.");
            return null;
        }
        var samplePath = ResolveContainedPath(directory, registration?.File);
        if (samplePath is null || !string.Equals(Path.GetExtension(samplePath), ".png", StringComparison.OrdinalIgnoreCase)) {
            AddWarning($"Template preview sample '{id}' must name a PNG inside the registry directory.");
            return null;
        }
        var sample = new TemplatePreviewSample(samplePath, registration!);
        try {
            // Only the small bundled sample is inspected; no master photo or metadata backend is used.
            TemplatePreviewSourceLoader.OpenSample(sample);
            return sample;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or FormatException
            or ImageLoadException) {
            AddWarning($"Template preview sample '{id}' is invalid: {exception.Message}");
            return null;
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

    private sealed record PreviewResource(string Id, string AbsolutePath, string? ThumbnailKey,
        int Width, int Height, TemplatePreviewSample? Sample, bool FixedPreview);

    private sealed class PreviewManifest {
        public int Version { get; init; }
        public JsonElement Samples { get; init; }
        public List<PreviewEntry?>? Previews { get; init; }
    }

    private sealed class PreviewEntry {
        public string? Id { get; init; }
        public string? File { get; init; }
        public string? ThumbnailKey { get; init; }
        public int[]? Size { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public string? SampleId { get; init; }
        public TemplatePreviewSampleRegistration? Sample { get; init; }
    }
}
