using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Resolves caller-owned fixed library previews by thumbnail ID from the
/// published v4 catalog. Missing assets are reported without dynamic rendering.
/// </summary>
public sealed class TemplatePreviewRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Dictionary<string, PreviewResource> _resources   = new(StringComparer.Ordinal);
    private readonly HashSet<string>                     _warnings    = new(StringComparer.Ordinal);
    private readonly object                              _warningSync = new();

    public TemplatePreviewRegistry(TemplatePreviewRegistryOptions? options = null)
    {
        options ??= new TemplatePreviewRegistryOptions();
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DirectoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ManifestFileName);
        var directory    = Path.GetFullPath(options.DirectoryPath);
        var manifestPath = ResolveContainedPath(directory, options.ManifestFileName);
        if (manifestPath is null)
        {
            throw new ArgumentException("The preview manifest must be inside its registry directory.", nameof(options));
        }

        LoadManifest(directory, manifestPath);
    }

    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_warningSync)
            {
                return _warnings.ToArray();
            }
        }
    }

    public TemplatePreviewSample? TryGetSample(string presetId) =>
        _resources.TryGetValue(presetId, out var resource) ? resource.Sample : null;

    /// <summary>Loads the developer-selected library card, independently of a design's editable content.</summary>
    public Bitmap? TryLoadFixedPreview(string thumbnailId, int targetLongEdge = 320)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(thumbnailId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetLongEdge);
        return _resources.TryGetValue(thumbnailId, out var resource)
            ? LoadBitmap(resource, targetLongEdge)
            : null;
    }

    private Bitmap? LoadBitmap(PreviewResource resource, int targetLongEdge)
    {
        Bitmap? bitmap = null;
        try
        {
            using var  stream    = File.OpenRead(resource.AbsolutePath);
            Span<byte> signature = stackalloc byte[8];
            if (stream.Read(signature) != signature.Length
                || !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            {
                AddWarning($"Template preview '{resource.Id}' is not a PNG: '{resource.AbsolutePath}'.");
                return null;
            }

            stream.Position = 0;
            bitmap          = new Bitmap(stream);
            if (bitmap.PixelSize != new PixelSize(resource.Width, resource.Height))
            {
                AddWarning($"Template preview '{resource.Id}' dimensions do not match its registration.");
                return null;
            }

            var longEdge = Math.Max(resource.Width, resource.Height);
            if (longEdge > targetLongEdge)
            {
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
                                              or FormatException or ExternalException)
        {
            AddWarning($"Template preview '{resource.Id}' could not be loaded: {exception.Message}");
            return null;
        }
        finally
        {
            bitmap?.Dispose();
        }
    }

    private void LoadManifest(string directory, string manifestPath)
    {
        PreviewManifest? manifest;
        try
        {
            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize<PreviewManifest>(stream, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            AddWarning($"Template preview registry '{manifestPath}' could not be loaded: {exception.Message}");
            return;
        }

        if (manifest is null || manifest.Version != 4 || manifest.Previews is null
            || manifest.Samples.ValueKind != JsonValueKind.Object)
        {
            AddWarning("The library preview registry must declare version 4, a samples object and a previews array.");
            return;
        }

        var samples = LoadSamples(directory, manifest.Samples);
        foreach (var entry in manifest.Previews)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)
                              || entry.Size is not { Length: 2 } size || size[0] <= 0 || size[1] <= 0)
            {
                AddWarning("Template preview registry contains an incomplete entry; it was ignored.");
                continue;
            }

            var path = ResolveContainedPath(directory, entry.File);
            if (path is null || !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            {
                AddWarning($"Template preview '{entry.Id}' must name a PNG inside the registry directory.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.SampleId) || !samples.TryGetValue(entry.SampleId, out var sample))
            {
                AddWarning($"Template preview '{entry.Id}' must reference a valid sampleId.");
                continue;
            }

            if (!_resources.TryAdd(entry.Id, new PreviewResource(entry.Id, path, size[0], size[1], sample)))
            {
                AddWarning(
                    $"Template preview registry contains duplicate id '{entry.Id}'; the later entry was ignored.");
            }
        }
    }

    private Dictionary<string, TemplatePreviewSample> LoadSamples(
        string directory, JsonElement registrations)
    {
        var samples = new Dictionary<string, TemplatePreviewSample>(StringComparer.Ordinal);
        var seen    = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in registrations.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || !seen.Add(item.Name))
            {
                samples.Remove(item.Name);
                AddWarning(
                    $"Template preview registry contains an empty or duplicate sample id '{item.Name}'; it was ignored.");
                continue;
            }

            try
            {
                var registration = item.Value.Deserialize<TemplatePreviewSampleRegistration>(JsonOptions);
                var sample       = LoadSample(directory, item.Name, registration);
                if (sample is not null)
                {
                    samples.Add(item.Name, sample);
                }
            }
            catch (JsonException exception)
            {
                AddWarning($"Template preview sample '{item.Name}' is invalid: {exception.Message}");
            }
        }

        return samples;
    }

    private TemplatePreviewSample? LoadSample(
        string directory, string id, TemplatePreviewSampleRegistration? registration)
    {
        var samplePath = ResolveContainedPath(directory, registration?.File);
        if (samplePath is null ||
            !string.Equals(Path.GetExtension(samplePath), ".png", StringComparison.OrdinalIgnoreCase))
        {
            AddWarning($"Template preview sample '{id}' must name a PNG inside the registry directory.");
            return null;
        }

        var sample = new TemplatePreviewSample(samplePath, registration!);
        try
        {
            // Only the small bundled sample is inspected; no master photo or metadata backend is used.
            TemplatePreviewSourceLoader.OpenSample(sample);
            return sample;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidOperationException or NotSupportedException
                                              or FormatException
                                              or ImageLoadException)
        {
            AddWarning($"Template preview sample '{id}' is invalid: {exception.Message}");
            return null;
        }
    }

    private static string? ResolveContainedPath(string directory, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)
                                                    || relativePath.Split('/', '\\')
                                                        .Contains("..", StringComparer.Ordinal))
        {
            return null;
        }

        try
        {
            var absolutePath = Path.GetFullPath(Path.Combine(directory, relativePath));
            var prefix       = Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return absolutePath.StartsWith(prefix, comparison) ? absolutePath : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            return null;
        }
    }

    private void AddWarning(string warning)
    {
        lock (_warningSync)
        {
            if (_warnings.Add(warning))
            {
                Trace.TraceWarning(warning);
            }
        }
    }

    private sealed record PreviewResource(
        string Id,
        string AbsolutePath,
        int Width,
        int Height,
        TemplatePreviewSample Sample);

    private sealed class PreviewManifest
    {
        public int Version
        {
            get;
            init;
        }

        public JsonElement Samples
        {
            get;
            init;
        }

        public List<PreviewEntry?>? Previews
        {
            get;
            init;
        }
    }

    private sealed class PreviewEntry
    {
        public string? Id
        {
            get;
            init;
        }

        public string? File
        {
            get;
            init;
        }

        public int[]? Size
        {
            get;
            init;
        }

        public string? SampleId
        {
            get;
            init;
        }
    }
}
