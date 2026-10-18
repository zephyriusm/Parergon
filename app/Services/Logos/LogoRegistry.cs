using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Logos;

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

    public IReadOnlyList<LogoResource> Resources => _orderedResources;

    public IReadOnlyList<LogoRegistryWarning> Warnings { get; }

    /// <summary>
    /// Matches the brand by its longest normalized EXIF Make pattern, then
    /// prefers an available color design before monochrome designs. Equal
    /// candidates preserve the manifest declaration order.
    /// </summary>
    public string? TryResolveAssetIdByMake(string? cameraMake) {
        if (string.IsNullOrWhiteSpace(cameraMake)) {
            return null;
        }

        var normalized = cameraMake.Trim().ToUpperInvariant();
        string? bestBrandId = null;
        var bestLength = 0;
        foreach (var resource in _orderedResources) {
            foreach (var pattern in resource.MakePatterns) {
                if (pattern.Length > bestLength
                    && normalized.Contains(pattern, StringComparison.Ordinal)) {
                    bestBrandId = resource.BrandId;
                    bestLength = pattern.Length;
                }
            }
        }

        return SelectAutomaticResource(_orderedResources.Where(resource => resource.BrandId == bestBrandId))?.Id;
    }

    /// <summary>
    /// Applies automatic color/design ordering within the fallback brand, or
    /// returns null when the manifest declares no fallback brand.
    /// </summary>
    public string? TryGetFallbackAssetId() {
        return SelectAutomaticResource(_orderedResources.Where(static resource => resource.IsFallback))?.Id;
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
            resource.IntrinsicSize) {
            PreserveColor = resource.ColorVariant?.IsAvailable == true,
            SizingRule = resource.SizingRule,
            BlackVariant = AvailableVariant(resource.BlackVariant),
            WhiteVariant = AvailableVariant(resource.WhiteVariant),
        };
    }

    private static LogoVariantResource? AvailableVariant(LogoVariantResource? variant) {
        return variant is { IsAvailable: true, IntrinsicSize: not null } ? variant : null;
    }

    private static LogoResource? SelectAutomaticResource(IEnumerable<LogoResource> resources) {
        var ordered = resources.ToArray();
        return ordered.FirstOrDefault(static resource => resource.ColorVariant?.IsAvailable == true)
            ?? ordered.FirstOrDefault(static resource => resource.IsAvailable);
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest could not be read: {exception.Message}",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        if (manifest is null
            || (options.UseIconManifest ? manifest.Version != 2 || manifest.Logos is null : manifest.Version != 3 || manifest.Brands is null)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestInvalid,
                options.UseIconManifest
                    ? "Icon registry manifest must declare version 2 and a logos array."
                    : "Logo registry manifest must declare version 3 and a brands array.",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        IReadOnlyList<LogoSizingRule> sizingRules = LogoSizingRule.DefaultRules;
        if (!options.UseIconManifest && !TryReadSizingRules(manifest.SizingRules, out sizingRules)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestInvalid,
                "Logo sizingRules must be a non-empty array with unique ids, a first minAspectRatio of zero, strictly increasing thresholds, and positive container dimensions.",
                manifestPath));
            return new LoadResult(resources, Array.Empty<LogoResource>(), warnings.AsReadOnly());
        }

        var ordered = options.UseIconManifest
            ? LoadIcons(options, manifest.Logos!, resources, warnings)
            : LoadBrands(options, manifest.Brands!, sizingRules, resources, warnings);

        return new LoadResult(resources, ordered.AsReadOnly(), warnings.AsReadOnly());
    }

    private static List<LogoResource> LoadBrands(
        LogoRegistryOptions options,
        IReadOnlyList<LogoRegistryBrand?> brands,
        IReadOnlyList<LogoSizingRule> sizingRules,
        Dictionary<string, LogoResource> resources,
        List<LogoRegistryWarning> warnings) {
        var ordered = new List<LogoResource>();
        var brandIds = new HashSet<string>(IdComparer);
        var hasFallback = false;
        foreach (var brand in brands) {
            if (brand is null || !IsLogicalId(brand.Id) || string.IsNullOrWhiteSpace(brand.Name)
                || brand.Logos is not { Count: > 0 }) {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    "Each brand requires a logical id, name, and a non-empty logos array.", options.ManifestPath));
                continue;
            }

            var brandId = brand.Id!.Trim();
            if (!brandIds.Add(brandId)) {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.DuplicateLogoId,
                    $"Logo registry contains duplicate brand id '{brandId}'; the later brand is ignored.", options.ManifestPath));
                continue;
            }

            var isFallback = brand.Fallback == true;
            if (isFallback && hasFallback) {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.MultipleFallbackLogos,
                    $"Logo registry declares multiple fallback brands; '{brandId}' is treated as a regular brand.", options.ManifestPath));
                isFallback = false;
            }

            var patterns = NormalizeMakePatterns(brand.MakePatterns);
            var brandResources = new List<LogoResource>();
            foreach (var entry in brand.Logos) {
                if (entry is null || !IsLogicalId(entry.Id) || string.IsNullOrWhiteSpace(entry.Name) || entry.Variants is null) {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Each logo in brand '{brandId}' requires a logical id, name, and variants.", options.ManifestPath));
                    continue;
                }

                var assetId = entry.Id!.Trim();
                if (resources.ContainsKey(assetId)) {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.DuplicateLogoId,
                        $"Logo registry contains duplicate logo id '{assetId}'; the later entry is ignored.", options.ManifestPath));
                    continue;
                }

                var color = LoadVariant(options.LogoDirectory, assetId, "color", entry.Variants.Color, warnings);
                var black = LoadVariant(options.LogoDirectory, assetId, "black", entry.Variants.Black, warnings);
                var white = LoadVariant(options.LogoDirectory, assetId, "white", entry.Variants.White, warnings);
                var primary = AvailableVariant(color) ?? AvailableVariant(black) ?? AvailableVariant(white) ?? color ?? black ?? white;
                if (primary is null) {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Logo '{assetId}' must declare at least one valid color, black, or white resource path.", options.ManifestPath));
                    continue;
                }

                black = ValidateVariantAspectRatio(assetId, "black", black, primary, warnings);
                white = ValidateVariantAspectRatio(assetId, "white", white, primary, warnings);
                var resource = new LogoResource(assetId, primary.RelativePath, primary.AbsolutePath, primary.Format,
                    primary.IntrinsicSize, primary.IsAvailable, patterns, isFallback) {
                    BrandId = brandId,
                    BrandName = brand.Name.Trim(),
                    Name = entry.Name.Trim(),
                    HasMultipleBrandLogos = brand.Logos.Count > 1,
                    SizingRule = primary.IntrinsicSize is { } intrinsicSize
                        ? LogoSizingRule.Select(intrinsicSize, sizingRules)
                        : null,
                    ColorVariant = color,
                    BlackVariant = black,
                    WhiteVariant = white,
                };
                resources.Add(assetId, resource);
                brandResources.Add(resource);
            }

            if (brandResources.Count > 0) {
                ordered.AddRange(brandResources);
                hasFallback |= isFallback;
            }
        }

        return ordered;
    }

    private static bool TryReadSizingRules(
        JsonElement configuration,
        out IReadOnlyList<LogoSizingRule> sizingRules) {
        sizingRules = LogoSizingRule.DefaultRules;
        if (configuration.ValueKind == JsonValueKind.Undefined) {
            return true;
        }

        if (configuration.ValueKind != JsonValueKind.Array || configuration.GetArrayLength() == 0) {
            return false;
        }

        IReadOnlyList<LogoRegistrySizingRule?> entries;
        try {
            entries = configuration.Deserialize<List<LogoRegistrySizingRule?>>(JsonOptions)!;
        }
        catch (JsonException) {
            return false;
        }

        var rules = new List<LogoSizingRule>(entries.Count);
        var ids = new HashSet<string>(IdComparer);
        foreach (var entry in entries) {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)
                || entry.MinAspectRatio is not { } minAspectRatio
                || entry.WidthLogical is not > 0m || entry.HeightLogical is not > 0m
                || !ids.Add(entry.Id.Trim())
                || (rules.Count == 0 ? minAspectRatio != 0m : minAspectRatio <= rules[^1].MinAspectRatio)) {
                return false;
            }

            rules.Add(new LogoSizingRule(entry.Id.Trim(), minAspectRatio,
                entry.WidthLogical.Value, entry.HeightLogical.Value));
        }

        sizingRules = rules.AsReadOnly();
        return true;
    }

    private static List<LogoResource> LoadIcons(
        LogoRegistryOptions options,
        IReadOnlyList<LogoRegistryManifestEntry?> entries,
        Dictionary<string, LogoResource> resources,
        List<LogoRegistryWarning> warnings) {
        var ordered = new List<LogoResource>();
        foreach (var entry in entries) {
            if (entry is null || !IsLogicalId(entry.Id) || string.IsNullOrWhiteSpace(entry.File)
                || !Enum.TryParse<LogoFormat>(entry.Format, true, out var format) || !Enum.IsDefined(format)) {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    "Each icon entry requires a logical id, file, and supported format.", options.ManifestPath));
                continue;
            }

            var assetId = entry.Id!.Trim();
            var variant = LoadVariant(options.LogoDirectory, assetId, "icon", entry.File, warnings, format);
            if (variant is null) {
                continue;
            }

            var resource = new LogoResource(assetId, variant.RelativePath, variant.AbsolutePath, variant.Format,
                variant.IntrinsicSize, variant.IsAvailable, Array.Empty<string>(), false);
            if (resources.TryAdd(assetId, resource)) {
                ordered.Add(resource);
            }
            else {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.DuplicateLogoId,
                    $"Icon registry contains duplicate id '{assetId}'; the later entry is ignored.", options.ManifestPath));
            }
        }

        return ordered;
    }

    private static bool IsLogicalId(string? value) {
        return !string.IsNullOrWhiteSpace(value) && !value.Contains('/') && !value.Contains('\\');
    }

    private static LogoVariantResource? ValidateVariantAspectRatio(
        string assetId,
        string variantName,
        LogoVariantResource? variant,
        LogoVariantResource primary,
        List<LogoRegistryWarning> warnings) {
        if (variant is not { IsAvailable: true, IntrinsicSize: { } size }
            || primary is not { IsAvailable: true, IntrinsicSize: { } primarySize }) {
            return variant;
        }

        var ratio = (double)size.WidthPx / (double)size.HeightPx;
        var primaryRatio = (double)primarySize.WidthPx / (double)primarySize.HeightPx;
        if (Math.Abs(ratio - primaryRatio) <= 1e-6 * Math.Max(ratio, primaryRatio)) {
            return variant;
        }

        warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
            $"Logo '{assetId}' {variantName} variant has a different aspect ratio from its primary resource; the variant is disabled.",
            variant.AbsolutePath));
        return variant with { IsAvailable = false };
    }

    private static LogoVariantResource? LoadVariant(
        string logoDirectory,
        string assetId,
        string variantName,
        string? file,
        List<LogoRegistryWarning> warnings,
        LogoFormat? requiredFormat = null) {
        if (string.IsNullOrWhiteSpace(file)) {
            return null;
        }

        var relativePath = file.Trim();
        if (Path.IsPathRooted(relativePath)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant must use a path relative to the logo directory.",
                relativePath));
            return null;
        }

        var normalizedDirectory = Path.GetFullPath(logoDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string absolutePath;
        try {
            absolutePath = Path.GetFullPath(Path.Combine(logoDirectory, relativePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException) {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant has an invalid path: {exception.Message}", relativePath));
            return null;
        }

        if (!absolutePath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant escapes the logo directory.",
                relativePath));
            return null;
        }

        var format = requiredFormat ?? FormatFromExtension(absolutePath);
        if (format is null || !HasExpectedExtension(absolutePath, format.Value)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant has an unsupported extension or mismatched format: '{relativePath}'.",
                relativePath));
            return null;
        }

        if (!File.Exists(absolutePath)) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.LogoFileUnavailable,
                $"Registered logo file for '{assetId}' {variantName} variant does not exist.",
                absolutePath));
            return new LogoVariantResource(relativePath, absolutePath, format.Value, null, false);
        }

        try {
            var intrinsicSize = ReadIntrinsicSize(absolutePath, format.Value);
            return new LogoVariantResource(relativePath, absolutePath, format.Value, intrinsicSize, true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or XmlException or UnauthorizedAccessException) {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant cannot read intrinsic dimensions: {exception.Message}",
                absolutePath));
            return new LogoVariantResource(relativePath, absolutePath, format.Value, null, false);
        }
    }

    private static LogoFormat? FormatFromExtension(string path) {
        return Path.GetExtension(path).ToLowerInvariant() switch {
            ".svg" => LogoFormat.Svg,
            ".png" => LogoFormat.Png,
            ".jpg" or ".jpeg" => LogoFormat.Jpeg,
            _ => null,
        };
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
            DtdProcessing = DtdProcessing.Ignore,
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

        var values = viewBox.Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 4
            || !decimal.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || !decimal.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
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
        var numerator = 1m;
        var denominator = 1m;
        if (trimmed.Length >= 2) {
            var suffix = trimmed[^2..].ToLowerInvariant();
            (decimal Numerator, decimal Denominator)? unit = suffix switch {
                "px" => (1m, 1m),
                "pt" => (96m, 72m),
                "pc" => (16m, 1m),
                "in" => (96m, 1m),
                "cm" => (96m, 2.54m),
                "mm" => (96m, 25.4m),
                _ => null,
            };
            if (unit is not null) {
                numerator = unit.Value.Numerator;
                denominator = unit.Value.Denominator;
                trimmed = trimmed[..^2].TrimEnd();
            }
        }

        if (!decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)) {
            return null;
        }

        try {
            return result * numerator / denominator;
        }
        catch (OverflowException) {
            return null;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNameCaseInsensitive = true,
    };

    private sealed record LogoRegistryManifest(
        int Version,
        IReadOnlyList<LogoRegistryBrand?>? Brands,
        IReadOnlyList<LogoRegistryManifestEntry?>? Logos,
        JsonElement SizingRules);

    private sealed record LogoRegistrySizingRule(
        string? Id,
        decimal? MinAspectRatio,
        decimal? WidthLogical,
        decimal? HeightLogical);

    private sealed record LogoRegistryBrand(
        string? Id,
        string? Name,
        IReadOnlyList<string?>? MakePatterns,
        bool? Fallback,
        IReadOnlyList<LogoRegistryLogo?>? Logos);

    private sealed record LogoRegistryLogo(
        string? Id,
        string? Name,
        LogoRegistryVariants? Variants);

    private sealed record LogoRegistryVariants(string? Color, string? Black, string? White);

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
