using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Watermark.App.Models.Images;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Rendering;
using Watermark.App.Services.Images;

namespace Watermark.App.Services.Logos;

/// <summary>
/// Resolves application-owned Logo resources from the explicit logos.json
/// manifest. Templates name only stable logical IDs; Native receives this
/// registry's final absolute resource path and format.
/// </summary>
public sealed class LogoRegistry {
    private static readonly StringComparer IdComparer = StringComparer.Ordinal;
    private readonly LogoRegistryOptions _options;
    private readonly IReadOnlyDictionary<string, LogoResource> _resources;
    private readonly IReadOnlyList<LogoResource> _orderedResources;

    public LogoRegistry()
        : this(new LogoRegistryOptions(
            Path.Combine(AppContext.BaseDirectory, "assets", "logos"))) {
    }

    public LogoRegistry(LogoRegistryOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.LogoDirectory);

        _options = options with {
            LogoDirectory = Path.GetFullPath(options.LogoDirectory),
            ManifestPath = ResolveManifestPath(options),
        };

        var load = Load(_options);
        _resources = load.Resources;
        _orderedResources = load.OrderedResources;
        Warnings = load.Warnings;
    }

    public IReadOnlyList<LogoResource> Resources => _resources.Values.ToArray();

    public IReadOnlyList<LogoRegistryWarning> Warnings { get; }

    /// <summary>
    /// Returns the assetId whose makePatterns best match the EXIF Make value.
    /// Matching is ordinal on normalized uppercase text; the longest matching
    /// pattern wins and ties keep the manifest declaration order.
    /// </summary>
    public string? TryResolveAssetIdByMake(string? cameraMake) {
        if (string.IsNullOrWhiteSpace(cameraMake)) {
            return null;
        }

        var normalized = cameraMake.Trim().ToUpperInvariant();
        string? bestId = null;
        var bestLength = 0;
        foreach (var resource in _orderedResources) {
            foreach (var pattern in resource.MakePatterns) {
                if (pattern.Length > bestLength
                    && normalized.Contains(pattern, StringComparison.Ordinal)) {
                    bestId = resource.Id;
                    bestLength = pattern.Length;
                }
            }
        }

        return bestId;
    }

    /// <summary>
    /// Returns the single fallback logo assetId declared by the manifest, or
    /// null when the manifest declares none.
    /// </summary>
    public string? TryGetFallbackAssetId() {
        return _orderedResources.FirstOrDefault(static resource => resource.IsFallback)?.Id;
    }

    public ResolvedLogo ResolveRequired(string assetId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);

        if (!_resources.TryGetValue(assetId, out var resource)) {
            throw new LogoResolutionException(
                LogoResolutionErrorCode.UnknownLogo,
                $"Logo asset id '{assetId}' is not registered in '{_options.ManifestPath}'.");
        }

        if (!resource.IsAvailable || resource.IntrinsicSize is null) {
            throw new LogoResolutionException(
                LogoResolutionErrorCode.LogoFileUnavailable,
                $"Registered logo file for '{assetId}' is unavailable or invalid: '{resource.AbsolutePath}'.");
        }

        return new ResolvedLogo(
            resource.Id,
            resource.AbsolutePath,
            resource.Format,
            resource.IntrinsicSize);
    }

    private static string ResolveManifestPath(LogoRegistryOptions options) {
        return string.IsNullOrWhiteSpace(options.ManifestPath)
            ? Path.Combine(options.LogoDirectory, "logos.json")
            : Path.GetFullPath(options.ManifestPath);
    }

    private static LoadResult Load(LogoRegistryOptions options) {
        var warnings = new List<LogoRegistryWarning>();
        var resources = new Dictionary<string, LogoResource>(IdComparer);
        var manifestPath = options.ManifestPath!;
        if (!File.Exists(manifestPath)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest '{manifestPath}' does not exist.",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        LogoRegistryManifest? manifest;
        try {
            using var stream = File.OpenRead(manifestPath);
            manifest = JsonSerializer.Deserialize<LogoRegistryManifest>(stream, JsonOptions);
        }
        catch (JsonException exception) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestInvalid,
                $"Logo registry manifest is not valid JSON: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }
        catch (IOException exception) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest could not be read: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        if (manifest is null || manifest.Version != 2 || manifest.Logos is null) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestInvalid,
                "Logo registry manifest must declare version 2 and a logos array. Version 1 manifests are no longer supported.",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        var ordered = new List<LogoResource>();
        var hasFallback = false;
        foreach (var entry in manifest.Logos) {
            if (!TryCreateResource(options.LogoDirectory, entry, out var resource, out var warning)) {
                warnings.Add(warning!);
                continue;
            }

            if (warning is not null) {
                warnings.Add(warning);
            }

            if (resource!.IsFallback) {
                if (hasFallback) {
                    warnings.Add(new LogoRegistryWarning(
                        LogoRegistryWarningCode.MultipleFallbackLogos,
                        $"Logo registry declares multiple fallback entries; '{resource.Id}' is treated as a regular entry.",
                        manifestPath));
                    resource = resource with { IsFallback = false };
                }
                else {
                    hasFallback = true;
                }
            }

            if (!resources.TryAdd(resource.Id, resource)) {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.DuplicateLogoId,
                    $"Logo registry contains duplicate logo id '{resource.Id}'; the later entry is ignored.",
                    manifestPath));
                continue;
            }

            ordered.Add(resource);
        }

        return new LoadResult(resources, ordered.AsReadOnly(), warnings.AsReadOnly());
    }

    private static bool TryCreateResource(
        string logoDirectory,
        LogoRegistryManifestEntry? entry,
        out LogoResource? resource,
        out LogoRegistryWarning? warning) {
        resource = null;
        warning = null;
        if (entry is null
            || string.IsNullOrWhiteSpace(entry.Id)
            || string.IsNullOrWhiteSpace(entry.File)
            || string.IsNullOrWhiteSpace(entry.Format)) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                "Each logo entry requires id, file, and format.");
            return false;
        }

        var assetId = entry.Id.Trim();
        if (assetId.Contains('/') || assetId.Contains('\\')) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' must use a logical id, not a path.",
                assetId);
            return false;
        }

        if (!Enum.TryParse<LogoFormat>(entry.Format, ignoreCase: true, out var format)) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' declares unsupported format '{entry.Format}'.",
                entry.File);
            return false;
        }

        var relativePath = entry.File.Trim();
        if (Path.IsPathRooted(relativePath)) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' must use a path relative to the logo directory.",
                relativePath);
            return false;
        }

        var normalizedDirectory = Path.GetFullPath(logoDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var absolutePath = Path.GetFullPath(Path.Combine(logoDirectory, relativePath));
        if (!absolutePath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase)) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' escapes the logo directory.",
                relativePath);
            return false;
        }

        if (!HasExpectedExtension(absolutePath, format)) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' format '{format}' does not match file '{relativePath}'.",
                relativePath);
            return false;
        }

        if (!File.Exists(absolutePath)) {
            resource = new LogoResource(
                assetId,
                relativePath,
                absolutePath,
                format,
                null,
                false,
                NormalizeMakePatterns(entry.MakePatterns),
                entry.Fallback == true);
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.LogoFileUnavailable,
                $"Registered logo file for '{assetId}' does not exist.",
                absolutePath);
            return true;
        }

        try {
            var intrinsicSize = ReadIntrinsicSize(absolutePath, format);
            resource = new LogoResource(
                assetId,
                relativePath,
                absolutePath,
                format,
                intrinsicSize,
                true,
                NormalizeMakePatterns(entry.MakePatterns),
                entry.Fallback == true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or XmlException) {
            warning = new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo entry '{assetId}' cannot read intrinsic dimensions: {exception.Message}",
                absolutePath);
            return false;
        }
    }

    private static IReadOnlyList<string> NormalizeMakePatterns(IReadOnlyList<string?>? patterns) {
        if (patterns is null || patterns.Count == 0) {
            return Array.Empty<string>();
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<string>(patterns.Count);
        foreach (var pattern in patterns) {
            if (string.IsNullOrWhiteSpace(pattern)) {
                continue;
            }

            var value = pattern.Trim().ToUpperInvariant();
            if (seen.Add(value)) {
                normalized.Add(value);
            }
        }

        return normalized.AsReadOnly();
    }

    private static bool HasExpectedExtension(string path, LogoFormat format) {
        var extension = Path.GetExtension(path);
        return format switch {
            LogoFormat.Png => string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase),
            LogoFormat.Svg => string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase),
            LogoFormat.Jpeg => string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static LogoIntrinsicSize ReadIntrinsicSize(string path, LogoFormat format) {
        return format switch {
            LogoFormat.Png => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Png)),
            LogoFormat.Jpeg => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Jpeg)),
            LogoFormat.Svg => ReadSvgSize(path),
            _ => throw new InvalidDataException($"Unsupported logo format '{format}'."),
        };
    }

    private static RasterImageSize ReadRasterSize(string path, ImageFileFormat format) {
        return ImageDimensionReader.Read(File.ReadAllBytes(path), format);
    }

    private static LogoIntrinsicSize ToIntrinsicSize(RasterImageSize size) {
        if (size.Width <= 0 || size.Height <= 0) {
            throw new InvalidDataException("Logo dimensions must be positive.");
        }

        return new LogoIntrinsicSize(size.Width, size.Height);
    }

    private static LogoIntrinsicSize ReadSvgSize(string path) {
        var settings = new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
        };
        using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, settings);
        var document = XDocument.Load(reader, LoadOptions.None);
        var root = document.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "svg", StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidDataException("SVG root element must be <svg>.");
        }

        var width = TryParseSvgLength(root.Attribute("width")?.Value);
        var height = TryParseSvgLength(root.Attribute("height")?.Value);
        if (width is > 0m && height is > 0m) {
            return new LogoIntrinsicSize(width.Value, height.Value);
        }

        var viewBox = root.Attribute("viewBox")?.Value;
        if (string.IsNullOrWhiteSpace(viewBox)) {
            throw new InvalidDataException("SVG must declare positive width/height or a viewBox.");
        }

        var values = viewBox.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 4
            || !decimal.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxWidth)
            || !decimal.TryParse(values[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxHeight)
            || viewBoxWidth <= 0m
            || viewBoxHeight <= 0m) {
            throw new InvalidDataException("SVG viewBox must contain four finite numeric values with positive width and height.");
        }

        return new LogoIntrinsicSize(viewBoxWidth, viewBoxHeight);
    }

    private static decimal? TryParseSvgLength(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.EndsWith("px", StringComparison.OrdinalIgnoreCase)) {
            trimmed = trimmed[..^2].TrimEnd();
        }
        else if (trimmed.Any(char.IsLetter) || trimmed.EndsWith('%')) {
            return null;
        }

        return decimal.TryParse(
            trimmed,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var result)
            ? result
            : null;
    }

    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNameCaseInsensitive = true,
    };

    private sealed record LogoRegistryManifest(
        int Version,
        IReadOnlyList<LogoRegistryManifestEntry?>? Logos);

    private sealed record LogoRegistryManifestEntry(
        string? Id,
        string? File,
        string? Format,
        IReadOnlyList<string?>? MakePatterns,
        bool? Fallback);

    private sealed record LoadResult(
        IReadOnlyDictionary<string, LogoResource> Resources,
        IReadOnlyList<LogoResource> OrderedResources,
        IReadOnlyList<LogoRegistryWarning> Warnings);
}
