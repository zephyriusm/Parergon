using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Fonts;

/// <summary>
/// Resolves application-owned fonts from the explicit fonts.json registry.
/// Manifest v2 expands family variants into stable fontIds. Templates resolve
/// those IDs exactly; directory scanning and implicit font matching are absent.
/// </summary>
public sealed class FontRegistry
{
    private static readonly StringComparer                            IdComparer = StringComparer.Ordinal;
    private readonly        FontRegistryOptions                       _options;
    private readonly        IReadOnlyDictionary<string, FontResource> _resources;
    private readonly        string?                                   _defaultFontId;
    private readonly        FontFallbackQueues?                       _fallbackQueues;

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
            FontDirectory = Path.GetFullPath(options.FontDirectory), ManifestPath = ResolveManifestPath(options),
        };

        var load = Load(_options);
        _resources      = load.Resources;
        _defaultFontId  = load.DefaultFontId;
        _fallbackQueues = load.FallbackQueues;
        Warnings        = load.Warnings;
    }

    public IReadOnlyList<FontResource> Resources => _resources.Values.ToArray();

    public IReadOnlyList<FontResource> AvailableResources => _resources.Values
        .Where(resource => resource.IsAvailable)
        .ToArray();

    public IReadOnlyList<FontRegistryWarning> Warnings
    {
        get;
    }

    public int Count => _resources.Count;

    /// <summary>
    /// Keeps a registered primary face even when its file is unavailable so
    /// Native can walk the glyph queues instead of replacing the whole text.
    /// Manifests without queues retain the legacy resolution behavior.
    /// </summary>
    public FontResolution ResolveForText(string fontId, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontId);
        ArgumentNullException.ThrowIfNull(text);
        if (_fallbackQueues is null)
        {
            return Resolve(fontId);
        }

        if (_resources.TryGetValue(fontId, out var requested))
        {
            return new FontResolution(requested, requested.IsAvailable
                ? Array.Empty<FontRegistryWarning>()
                :
                [
                    new FontRegistryWarning(
                        FontRegistryWarningCode.RequestedFontUnavailable,
                        $"Font id '{fontId}' is registered but its file is unavailable; glyph fallback queues will be tried.",
                        requested.AbsolutePath)
                ]);
        }

        var chinese    = UsesChineseQueue(text);
        var queue      = chinese ? _fallbackQueues.Chinese : _fallbackQueues.Latin;
        var otherQueue = chinese ? _fallbackQueues.Latin : _fallbackQueues.Chinese;
        var replacement = queue.Concat(otherQueue).Select(key => SelectFallbackResource(key, false, false, 400))
            .FirstOrDefault(resource => resource is not null);
        if (replacement is null)
        {
            throw new FontResolutionException(
                FontResolutionErrorCode.NoUsableFonts,
                $"Font id '{fontId}' is not registered and both glyph fallback queues have no registered faces.");
        }

        // An unavailable primary lets Native choose each cluster's script
        // queue. An available queue head here would otherwise capture later
        // scripts too (for example, Source Han Sans also covers Latin).
        var placeholderPath = Path.Combine(
            ".unregistered",
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fontId))) + ".ttf");
        var primary = replacement with
        {
            Id = fontId,
            DisplayName = fontId,
            RelativePath = placeholderPath,
            AbsolutePath = Path.Combine(_options.FontDirectory, placeholderPath),
            IsAvailable = false,
        };
        return new FontResolution(primary, [
            new FontRegistryWarning(
                FontRegistryWarningCode.RequestedFontUnavailable,
                $"Font id '{fontId}' is not registered; script-specific glyph fallback queues will be tried.")
        ]);
    }

    /// <summary>Resolves queue families to faces without probing glyph coverage.</summary>
    public NativeFontFallbacks? ResolveGlyphFallbacks(
        FontResource primary,
        bool bold = false,
        bool italic = false)
    {
        ArgumentNullException.ThrowIfNull(primary);
        if (_fallbackQueues is null)
        {
            return null;
        }

        var requestedBold   = bold || FontStyleSelector.IsBold(primary);
        var requestedItalic = italic || FontStyleSelector.IsItalic(primary);
        var preferredWeight = bold && primary.Weight < 600 ? 700 : primary.Weight;
        return new NativeFontFallbacks(
            ResolveQueue(_fallbackQueues.Chinese, requestedBold, requestedItalic, preferredWeight),
            ResolveQueue(_fallbackQueues.Latin, requestedBold, requestedItalic, preferredWeight));
    }

    private IReadOnlyList<NativeFontFace> ResolveQueue(
        IReadOnlyList<string> queue,
        bool bold,
        bool italic,
        int preferredWeight)
    {
        var faces = new List<NativeFontFace>();
        foreach (var key in queue)
        {
            var resource = SelectFallbackResource(key, bold, italic, preferredWeight);
            if (resource is not null)
            {
                faces.Add(new NativeFontFace(
                    resource.AbsolutePath,
                    resource.FreeTypeFaceIndex,
                    italic && !FontStyleSelector.IsItalic(resource),
                    bold && !FontStyleSelector.IsBold(resource)));
            }
        }

        return faces.AsReadOnly();
    }

    private FontResource? SelectFallbackResource(string familyKey, bool bold, bool italic, int preferredWeight)
    {
        var prefix = $"font.{familyKey}.";
        return _resources.Values
            .Where(resource => resource.Id.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(resource => FontStyleSelector.IsBold(resource) != bold)
            .ThenBy(resource => FontStyleSelector.IsItalic(resource) != italic)
            .ThenBy(resource => Math.Abs(resource.Weight - preferredWeight))
            .ThenBy(resource => resource.Id, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static bool UsesChineseQueue(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var codePoint = rune.Value;
            if (codePoint is >= 0x2E80 and <= 0x303F
                or >= 0x3100 and <= 0x312F
                or >= 0x31A0 and <= 0x31BF
                or >= 0x3400 and <= 0x4DBF
                or >= 0x4E00 and <= 0x9FFF
                or >= 0xF900 and <= 0xFAFF
                or >= 0xFE10 and <= 0xFE1F
                or >= 0xFE30 and <= 0xFE4F
                or >= 0xFF01 and <= 0xFF60
                or >= 0x20000 and <= 0x323AF)
            {
                return true;
            }

            if (Rune.IsLetterOrDigit(rune))
            {
                return false;
            }
        }

        return false;
    }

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
        var warnings     = new List<FontRegistryWarning>();
        var resources    = new Dictionary<string, FontResource>(IdComparer);
        var manifestPath = options.ManifestPath!;
        if (!File.Exists(manifestPath))
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestUnavailable,
                $"Font registry manifest '{manifestPath}' does not exist.",
                manifestPath));
            return new LoadResult(resources, null, null, warnings.AsReadOnly());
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
            return new LoadResult(resources, null, null, warnings.AsReadOnly());
        }
        catch (IOException exception)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestUnavailable,
                $"Font registry manifest could not be read: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, null, null, warnings.AsReadOnly());
        }

        if (manifest is null || manifest.Version != 2 || manifest.Families.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                "Font registry manifest must declare version 2 and a families object; version 1 is no longer supported.",
                manifestPath));
            return new LoadResult(resources, null, null, warnings.AsReadOnly());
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

        var defaultFontId  = NormalizeOptionalId(manifest.DefaultFontId);
        var fallbackQueues = ReadFallbackQueues(manifest.FallbackQueues, resources, manifestPath, warnings);
        return new LoadResult(resources, defaultFontId, fallbackQueues, warnings.AsReadOnly());
    }

    private static FontFallbackQueues? ReadFallbackQueues(
        JsonElement json,
        IReadOnlyDictionary<string, FontResource> resources,
        string manifestPath,
        List<FontRegistryWarning> warnings)
    {
        if (json.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (json.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                "Font fallbackQueues must be an object with chinese and latin arrays of family keys.",
                manifestPath));
            return new FontFallbackQueues(Array.Empty<string>(), Array.Empty<string>());
        }

        return new FontFallbackQueues(
            ReadFallbackQueue(json, "chinese", resources, manifestPath, warnings),
            ReadFallbackQueue(json, "latin", resources, manifestPath, warnings));
    }

    private static IReadOnlyList<string> ReadFallbackQueue(
        JsonElement queues,
        string name,
        IReadOnlyDictionary<string, FontResource> resources,
        string manifestPath,
        List<FontRegistryWarning> warnings)
    {
        if (!queues.TryGetProperty(name, out var queue) || queue.ValueKind != JsonValueKind.Array)
        {
            warnings.Add(new FontRegistryWarning(
                FontRegistryWarningCode.ManifestInvalid,
                $"Font fallbackQueues.{name} must be an array of family keys.",
                manifestPath));
            return Array.Empty<string>();
        }

        var keys = new List<string>();
        var seen = new HashSet<string>(IdComparer);
        foreach (var entry in queue.EnumerateArray())
        {
            var key = entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;
            if (key is null || !IsValidKey(key))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.ManifestInvalid,
                    $"Font fallbackQueues.{name} entries must be valid family keys.",
                    manifestPath));
                continue;
            }

            if (!seen.Add(key))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.ManifestInvalid,
                    $"Font fallbackQueues.{name} contains duplicate family key '{key}'; the later entry is ignored.",
                    manifestPath));
                continue;
            }

            if (!resources.Keys.Any(id => id.StartsWith($"font.{key}.", StringComparison.Ordinal)))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.ManifestInvalid,
                    $"Font fallbackQueues.{name} references unregistered family '{key}'; the entry is ignored.",
                    manifestPath));
                continue;
            }

            keys.Add(key);
        }

        return keys.AsReadOnly();
    }

    private static IEnumerable<FontRegistryManifestEntry> ExpandFamilies(
        JsonElement families,
        string manifestPath,
        List<FontRegistryWarning> warnings)
    {
        var familyKeys = new HashSet<string>(IdComparer);
        foreach (var familyProperty in families.EnumerateObject())
        {
            var familyKey = familyProperty.Name;
            if (!IsValidKey(familyKey))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.InvalidFontEntry,
                    $"Font family key '{familyKey}' must contain lowercase letters or digits separated by single hyphens.",
                    manifestPath));
                continue;
            }

            if (!familyKeys.Add(familyKey))
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.DuplicateFontId,
                    $"Font registry contains duplicate family key '{familyKey}'; the later family is ignored.",
                    manifestPath));
                continue;
            }

            var family =
                ReadEntry<FontRegistryFamily>(familyProperty.Value, $"family '{familyKey}'", manifestPath, warnings);
            if (family is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(family.Name)
                || family.Variants.ValueKind != JsonValueKind.Object
                || !family.Variants.EnumerateObject().Any())
            {
                warnings.Add(new FontRegistryWarning(
                    FontRegistryWarningCode.InvalidFontEntry,
                    $"Font family '{familyKey}' requires a name and a non-empty variants object.",
                    manifestPath));
                continue;
            }

            var familyName    = family.Name.Trim();
            var variantKeys   = new HashSet<string>(IdComparer);
            var italicEntries = new List<FontRegistryManifestEntry>();
            foreach (var variantProperty in family.Variants.EnumerateObject())
            {
                var variantKey = variantProperty.Name;
                var id         = $"font.{familyKey}.{variantKey}";
                if (!IsValidKey(variantKey))
                {
                    warnings.Add(new FontRegistryWarning(
                        FontRegistryWarningCode.InvalidFontEntry,
                        $"Font variant key '{variantKey}' in family '{familyKey}' must contain lowercase letters or digits separated by single hyphens.",
                        manifestPath));
                    continue;
                }

                if (!variantKeys.Add(variantKey))
                {
                    warnings.Add(new FontRegistryWarning(
                        FontRegistryWarningCode.DuplicateFontId,
                        $"Font registry contains duplicate font id '{id}'; the later variant is ignored.",
                        manifestPath));
                    continue;
                }

                var variant =
                    ReadEntry<FontRegistryVariant>(variantProperty.Value, $"variant '{id}'", manifestPath, warnings);
                if (variant is null)
                {
                    continue;
                }

                var style = NormalizeOptionalId(variant.Style) ?? GetVariantStyle(variantKey);
                var entry = new FontRegistryManifestEntry(
                    id,
                    familyName,
                    NormalizeOptionalId(variant.DisplayName) ?? $"{familyName} {style}",
                    style,
                    variant.Weight > 0 ? variant.Weight : TierWeight(variantKey),
                    variant.File ?? family.File,
                    variant.FaceIndex ?? family.FaceIndex,
                    variant.NamedInstanceIndex);
                yield return entry;

                var italicFile = variant.ItalicFile ?? family.ItalicFile;
                if (italicFile is not null
                    && !style.Contains("italic", StringComparison.OrdinalIgnoreCase)
                    && !style.Contains("oblique", StringComparison.OrdinalIgnoreCase))
                {
                    var italicKey = variantKey == "regular" ? "italic" : $"{variantKey}-italic";
                    var italicStyle = string.Equals(style, "Regular", StringComparison.OrdinalIgnoreCase)
                        ? "Italic"
                        : $"{style} Italic";
                    italicEntries.Add(entry with
                    {
                        Id = $"font.{familyKey}.{italicKey}",
                        DisplayName = $"{familyName} {italicStyle}",
                        Style = italicStyle,
                        File = italicFile,
                        FaceIndex = variant.ItalicFaceIndex ?? family.ItalicFaceIndex ?? entry.FaceIndex,
                        NamedInstanceIndex = variant.ItalicNamedInstanceIndex ?? entry.NamedInstanceIndex,
                    });
                }
            }

            foreach (var entry in italicEntries)
            {
                yield return entry;
            }
        }
    }

    private static T? ReadEntry<T>(
        JsonElement json,
        string description,
        string manifestPath,
        List<FontRegistryWarning> warnings) where T : class
    {
        try
        {
            var entry = json.Deserialize<T>(JsonOptions);
            if (entry is not null)
            {
                return entry;
            }
        }
        catch (JsonException exception)
        {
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

    /// <summary>A variant named after a weight tier needs no weight of its own; any other key must state one.</summary>
    private static int TierWeight(string variantKey)
    {
        var key = variantKey.EndsWith("-italic", StringComparison.Ordinal) ? variantKey[..^7] :
            variantKey == "italic" ? "regular" : variantKey;
        return FontWeightTiers.TryParse(key, out var tier) ? FontWeightTiers.Weight(tier) : 0;
    }

    private static string GetVariantStyle(string key) => key switch
    {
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
        warning  = null;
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
                $"Font entry '{entry?.Id}' requires id, family, displayName, style, a weight (or a variant key of light, regular, semibold or bold), and file; faceIndex must be 0..65535 and namedInstanceIndex must be 0..32767.");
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
        try
        {
            absolutePath = Path.GetFullPath(Path.Combine(fontDirectory, relativePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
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
            isAvailable) { FaceIndex = entry.FaceIndex, NamedInstanceIndex = entry.NamedInstanceIndex, };
        return true;
    }

    private static string? NormalizeOptionalId(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private sealed record FontRegistryManifest(
        int Version,
        string? DefaultFontId,
        JsonElement Families,
        JsonElement FallbackQueues = default);

    private sealed record FontRegistryFamily(
        string? Name,
        JsonElement Variants,
        string? File = null,
        string? ItalicFile = null,
        int FaceIndex = 0,
        int? ItalicFaceIndex = null);

    private sealed record FontRegistryVariant(
        int Weight = 0,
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
        FontFallbackQueues? FallbackQueues,
        IReadOnlyList<FontRegistryWarning> Warnings);
}
