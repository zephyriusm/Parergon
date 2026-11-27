using System.Diagnostics;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Templates;

public sealed record SamplePhotoRegistryOptions
{
    public string DirectoryPath
    {
        get;
        init;
    } = Path.Combine(AppContext.BaseDirectory, "assets", "samples");

    public string ManifestFileName
    {
        get;
        init;
    } = "samples.json";
}

/// <summary>
/// Loads shared preview sample photos and their preset metadata from <c>samples.json</c>.
/// Used by Studio's default preview, user template thumbnails, and offline built-in preview generation.
/// </summary>
public sealed class SamplePhotoRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly Dictionary<string, TemplatePreviewSample> _samples     = new(StringComparer.Ordinal);
    private readonly List<string>                              _warnings    = [];
    private readonly HashSet<string>                           _warningSet  = new(StringComparer.Ordinal);
    private readonly object                                    _warningSync = new();

    public SamplePhotoRegistry(SamplePhotoRegistryOptions? options = null)
    {
        options ??= new SamplePhotoRegistryOptions();
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DirectoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ManifestFileName);
        var directory    = Path.GetFullPath(options.DirectoryPath);
        var manifestPath = ResolveContainedPath(directory, options.ManifestFileName);
        if (manifestPath is null)
        {
            throw new ArgumentException("The sample manifest must be inside its registry directory.", nameof(options));
        }

        LoadManifest(directory, manifestPath);
    }

    public string? DefaultSampleId
    {
        get;
        private set;
    }

    public TemplatePreviewSample? DefaultSample =>
        DefaultSampleId is not null && _samples.TryGetValue(DefaultSampleId, out var sample) ? sample : null;

    public IReadOnlyDictionary<string, TemplatePreviewSample> Samples => _samples;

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

    public TemplatePreviewSample? TryGetSample(string? sampleId) =>
        !string.IsNullOrWhiteSpace(sampleId) && _samples.TryGetValue(sampleId, out var sample) ? sample : null;

    public TemplatePreviewSample? ResolveSample(string? sampleId) =>
        string.IsNullOrWhiteSpace(sampleId) ? DefaultSample : TryGetSample(sampleId);

    private void LoadManifest(string directory, string manifestPath)
    {
        SampleManifest? manifest;
        try
        {
            if (!File.Exists(manifestPath))
            {
                AddWarning($"Sample registry '{manifestPath}' was not found.");
                return;
            }

            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize<SampleManifest>(stream, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            AddWarning($"Sample registry '{manifestPath}' could not be loaded: {exception.Message}");
            return;
        }

        if (manifest is null || manifest.Version != 1 || manifest.Samples.ValueKind != JsonValueKind.Object)
        {
            AddWarning("The sample registry must declare version 1 and a samples object.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in manifest.Samples.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || !seen.Add(item.Name))
            {
                _samples.Remove(item.Name);
                AddWarning($"Sample registry contains an empty or duplicate sample id '{item.Name}'; it was ignored.");
                continue;
            }

            try
            {
                var registration = item.Value.Deserialize<TemplatePreviewSampleRegistration>(JsonOptions);
                var sample       = LoadSample(directory, item.Name, registration);
                if (sample is not null)
                {
                    _samples.Add(item.Name, sample);
                }
            }
            catch (JsonException exception)
            {
                AddWarning($"Preview sample '{item.Name}' is invalid: {exception.Message}");
            }
        }

        if (string.IsNullOrWhiteSpace(manifest.DefaultSample) || !_samples.ContainsKey(manifest.DefaultSample))
        {
            AddWarning("The sample registry must declare a valid defaultSample.");
            return;
        }

        DefaultSampleId = manifest.DefaultSample;
    }

    private TemplatePreviewSample? LoadSample(
        string directory, string id, TemplatePreviewSampleRegistration? registration)
    {
        var samplePath = ResolveContainedPath(directory, registration?.File);
        if (samplePath is null ||
            !string.Equals(Path.GetExtension(samplePath), ".png", StringComparison.OrdinalIgnoreCase))
        {
            AddWarning($"Preview sample '{id}' must name a PNG inside the registry directory.");
            return null;
        }

        var sample = new TemplatePreviewSample(samplePath, registration!);
        try
        {
            TemplatePreviewSourceLoader.OpenSample(sample);
            return sample;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidOperationException or NotSupportedException
                                              or FormatException or ImageLoadException)
        {
            AddWarning($"Preview sample '{id}' is invalid: {exception.Message}");
            return null;
        }
    }

    internal static string? ResolveContainedPath(string directory, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)
                                                    || relativePath.Contains(':')
                                                    || relativePath.Split('/', '\\')
                                                        .Any(part => part is "" or "." or ".."))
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
            if (!absolutePath.StartsWith(prefix, comparison))
            {
                return null;
            }

            for (DirectoryInfo? parent = new(Path.GetDirectoryName(absolutePath)!);
                 parent is not null;
                 parent = parent.Parent)
            {
                if (string.Equals(Path.TrimEndingDirectorySeparator(parent.FullName),
                        Path.TrimEndingDirectorySeparator(directory), comparison))
                {
                    break;
                }

                if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return null;
                }
            }

            return absolutePath;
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
            if (_warningSet.Add(warning))
            {
                _warnings.Add(warning);
                Trace.TraceWarning(warning);
            }
        }
    }

    private sealed class SampleManifest
    {
        public int Version
        {
            get;
            init;
        }

        public string? DefaultSample
        {
            get;
            init;
        }

        public JsonElement Samples
        {
            get;
            init;
        }
    }
}
