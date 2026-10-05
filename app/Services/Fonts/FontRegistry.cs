using System.Text.Json;
using Watermark.App.Models.Fonts;

namespace Watermark.App.Services.Fonts;

/// <summary>
/// Resolves application-owned fonts from the explicit fonts.json registry.
/// Manifest v2 expands family variants into stable fontIds. Templates resolve
/// those IDs exactly; directory scanning and implicit font matching are absent.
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

        if (manifest is null || manifest.Version != 2 || manifest.Families.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                "Font registry manifest must declare version 2 and a families object; version 1 is no longer supported.",
                manifestPath));
            return new LoadResult(resources, null, warnings.AsReadOnly());
        }

        foreach (var entry in ExpandFamilies(manifest.Families, manifestPath, warnings))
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

    private static IEnumerable<FontRegistryManifestEntry> ExpandFamilies(
        JsonElement families,
        string manifestPath,
        List<FontRegistryWarning> warnings) {
        var familyKeys = new HashSet<string>(IdComparer);
        foreach (var familyProperty in families.EnumerateObject()) {
            var familyKey = familyProperty.Name;
            if (!IsValidKey(familyKey)) {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.InvalidFontEntry,
                    $"Font family key '{familyKey}' must contain lowercase letters or digits separated by single hyphens.",
                    manifestPath));
                continue;
            }

            if (!familyKeys.Add(familyKey)) {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.DuplicateFontId,
                    $"Font registry contains duplicate family key '{familyKey}'; the later family is ignored.",
                    manifestPath));
                continue;
            }

            var family = ReadEntry<FontRegistryFamily>(familyProperty.Value, $"family '{familyKey}'", manifestPath, warnings);
            if (family is null) {
                continue;
            }

            if (string.IsNullOrWhiteSpace(family.Name)
                || family.Variants.ValueKind != JsonValueKind.Object
                || !family.Variants.EnumerateObject().Any()) {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.InvalidFontEntry,
                    $"Font family '{familyKey}' requires a name and a non-empty variants object.",
                    manifestPath));
                continue;
            }

            var familyName = family.Name.Trim();
            var variantKeys = new HashSet<string>(IdComparer);
            var italicEntries = new List<FontRegistryManifestEntry>();
            foreach (var variantProperty in family.Variants.EnumerateObject()) {
                var variantKey = variantProperty.Name;
                var id = $"font.{familyKey}.{variantKey}";
                if (!IsValidKey(variantKey)) {
                    warnings.Add(new FontRegistryWarning(
                        FontRegistryWarningCode.InvalidFontEntry,
                        $"Font variant key '{variantKey}' in family '{familyKey}' must contain lowercase letters or digits separated by single hyphens.",
                        manifestPath));
                    continue;
                }

                if (!variantKeys.Add(variantKey)) {
                    warnings.Add(new FontRegistryWarning(
                        FontRegistryWarningCode.DuplicateFontId,
                        $"Font registry contains duplicate font id '{id}'; the later variant is ignored.",
                        manifestPath));
                    continue;
                }

                var variant = ReadEntry<FontRegistryVariant>(variantProperty.Value, $"variant '{id}'", manifestPath, warnings);
                if (variant is null) {
                    continue;
                }

                var style = NormalizeOptionalId(variant.Style) ?? GetVariantStyle(variantKey);
                var entry = new FontRegistryManifestEntry(
                    id,
                    familyName,
                    NormalizeOptionalId(variant.DisplayName) ?? $"{familyName} {style}",
                    style,
                    variant.Weight,
                    variant.File ?? family.File,
                    variant.FaceIndex ?? family.FaceIndex,
                    variant.NamedInstanceIndex);
                yield return entry;

                var italicFile = variant.ItalicFile ?? family.ItalicFile;
                if (italicFile is not null
                    && !style.Contains("italic", StringComparison.OrdinalIgnoreCase)
                    && !style.Contains("oblique", StringComparison.OrdinalIgnoreCase)) {
                    var italicKey = variantKey == "regular" ? "italic" : $"{variantKey}-italic";
                    var italicStyle = string.Equals(style, "Regular", StringComparison.OrdinalIgnoreCase)
                        ? "Italic"
                        : $"{style} Italic";
                    italicEntries.Add(entry with {
                        Id = $"font.{familyKey}.{italicKey}",
                        DisplayName = $"{familyName} {italicStyle}",
                        Style = italicStyle,
                        File = italicFile,
                        FaceIndex = variant.ItalicFaceIndex ?? family.ItalicFaceIndex ?? entry.FaceIndex,
                        NamedInstanceIndex = variant.ItalicNamedInstanceIndex ?? entry.NamedInstanceIndex,
                    });
                }
            }

            foreach (var entry in italicEntries) {
                yield return entry;
            }
        }
    }

    private static T? ReadEntry<T>(
        JsonElement json,
        string description,
        string manifestPath,
        List<FontRegistryWarning> warnings) where T : class {
        try {
            var entry = json.Deserialize<T>(JsonOptions);
            if (entry is not null) {
                return entry;
            }
        } catch (JsonException exception) {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font {description} has invalid fields: {exception.Message}",
                manifestPath));
            return null;
        }

        warnings.Add(new FontRegistryWarning(
            FontRegistryWarningCode.InvalidFontEntry,
            $"Font {description} must be an object.",
            manifestPath));
        return null;
    }

    private static bool IsValidKey(string key) =>
        key.Length > 0
        && key[0] != '-'
        && key[^1] != '-'
        && !key.Contains("--", StringComparison.Ordinal)
        && key.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static string GetVariantStyle(string key) => key switch {
        _ when key.EndsWith("-italic", StringComparison.Ordinal) => $"{GetVariantStyle(key[..^7])} Italic",
        "semibold" => "SemiBold",
        _ => string.Join("", key.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..])),
    };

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
            || entry.Weight <= 0
            || entry.FaceIndex is < 0 or > 65535
            || entry.NamedInstanceIndex is < 0 or > 32767)
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry?.Id}' requires id, family, displayName, style, positive weight, and file; faceIndex must be 0..65535 and namedInstanceIndex must be 0..32767.");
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
        string absolutePath;
        try {
            absolutePath = Path.GetFullPath(Path.Combine(fontDirectory, relativePath));
        } catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry.Id}' has an invalid file path: {exception.Message}",
                relativePath);
            return false;
        }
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
            && !string.Equals(extension, ".otf", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".ttc", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".otc", StringComparison.OrdinalIgnoreCase))
        {
            warning = new FontRegistryWarning(
                FontRegistryWarningCode.InvalidFontEntry,
                $"Font entry '{entry.Id}' must reference a .ttf, .otf, .ttc, or .otc file.",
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
            isAvailable) {
            FaceIndex = entry.FaceIndex,
            NamedInstanceIndex = entry.NamedInstanceIndex,
        };
        return true;
    }

    private static string? NormalizeOptionalId(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private sealed record FontRegistryManifest(
        int Version,
        string? DefaultFontId,
        JsonElement Families);

    private sealed record FontRegistryFamily(
        string? Name,
        JsonElement Variants,
        string? File = null,
        string? ItalicFile = null,
        int FaceIndex = 0,
        int? ItalicFaceIndex = null);

    private sealed record FontRegistryVariant(
        int Weight,
        string? File = null,
        int? FaceIndex = null,
        int NamedInstanceIndex = 0,
        string? Style = null,
        string? DisplayName = null,
        string? ItalicFile = null,
        int? ItalicFaceIndex = null,
        int? ItalicNamedInstanceIndex = null);

    private sealed record FontRegistryManifestEntry(
        string? Id,
        string? Family,
        string? DisplayName,
        string? Style,
        int Weight,
        string? File,
        int FaceIndex = 0,
        int NamedInstanceIndex = 0);

    private sealed record LoadResult(
        IReadOnlyDictionary<string, FontResource> Resources,
        string? DefaultFontId,
        IReadOnlyList<FontRegistryWarning> Warnings);
}
