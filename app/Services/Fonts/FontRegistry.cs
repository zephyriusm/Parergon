using System.Text.Json;
using Watermark.App.Models.Fonts;

namespace Watermark.App.Services.Fonts;

/// <summary>
/// Resolves application-owned fonts from the explicit fonts.json registry.
/// Directory scanning and family/weight matching are intentionally absent from
/// v5: a template names a stable fontId and managed code returns its final path.
/// </summary>
public sealed class FontRegistry
{
    private static readonly StringComparer IdComparer = StringComparer.Ordinal;
    private readonly FontRegistryOptions _options;
    private readonly IReadOnlyDictionary<string, FontResource> _resources;
    private readonly string? _defaultFontId;

    public FontRegistry()
        : this(new FontRegistryOptions(
            Path.Combine(AppContext.BaseDirectory, "assets", "fonts")))
    {
    }

    public FontRegistry(FontRegistryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.FontDirectory);

        _options = options with
        {
            FontDirectory = Path.GetFullPath(options.FontDirectory),
            ManifestPath = ResolveManifestPath(options),
        };

        var load = Load(_options);
        _resources = load.Resources;
        _defaultFontId = load.DefaultFontId;
        Warnings = load.Warnings;
    }

    public IReadOnlyList<FontResource> Resources => _resources.Values.ToArray();

    public IReadOnlyList<FontResource> AvailableResources => _resources.Values
        .Where(resource => resource.IsAvailable)
        .ToArray();

    public IReadOnlyList<FontRegistryWarning> Warnings { get; }

    public int Count => _resources.Count;

    public FontResolution Resolve(string fontId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontId);

        if (_resources.TryGetValue(fontId, out var requested) && requested.IsAvailable)
        {
            return new FontResolution(requested, Array.Empty<FontRegistryWarning>());
        }

        var warnings = new List<FontRegistryWarning>();
        if (requested is null)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.RequestedFontUnavailable,
                $"Font id '{fontId}' is not registered; using the configured fallback."));
        }
        else
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.RequestedFontUnavailable,
                $"Font id '{fontId}' is registered but its file is unavailable; using the configured fallback.",
                requested.AbsolutePath));
        }

        return ResolveFallback(warnings);
    }

    public FontResolution ResolveDefault()
    {
        return ResolveFallback(new List<FontRegistryWarning>());
    }

    /// <summary>
    /// Resolves one explicitly declared font identity without applying the
    /// registry fallback chain. Glyph Connectors use this path so their visual
    /// design cannot silently change when a requested default font is absent.
    /// </summary>
    public FontResource ResolveRequired(string fontId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontId);

        if (_resources.TryGetValue(fontId, out var resource) && resource.IsAvailable)
        {
            return resource;
        }

        var reason = resource is null
            ? $"Font id '{fontId}' is not registered"
            : $"Font id '{fontId}' is registered but its file is unavailable";
        throw new FontResolutionException(
            FontResolutionErrorCode.RequiredFontUnavailable,
            $"{reason}; this render path requires the explicitly configured font and cannot use a fallback.");
    }

    private FontResolution ResolveFallback(List<FontRegistryWarning> warnings)
    {
        if (!string.IsNullOrWhiteSpace(_defaultFontId)
            && _resources.TryGetValue(_defaultFontId, out var configuredDefault)
            && configuredDefault.IsAvailable)
        {
            return new FontResolution(configuredDefault, warnings.AsReadOnly());
        }

        var fallback = _resources.Values.FirstOrDefault(resource => resource.IsAvailable);
        if (fallback is null)
        {
            throw new FontResolutionException(
                FontResolutionErrorCode.NoUsableFonts,
                $"No usable registered font resource was found in '{_options.FontDirectory}'.");
        }

        var defaultDescription = string.IsNullOrWhiteSpace(_defaultFontId)
            ? "The registry does not declare defaultFontId"
            : $"Configured default font '{_defaultFontId}' is unavailable";
        warnings.Add(new FontRegistryWarning(
            FontRegistryWarningCode.DefaultFontUnavailable,
            $"{defaultDescription}; using '{fallback.Id}'."));
        return new FontResolution(fallback, warnings.AsReadOnly());
    }

    private static string ResolveManifestPath(FontRegistryOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ManifestPath))
        {
            return Path.Combine(options.FontDirectory, "fonts.json");
        }

        return Path.GetFullPath(options.ManifestPath);
    }

    private static LoadResult Load(FontRegistryOptions options)
    {
        var warnings = new List<FontRegistryWarning>();
        var resources = new Dictionary<string, FontResource>(IdComparer);
        var manifestPath = options.ManifestPath!;
        if (!File.Exists(manifestPath))
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestUnavailable,
                $"Font registry manifest '{manifestPath}' does not exist.",
                manifestPath));
            return new LoadResult(resources, null, warnings.AsReadOnly());
        }

        FontRegistryManifest? manifest;
        try
        {
            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize<FontRegistryManifest>(stream, JsonOptions);
        }
        catch (JsonException exception)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                $"Font registry manifest is not valid JSON: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, null, warnings.AsReadOnly());
        }
        catch (IOException exception)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestUnavailable,
                $"Font registry manifest could not be read: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, null, warnings.AsReadOnly());
        }

        if (manifest is null || manifest.Version != 1 || manifest.Fonts is null)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                "Font registry manifest must declare version 1 and a fonts array.",
                manifestPath));
            return new LoadResult(resources, null, warnings.AsReadOnly());
        }

        foreach (var entry in manifest.Fonts)
        {
            if (!TryCreateResource(options.FontDirectory, entry, out var resource, out var warning))
            {
                warnings.Add(warning!);
                continue;
            }

            if (warning is not null)
            {
                warnings.Add(warning);
            }

            if (!resources.TryAdd(resource!.Id, resource))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.DuplicateFontId,
                    $"Font registry contains duplicate font id '{resource.Id}'; the later entry is ignored.",
                    manifestPath));
            }
        }

        var defaultFontId = NormalizeOptionalId(manifest.DefaultFontId);
        return new LoadResult(resources, defaultFontId, warnings.AsReadOnly());
    }

    private static bool TryCreateResource(
        string fontDirectory,
        FontRegistryManifestEntry? entry,
        out FontResource? resource,
        out FontRegistryWarning? warning)
    {
        resource = null;
        warning = null;
        if (entry is null
            || string.IsNullOrWhiteSpace(entry.Id)
            || string.IsNullOrWhiteSpace(entry.Family)
            || string.IsNullOrWhiteSpace(entry.DisplayName)
            || string.IsNullOrWhiteSpace(entry.Style)
            || string.IsNullOrWhiteSpace(entry.File)
            || entry.Weight <= 0)
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                "Each font entry requires id, family, displayName, style, positive weight, and file.");
            return false;
        }

        var relativePath = entry.File.Trim();
        if (Path.IsPathRooted(relativePath))
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry.Id}' must use a path relative to the font directory.",
                relativePath);
            return false;
        }

        var normalizedDirectory = Path.GetFullPath(fontDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var absolutePath = Path.GetFullPath(Path.Combine(fontDirectory, relativePath));
        if (!absolutePath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry.Id}' escapes the font directory.",
                relativePath);
            return false;
        }

        var extension = Path.GetExtension(absolutePath);
        if (!string.Equals(extension, ".ttf", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".otf", StringComparison.OrdinalIgnoreCase))
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry.Id}' must reference a .ttf or .otf file.",
                relativePath);
            return false;
        }

        var isAvailable = File.Exists(absolutePath);
        if (!isAvailable)
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.FontFileUnavailable,
                $"Registered font file for '{entry.Id}' does not exist.",
                absolutePath);
        }

        resource = new FontResource(
            entry.Id.Trim(),
            entry.Family.Trim(),
            entry.DisplayName.Trim(),
            entry.Style.Trim(),
            entry.Weight,
            relativePath,
            absolutePath,
            isAvailable);
        return true;
    }

    private static string? NormalizeOptionalId(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private sealed record FontRegistryManifest(
        int Version,
        string? DefaultFontId,
        IReadOnlyList<FontRegistryManifestEntry?>? Fonts);

    private sealed record FontRegistryManifestEntry(
        string? Id,
        string? Family,
        string? DisplayName,
        string? Style,
        int Weight,
        string? File);

    private sealed record LoadResult(
        IReadOnlyDictionary<string, FontResource> Resources,
        string? DefaultFontId,
        IReadOnlyList<FontRegistryWarning> Warnings);
}
