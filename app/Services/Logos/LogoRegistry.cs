using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Logos;

/// <summary>
/// Resolves application-owned and user-owned Logo resources from v4 logos.json manifests.
/// Templates name only stable logical IDs; Native receives resolved absolute paths and formats.
/// </summary>
public sealed class LogoRegistry
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling         = JsonCommentHandling.Skip,
        AllowTrailingCommas         = true,
    };

    private readonly LogoRegistryOptions                       _options;
    private readonly IReadOnlyDictionary<string, LogoResource> _resources;
    private readonly IReadOnlyList<LogoResource>               _orderedResources;
    private readonly IReadOnlyList<BrandEntry>                 _brands;
    private readonly IReadOnlyDictionary<string, BrandEntry>   _brandsById;

    public LogoRegistry()
        : this(new LogoRegistryOptions(
            Path.Combine(AppContext.BaseDirectory, "assets", "logos")))
    {
    }

    public LogoRegistry(LogoRegistryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.LogoDirectory);

        var logoDirectory     = Path.GetFullPath(options.LogoDirectory);
        var manifestPath      = ResolveManifestPath(logoDirectory, options.ManifestPath);
        var userLogoDirectory = string.IsNullOrWhiteSpace(options.UserLogoDirectory)
            ? string.IsNullOrWhiteSpace(options.UserManifestPath)
                ? null
                : Path.GetDirectoryName(Path.GetFullPath(options.UserManifestPath))
            : Path.GetFullPath(options.UserLogoDirectory);
        var userManifestPath = userLogoDirectory is null
            ? null
            : ResolveManifestPath(userLogoDirectory, options.UserManifestPath);

        _options = options with
        {
            LogoDirectory     = logoDirectory,
            ManifestPath      = manifestPath,
            UserLogoDirectory = userLogoDirectory,
            UserManifestPath  = userManifestPath,
        };

        var load = Load(_options);
        _resources        = load.Resources;
        _orderedResources = load.OrderedResources;
        _brands           = load.Brands;
        _brandsById       = load.Brands.ToDictionary(brand => brand.BrandId, IdComparer);
        Warnings          = load.Warnings;
    }

    public IReadOnlyList<LogoResource> Resources => _orderedResources;

    public IReadOnlyList<LogoRegistryWarning> Warnings
    {
        get;
    }

    public LogoResource? TryGet(string? assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return null;
        }

        return _resources.TryGetValue(assetId.Trim(), out var resource) ? resource : null;
    }

    /// <summary>
    /// 按最长规范化 EXIF Make 子串匹配品牌，再严格按模板槽位偏好选择主造型；
    /// extras 子系列造型绝不参与自动识别，未匹配品牌或未命中可用造型时返回 null。
    /// </summary>
    public string? TryResolveAssetIdByMake(
        string? cameraMake,
        LogoPreference prefer = LogoPreference.Symbol,
        bool allowOtherKind = true)
    {
        if (string.IsNullOrWhiteSpace(cameraMake))
        {
            return null;
        }

        var         normalized = cameraMake.Trim().ToUpperInvariant();
        BrandEntry? bestBrand  = null;
        var         bestLength = 0;
        foreach (var brand in _brands)
        {
            foreach (var pattern in brand.MakePatterns)
            {
                if (pattern.Length > bestLength
                    && normalized.Contains(pattern, StringComparison.Ordinal))
                {
                    bestBrand  = brand;
                    bestLength = pattern.Length;
                }
            }
        }

        return bestBrand is null ? null : SelectPrimaryAssetId(bestBrand, prefer, allowOtherKind);
    }

    /// <summary>
    /// 返回指定品牌在 Gallery 一级选择器中优先展示的封面造型，优先匹配当前槽位偏好。
    /// </summary>
    public LogoResource? GetBrandCover(string? brandId, LogoPreference prefer = LogoPreference.Symbol)
    {
        if (string.IsNullOrWhiteSpace(brandId) || !_brandsById.TryGetValue(brandId.Trim(), out var brand))
        {
            return null;
        }

        var preferredId = SelectPrimaryAssetId(brand, prefer, allowOtherKind: true);
        if (preferredId is not null && _resources.TryGetValue(preferredId, out var preferred) && preferred.IsAvailable)
        {
            return preferred;
        }

        return brand.Resources.FirstOrDefault(static resource => resource.IsAvailable)
               ?? brand.Resources.FirstOrDefault();
    }

    public ResolvedLogo ResolveRequired(string assetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);

        if (!_resources.TryGetValue(assetId.Trim(), out var resource))
        {
            throw new LogoResolutionException(
                LogoResolutionErrorCode.UnknownLogo,
                $"Logo asset id '{assetId}' is not registered in '{_options.ManifestPath}'.");
        }

        if (!resource.IsAvailable || resource.IntrinsicSize is null)
        {
            throw new LogoResolutionException(
                LogoResolutionErrorCode.LogoFileUnavailable,
                $"Registered logo file for '{assetId}' is unavailable or invalid: '{resource.AbsolutePath}'.");
        }

        var color = AvailableVariant(resource.ColorVariant);
        var onDark = AvailableVariant(resource.OnDarkVariant);
        var mono = AvailableVariant(resource.MonoVariant);
        var hasColor = color is not null;

        return new ResolvedLogo(
            resource.Id,
            resource.AbsolutePath,
            resource.Format,
            resource.IntrinsicSize)
        {
            Kind             = resource.Kind,
            PreserveColor    = hasColor,
            HasColor         = hasColor,
            IsMonochromeOnly = !hasColor && mono is not null,
            SizingRule       = resource.SizingRule,
            OnDarkVariant    = onDark,
            MonoVariant      = mono,
        };
    }

    private string? SelectPrimaryAssetId(BrandEntry brand, LogoPreference prefer, bool allowOtherKind)
    {
        var primaryId   = prefer == LogoPreference.Wordmark ? brand.PrimaryWordmarkId : brand.PrimarySymbolId;
        var secondaryId = prefer == LogoPreference.Wordmark ? brand.PrimarySymbolId : brand.PrimaryWordmarkId;

        if (primaryId is not null && _resources.TryGetValue(primaryId, out var primary) && primary.IsAvailable)
        {
            return primary.Id;
        }

        if (allowOtherKind && secondaryId is not null
                           && _resources.TryGetValue(secondaryId, out var secondary) && secondary.IsAvailable)
        {
            return secondary.Id;
        }

        return null;
    }

    private static LogoVariantResource? AvailableVariant(LogoVariantResource? variant)
    {
        return variant is { IsAvailable: true, IntrinsicSize: not null } ? variant : null;
    }

    private static string ResolveManifestPath(string directory, string? manifestPath)
    {
        return string.IsNullOrWhiteSpace(manifestPath)
            ? Path.Combine(directory, "logos.json")
            : Path.GetFullPath(manifestPath);
    }

    private static LoadResult Load(LogoRegistryOptions options)
    {
        var warnings     = new List<LogoRegistryWarning>();
        var brands       = new List<MutableBrand>();
        var brandsBySlug = new Dictionary<string, MutableBrand>(IdComparer);
        var sizingRules  = LogoSizingRule.DefaultRules;

        var builtInManifestPath = options.ManifestPath!;
        if (!File.Exists(builtInManifestPath))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest '{builtInManifestPath}' does not exist.",
                builtInManifestPath));
            return new LoadResult(
                new Dictionary<string, LogoResource>(IdComparer),
                Array.Empty<LogoResource>(),
                Array.Empty<BrandEntry>(),
                warnings.AsReadOnly());
        }

        if (TryReadManifest(builtInManifestPath, warnings, isUserManifest: false, out var builtInManifest))
        {
            if (TryReadSizingRules(builtInManifest.SizingRules, out var customSizingRules))
            {
                sizingRules = customSizingRules;
            }
            else
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.ManifestInvalid,
                    "Logo sizingRules must be a non-empty array with unique ids, a first minAspectRatio of zero, strictly increasing thresholds, and positive container dimensions.",
                    builtInManifestPath));
                return new LoadResult(
                    new Dictionary<string, LogoResource>(IdComparer),
                    Array.Empty<LogoResource>(),
                    Array.Empty<BrandEntry>(),
                    warnings.AsReadOnly());
            }

            MergeManifestBrands(options.LogoDirectory, builtInManifestPath, builtInManifest.Brands, brands,
                brandsBySlug, warnings, isUserManifest: false);
        }
        else
        {
            return new LoadResult(
                new Dictionary<string, LogoResource>(IdComparer),
                Array.Empty<LogoResource>(),
                Array.Empty<BrandEntry>(),
                warnings.AsReadOnly());
        }

        // 加载可选的用户目录配置：目录/文件不存在时静默跳过，配置错误只记录警告而不影响内置品牌。
        if (!string.IsNullOrWhiteSpace(options.UserLogoDirectory)
            && !string.IsNullOrWhiteSpace(options.UserManifestPath)
            && File.Exists(options.UserManifestPath))
        {
            if (TryReadManifest(options.UserManifestPath, warnings, isUserManifest: true, out var userManifest))
            {
                if (userManifest.SizingRules.ValueKind != JsonValueKind.Undefined)
                {
                    if (TryReadSizingRules(userManifest.SizingRules, out var userSizingRules))
                    {
                        sizingRules = userSizingRules;
                    }
                    else
                    {
                        warnings.Add(new LogoRegistryWarning(
                            LogoRegistryWarningCode.ManifestInvalid,
                            "User logo sizingRules is invalid and ignored.",
                            options.UserManifestPath));
                    }
                }

                MergeManifestBrands(options.UserLogoDirectory, options.UserManifestPath, userManifest.Brands, brands,
                    brandsBySlug, warnings, isUserManifest: true);
            }
        }

        return FinalizeBrands(brands, sizingRules, warnings);
    }

    private static bool TryReadManifest(
        string manifestPath,
        List<LogoRegistryWarning> warnings,
        bool isUserManifest,
        out ParsedManifest manifest)
    {
        manifest = default!;
        try
        {
            using var stream   = File.OpenRead(manifestPath);
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
            {
                CommentHandling     = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.ManifestInvalid,
                    "Logo registry manifest root must be a JSON object.",
                    manifestPath));
                return false;
            }

            var         version     = 0;
            var         hasVersion  = false;
            JsonElement brandsElem  = default;
            JsonElement sizingElem  = default;
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, "$schema", StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(prop.Name, "version", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var v))
                    {
                        version    = v;
                        hasVersion = true;
                    }
                }
                else if (string.Equals(prop.Name, "brands", StringComparison.OrdinalIgnoreCase))
                {
                    brandsElem = prop.Value.Clone();
                }
                else if (string.Equals(prop.Name, "sizingRules", StringComparison.OrdinalIgnoreCase))
                {
                    sizingElem = prop.Value.Clone();
                }
                else
                {
                    warnings.Add(new LogoRegistryWarning(
                        LogoRegistryWarningCode.ManifestInvalid,
                        $"Unknown root property '{prop.Name}' in logo manifest.",
                        manifestPath));
                    return false;
                }
            }

            if (!hasVersion || version != 4 || brandsElem.ValueKind != JsonValueKind.Array)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.ManifestInvalid,
                    "Logo registry manifest must declare version 4 and a brands array.",
                    manifestPath));
                return false;
            }

            manifest = new ParsedManifest(brandsElem, sizingElem);
            return true;
        }
        catch (JsonException exception)
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestInvalid,
                $"Logo registry manifest is not valid JSON: {exception.Message}",
                manifestPath));
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            warnings.Add(new LogoRegistryWarning(
                isUserManifest ? LogoRegistryWarningCode.ManifestInvalid : LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest could not be read: {exception.Message}",
                manifestPath));
            return false;
        }
    }

    private static void MergeManifestBrands(
        string logoDirectory,
        string manifestPath,
        JsonElement brandsElement,
        List<MutableBrand> brands,
        Dictionary<string, MutableBrand> brandsBySlug,
        List<LogoRegistryWarning> warnings,
        bool isUserManifest)
    {
        var seenInManifest = new HashSet<string>(IdComparer);
        foreach (var entry in brandsElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.InvalidLogoEntry,
                    "Each brand entry must be a JSON object.",
                    manifestPath));
                continue;
            }

            if (!TryParseBrandEntry(entry, logoDirectory, manifestPath, warnings, out var parsed))
            {
                continue;
            }

            if (!seenInManifest.Add(parsed.Slug))
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.DuplicateLogoId,
                    $"Logo registry contains duplicate brand '{parsed.BrandId}'; the later entry is ignored.",
                    manifestPath));
                continue;
            }

            if (brandsBySlug.TryGetValue(parsed.Slug, out var existing))
            {
                // 同名品牌浅合并：仅覆写用户明确声明的字段与槽位，其余沿用内置品牌资源。
                if (!string.IsNullOrWhiteSpace(parsed.DisplayName))
                {
                    existing.DisplayName = parsed.DisplayName;
                }

                if (parsed.HasExplicitMatch)
                {
                    existing.MakePatterns = parsed.MakePatterns!;
                }

                if (parsed.SymbolSlot is not null)
                {
                    existing.SymbolSlot = parsed.SymbolSlot;
                }

                if (parsed.WordmarkSlot is not null)
                {
                    existing.WordmarkSlot = parsed.WordmarkSlot;
                }

                foreach (var extra in parsed.Extras)
                {
                    existing.MergeExtra(extra);
                }
            }
            else
            {
                var created = new MutableBrand(parsed.Slug, parsed.BrandId, parsed.DisplayName)
                {
                    MakePatterns = parsed.HasExplicitMatch
                        ? parsed.MakePatterns!
                        : [parsed.DisplayName.Trim().ToUpperInvariant()],
                    SymbolSlot   = parsed.SymbolSlot,
                    WordmarkSlot = parsed.WordmarkSlot,
                };
                foreach (var extra in parsed.Extras)
                {
                    created.MergeExtra(extra);
                }

                brandsBySlug.Add(parsed.Slug, created);
                brands.Add(created);
            }

            _ = isUserManifest;
        }
    }

    private static bool TryParseBrandEntry(
        JsonElement entry,
        string logoDirectory,
        string manifestPath,
        List<LogoRegistryWarning> warnings,
        out ParsedBrand parsed)
    {
        parsed = default!;
        string? rawId        = null;
        string? rawName      = null;
        string? rawDir       = null;
        bool    hasMatch     = false;
        IReadOnlyList<string>? matchPatterns = null;
        JsonElement symbolElem   = default;
        JsonElement wordmarkElem = default;
        JsonElement extrasElem   = default;

        foreach (var prop in entry.EnumerateObject())
        {
            if (string.Equals(prop.Name, "id", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        "Brand 'id' must be a string.", manifestPath));
                    return false;
                }

                rawId = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        "Brand 'name' must be a string.", manifestPath));
                    return false;
                }

                rawName = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "dir", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        "Brand 'dir' must be a relative directory string.", manifestPath));
                    return false;
                }

                rawDir = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "match", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        "Brand 'match' must be an array of strings.", manifestPath));
                    return false;
                }

                var items = new List<string?>();
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String)
                    {
                        warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                            "Each pattern in brand 'match' must be a string.", manifestPath));
                        return false;
                    }

                    items.Add(item.GetString());
                }

                hasMatch      = true;
                matchPatterns = NormalizeMakePatterns(items);
            }
            else if (string.Equals(prop.Name, "symbol", StringComparison.OrdinalIgnoreCase))
            {
                symbolElem = prop.Value.Clone();
            }
            else if (string.Equals(prop.Name, "wordmark", StringComparison.OrdinalIgnoreCase))
            {
                wordmarkElem = prop.Value.Clone();
            }
            else if (string.Equals(prop.Name, "extras", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        "Brand 'extras' must be an array.", manifestPath));
                    return false;
                }

                extrasElem = prop.Value.Clone();
            }
            else
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Unknown property '{prop.Name}' on brand entry.", manifestPath));
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(rawName))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                "Each brand requires a non-empty 'name'.", manifestPath));
            return false;
        }

        var displayName = rawName.Trim();
        var idSource    = rawId;
        if (idSource is not null)
        {
            idSource = idSource.Trim();
            if (idSource.StartsWith("brand.", StringComparison.OrdinalIgnoreCase))
            {
                idSource = idSource["brand.".Length..];
            }
        }

        if (!TryNormalizeSlug(idSource ?? displayName, out var brandSlug))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Brand '{displayName}' does not yield a valid logical id.", manifestPath));
            return false;
        }

        var brandId = "brand." + brandSlug;

        if (!TryValidateSubdirectory(rawDir, manifestPath, brandId, warnings, out var dirPrefix))
        {
            return false;
        }

        ParsedSlot? symbolSlot = null;
        if (symbolElem.ValueKind != JsonValueKind.Undefined)
        {
            symbolSlot = ParseSlot(symbolElem, LogoKind.Symbol, brandId + ".symbol", allowAlias: true, logoDirectory,
                dirPrefix, manifestPath, warnings);
            if (symbolSlot is null)
            {
                return false;
            }
        }

        ParsedSlot? wordmarkSlot = null;
        if (wordmarkElem.ValueKind != JsonValueKind.Undefined)
        {
            wordmarkSlot = ParseSlot(wordmarkElem, LogoKind.Wordmark, brandId + ".wordmark", allowAlias: true,
                logoDirectory, dirPrefix, manifestPath, warnings);
            if (wordmarkSlot is null)
            {
                return false;
            }
        }

        var extras     = new List<MutableExtra>();
        var extraSlugs = new HashSet<string>(IdComparer);
        if (extrasElem.ValueKind == JsonValueKind.Array)
        {
            foreach (var extraElem in extrasElem.EnumerateArray())
            {
                if (!TryParseExtra(extraElem, brandSlug, brandId, logoDirectory, dirPrefix, manifestPath, warnings,
                        out var extra))
                {
                    continue;
                }

                if (!extraSlugs.Add(extra.Slug))
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.DuplicateLogoId,
                        $"Brand '{brandId}' contains duplicate extra logo '{extra.AssetId}'; the later entry is ignored.",
                        manifestPath));
                    continue;
                }

                extras.Add(extra);
            }
        }

        parsed = new ParsedBrand(brandSlug, brandId, displayName, hasMatch, matchPatterns, symbolSlot, wordmarkSlot,
            extras);
        return true;
    }

    private static bool TryParseExtra(
        JsonElement element,
        string brandSlug,
        string brandId,
        string logoDirectory,
        string? dirPrefix,
        string manifestPath,
        List<LogoRegistryWarning> warnings,
        out MutableExtra extra)
    {
        extra = default!;
        if (element.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Each entry in '{brandId}.extras' must be an object.", manifestPath));
            return false;
        }

        string?     rawId        = null;
        string?     rawName      = null;
        JsonElement symbolElem   = default;
        JsonElement wordmarkElem = default;

        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, "id", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Extra 'id' in '{brandId}' must be a string.", manifestPath));
                    return false;
                }

                rawId = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Extra 'name' in '{brandId}' must be a string.", manifestPath));
                    return false;
                }

                rawName = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "symbol", StringComparison.OrdinalIgnoreCase))
            {
                symbolElem = prop.Value.Clone();
            }
            else if (string.Equals(prop.Name, "wordmark", StringComparison.OrdinalIgnoreCase))
            {
                wordmarkElem = prop.Value.Clone();
            }
            else
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Unknown property '{prop.Name}' on extra entry in '{brandId}'.", manifestPath));
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(rawName))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Each extra in '{brandId}' requires a non-empty 'name'.", manifestPath));
            return false;
        }

        var hasSymbol   = symbolElem.ValueKind != JsonValueKind.Undefined;
        var hasWordmark = wordmarkElem.ValueKind != JsonValueKind.Undefined;
        if (hasSymbol == hasWordmark)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Extra '{rawName.Trim()}' in '{brandId}' must declare exactly one of 'symbol' or 'wordmark'.",
                manifestPath));
            return false;
        }

        var idSource = rawId?.Trim();
        var prefix   = "brand." + brandSlug + ".";
        if (idSource is not null && idSource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            idSource = idSource[prefix.Length..];
        }

        if (!TryNormalizeSlug(idSource ?? rawName, out var extraSlug) || extraSlug is "symbol" or "wordmark")
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Extra '{rawName.Trim()}' in '{brandId}' has an invalid or reserved slug.", manifestPath));
            return false;
        }

        var assetId = prefix + extraSlug;
        var kind    = hasSymbol ? LogoKind.Symbol : LogoKind.Wordmark;
        var slot = ParseSlot(hasSymbol ? symbolElem : wordmarkElem, kind, assetId, allowAlias: false, logoDirectory,
            dirPrefix, manifestPath, warnings);
        if (slot is null)
        {
            return false;
        }

        extra = new MutableExtra(extraSlug, assetId, rawName.Trim(), slot);
        return true;
    }

    private static ParsedSlot? ParseSlot(
        JsonElement element,
        LogoKind kind,
        string assetId,
        bool allowAlias,
        string logoDirectory,
        string? dirPrefix,
        string manifestPath,
        List<LogoRegistryWarning> warnings)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var raw = element.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Logo '{assetId}' resource string cannot be empty.", manifestPath));
                return null;
            }

            if (raw.StartsWith('@'))
            {
                if (!allowAlias)
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Extra logo '{assetId}' cannot use alias '{raw}'.", manifestPath));
                    return null;
                }

                var expected = kind == LogoKind.Symbol ? "@wordmark" : "@symbol";
                if (!string.Equals(raw, expected, StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                        $"Logo '{assetId}' only supports alias '{expected}', got '{raw}'.", manifestPath));
                    return null;
                }

                return new ParsedSlot(kind, IsAlias: true, AliasTarget: kind == LogoKind.Symbol ? LogoKind.Wordmark : LogoKind.Symbol,
                    null, null, null);
            }

            var colorVariant = LoadVariant(logoDirectory, dirPrefix, assetId, "color", raw, warnings);
            if (colorVariant is null)
            {
                return null;
            }

            return new ParsedSlot(kind, IsAlias: false, null, colorVariant, null, null);
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' must be a resource path string or variant object.", manifestPath));
            return null;
        }

        string? colorPath  = null;
        string? onDarkPath = null;
        string? monoPath   = null;
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.String)
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Variant '{prop.Name}' on '{assetId}' must be a file path string.", manifestPath));
                return null;
            }

            if (string.Equals(prop.Name, "color", StringComparison.OrdinalIgnoreCase))
            {
                colorPath = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "onDark", StringComparison.OrdinalIgnoreCase))
            {
                onDarkPath = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "mono", StringComparison.OrdinalIgnoreCase))
            {
                monoPath = prop.Value.GetString();
            }
            else
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Unknown variant '{prop.Name}' on '{assetId}'. Allowed keys: color, onDark, mono.", manifestPath));
                return null;
            }
        }

        var color  = LoadVariant(logoDirectory, dirPrefix, assetId, "color", colorPath, warnings);
        var onDark = LoadVariant(logoDirectory, dirPrefix, assetId, "onDark", onDarkPath, warnings);
        var mono   = LoadVariant(logoDirectory, dirPrefix, assetId, "mono", monoPath, warnings);
        var primary = AvailableVariant(color) ?? AvailableVariant(mono) ?? AvailableVariant(onDark)
                      ?? color ?? mono ?? onDark;
        if (primary is null)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' must declare at least one valid color, onDark, or mono resource path.",
                manifestPath));
            return null;
        }

        onDark = ValidateVariantAspectRatio(assetId, "onDark", onDark, primary, warnings);
        mono   = ValidateVariantAspectRatio(assetId, "mono", mono, primary, warnings);
        return new ParsedSlot(kind, IsAlias: false, null, color, onDark, mono);
    }

    private static LoadResult FinalizeBrands(
        List<MutableBrand> builders,
        IReadOnlyList<LogoSizingRule> sizingRules,
        List<LogoRegistryWarning> warnings)
    {
        var resources        = new Dictionary<string, LogoResource>(IdComparer);
        var orderedResources = new List<LogoResource>();
        var brands           = new List<BrandEntry>();

        foreach (var builder in builders)
        {
            var symbolIsAlias   = builder.SymbolSlot is { IsAlias: true };
            var wordmarkIsAlias = builder.WordmarkSlot is { IsAlias: true };

            if (symbolIsAlias && wordmarkIsAlias)
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Brand '{builder.BrandId}' cannot alias 'symbol' and 'wordmark' to each other."));
                continue;
            }

            if (symbolIsAlias && (builder.WordmarkSlot is null || builder.WordmarkSlot.IsAlias))
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Brand '{builder.BrandId}' symbol alias '@wordmark' requires a valid 'wordmark' slot."));
                builder.SymbolSlot = null;
            }

            if (wordmarkIsAlias && (builder.SymbolSlot is null || builder.SymbolSlot.IsAlias))
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Brand '{builder.BrandId}' wordmark alias '@symbol' requires a valid 'symbol' slot."));
                builder.WordmarkSlot = null;
            }

            var concreteSlots = new List<(string AssetId, string Name, bool IsExtra, ParsedSlot Slot)>();
            if (builder.SymbolSlot is { IsAlias: false } symbolSlot)
            {
                concreteSlots.Add((builder.BrandId + ".symbol", "Symbol", false, symbolSlot));
            }

            if (builder.WordmarkSlot is { IsAlias: false } wordmarkSlot)
            {
                concreteSlots.Add((builder.BrandId + ".wordmark", "Wordmark", false, wordmarkSlot));
            }

            foreach (var extra in builder.Extras)
            {
                concreteSlots.Add((extra.AssetId, extra.Name, true, extra.Slot));
            }

            if (concreteSlots.Count == 0)
            {
                warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Brand '{builder.BrandId}' declares no valid logo resources."));
                continue;
            }

            var hasMultiple    = concreteSlots.Count > 1;
            var brandResources = new List<LogoResource>(concreteSlots.Count);
            foreach (var (assetId, name, isExtra, slot) in concreteSlots)
            {
                var primary = AvailableVariant(slot.Color) ?? AvailableVariant(slot.Mono)
                              ?? AvailableVariant(slot.OnDark) ?? slot.Color ?? slot.Mono ?? slot.OnDark!;
                var resource = new LogoResource(
                    assetId,
                    primary.RelativePath,
                    primary.AbsolutePath,
                    primary.Format,
                    primary.IntrinsicSize,
                    primary.IsAvailable,
                    builder.MakePatterns)
                {
                    BrandId               = builder.BrandId,
                    BrandName             = builder.DisplayName,
                    Name                  = name,
                    HasMultipleBrandLogos = hasMultiple,
                    Kind                  = slot.Kind,
                    IsExtra               = isExtra,
                    SizingRule = primary.IntrinsicSize is { } intrinsicSize
                        ? LogoSizingRule.Select(intrinsicSize, sizingRules)
                        : null,
                    ColorVariant  = slot.Color,
                    OnDarkVariant = slot.OnDark,
                    MonoVariant   = slot.Mono,
                };
                resources.Add(assetId, resource);
                orderedResources.Add(resource);
                brandResources.Add(resource);
            }

            var primarySymbolId = builder.SymbolSlot switch
            {
                { IsAlias: false } => builder.BrandId + ".symbol",
                { IsAlias: true, AliasTarget: LogoKind.Wordmark } when builder.WordmarkSlot is { IsAlias: false } =>
                    builder.BrandId + ".wordmark",
                _ => null,
            };
            var primaryWordmarkId = builder.WordmarkSlot switch
            {
                { IsAlias: false } => builder.BrandId + ".wordmark",
                { IsAlias: true, AliasTarget: LogoKind.Symbol } when builder.SymbolSlot is { IsAlias: false } =>
                    builder.BrandId + ".symbol",
                _ => null,
            };

            brands.Add(new BrandEntry(
                builder.BrandId,
                builder.MakePatterns,
                primarySymbolId,
                primaryWordmarkId,
                brandResources.AsReadOnly()));
        }

        return new LoadResult(
            resources,
            orderedResources.AsReadOnly(),
            brands.AsReadOnly(),
            warnings.AsReadOnly());
    }

    private static bool TryValidateSubdirectory(
        string? rawDir,
        string manifestPath,
        string brandId,
        List<LogoRegistryWarning> warnings,
        out string? dirPrefix)
    {
        dirPrefix = null;
        if (string.IsNullOrWhiteSpace(rawDir))
        {
            return true;
        }

        var trimmed = rawDir.Trim();
        if (Path.IsPathRooted(trimmed))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Brand '{brandId}' 'dir' must be a relative path.", manifestPath));
            return false;
        }

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(static seg => seg == ".."))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Brand '{brandId}' 'dir' cannot escape the logo directory.", manifestPath));
            return false;
        }

        dirPrefix = trimmed;
        return true;
    }

    internal static bool TryNormalizeSlug(string? raw, out string slug)
    {
        slug = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        foreach (var ch in trimmed)
        {
            if (ch is '/' or '\\' || char.IsControl(ch))
            {
                return false;
            }
        }

        var builder       = new StringBuilder(trimmed.Length);
        var lastWasDash   = true;
        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || ch is '-' or '_' or '.')
            {
                if (!lastWasDash)
                {
                    builder.Append('-');
                    lastWasDash = true;
                }
            }
            else
            {
                builder.Append(char.ToLowerInvariant(ch));
                lastWasDash = false;
            }
        }

        if (builder.Length > 0 && builder[^1] == '-')
        {
            builder.Length--;
        }

        if (builder.Length == 0)
        {
            return false;
        }

        slug = builder.ToString();
        return true;
    }

    private static bool TryReadSizingRules(
        JsonElement configuration,
        out IReadOnlyList<LogoSizingRule> sizingRules)
    {
        sizingRules = LogoSizingRule.DefaultRules;
        if (configuration.ValueKind == JsonValueKind.Undefined)
        {
            return true;
        }

        if (configuration.ValueKind != JsonValueKind.Array || configuration.GetArrayLength() == 0)
        {
            return false;
        }

        IReadOnlyList<LogoRegistrySizingRule?> entries;
        try
        {
            entries = configuration.Deserialize<List<LogoRegistrySizingRule?>>(JsonOptions)!;
        }
        catch (JsonException)
        {
            return false;
        }

        var rules = new List<LogoSizingRule>(entries.Count);
        var ids   = new HashSet<string>(IdComparer);
        foreach (var entry in entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Id)
                              || entry.MinAspectRatio is not { } minAspectRatio
                              || entry.WidthLogical is not > 0m || entry.HeightLogical is not > 0m
                              || !ids.Add(entry.Id.Trim())
                              || (rules.Count == 0 ? minAspectRatio != 0m : minAspectRatio <= rules[^1].MinAspectRatio))
            {
                return false;
            }

            rules.Add(new LogoSizingRule(entry.Id.Trim(), minAspectRatio,
                entry.WidthLogical.Value, entry.HeightLogical.Value));
        }

        sizingRules = rules.AsReadOnly();
        return true;
    }

    private static LogoVariantResource? ValidateVariantAspectRatio(
        string assetId,
        string variantName,
        LogoVariantResource? variant,
        LogoVariantResource primary,
        List<LogoRegistryWarning> warnings)
    {
        if (variant is not { IsAvailable: true, IntrinsicSize: { } size }
            || primary is not { IsAvailable: true, IntrinsicSize: { } primarySize })
        {
            return variant;
        }

        var ratio        = (double)size.WidthPx / (double)size.HeightPx;
        var primaryRatio = (double)primarySize.WidthPx / (double)primarySize.HeightPx;
        if (Math.Abs(ratio - primaryRatio) <= 1e-6 * Math.Max(ratio, primaryRatio))
        {
            return variant;
        }

        warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
            $"Logo '{assetId}' {variantName} variant has a different aspect ratio from its primary resource; the variant is disabled.",
            variant.AbsolutePath));
        return variant with { IsAvailable = false };
    }

    private static LogoVariantResource? LoadVariant(
        string logoDirectory,
        string? dirPrefix,
        string assetId,
        string variantName,
        string? file,
        List<LogoRegistryWarning> warnings)
    {
        if (string.IsNullOrWhiteSpace(file))
        {
            return null;
        }

        var rawFile = file.Trim();
        if (Path.IsPathRooted(rawFile))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant must use a path relative to the logo directory.",
                rawFile));
            return null;
        }

        var relativePath = string.IsNullOrEmpty(dirPrefix) ? rawFile : Path.Combine(dirPrefix, rawFile);
        var normalizedDirectory = Path.GetFullPath(logoDirectory)
                                      .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                  + Path.DirectorySeparatorChar;
        string absolutePath;
        try
        {
            absolutePath = Path.GetFullPath(Path.Combine(logoDirectory, relativePath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant has an invalid path: {exception.Message}", relativePath));
            return null;
        }

        if (!absolutePath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant escapes the logo directory.",
                relativePath));
            return null;
        }

        var format = FormatFromExtension(absolutePath);
        if (format is null || !HasExpectedExtension(absolutePath, format.Value))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant has an unsupported extension or mismatched format: '{relativePath}'.",
                relativePath));
            return null;
        }

        if (!File.Exists(absolutePath))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.LogoFileUnavailable,
                $"Registered logo file for '{assetId}' {variantName} variant does not exist.",
                absolutePath));
            return new LogoVariantResource(relativePath, absolutePath, format.Value, null, false);
        }

        try
        {
            var intrinsicSize = ReadIntrinsicSize(absolutePath, format.Value);
            return new LogoVariantResource(relativePath, absolutePath, format.Value, intrinsicSize, true);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or XmlException
                                              or UnauthorizedAccessException)
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.InvalidLogoEntry,
                $"Logo '{assetId}' {variantName} variant cannot read intrinsic dimensions: {exception.Message}",
                absolutePath));
            return new LogoVariantResource(relativePath, absolutePath, format.Value, null, false);
        }
    }

    private static LogoFormat? FormatFromExtension(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".svg" => LogoFormat.Svg,
            ".png" => LogoFormat.Png,
            ".jpg" or ".jpeg" => LogoFormat.Jpeg,
            _ => null,
        };
    }

    private static IReadOnlyList<string> NormalizeMakePatterns(IReadOnlyList<string?>? patterns)
    {
        if (patterns is null || patterns.Count == 0)
        {
            return Array.Empty<string>();
        }

        var seen       = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<string>(patterns.Count);
        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            var value = pattern.Trim().ToUpperInvariant();
            if (seen.Add(value))
            {
                normalized.Add(value);
            }
        }

        return normalized.AsReadOnly();
    }

    private static bool HasExpectedExtension(string path, LogoFormat format)
    {
        var extension = Path.GetExtension(path);
        return format switch
        {
            LogoFormat.Png => string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase),
            LogoFormat.Svg => string.Equals(extension, ".svg", StringComparison.OrdinalIgnoreCase),
            LogoFormat.Jpeg => string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static LogoIntrinsicSize ReadIntrinsicSize(string path, LogoFormat format)
    {
        return format switch
        {
            LogoFormat.Png => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Png)),
            LogoFormat.Jpeg => ToIntrinsicSize(ReadRasterSize(path, ImageFileFormat.Jpeg)),
            LogoFormat.Svg => ReadSvgSize(path),
            _ => throw new InvalidDataException($"Unsupported logo format '{format}'."),
        };
    }

    private static RasterImageSize ReadRasterSize(string path, ImageFileFormat format)
    {
        return ImageDimensionReader.Read(File.ReadAllBytes(path), format);
    }

    private static LogoIntrinsicSize ToIntrinsicSize(RasterImageSize size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new InvalidDataException("Logo dimensions must be positive.");
        }

        return new LogoIntrinsicSize(size.Width, size.Height);
    }

    private static LogoIntrinsicSize ReadSvgSize(string path)
    {
        var       settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, };
        using var stream   = File.OpenRead(path);
        using var reader   = XmlReader.Create(stream, settings);
        var       document = XDocument.Load(reader, LoadOptions.None);
        var       root     = document.Root;
        if (root is null || !string.Equals(root.Name.LocalName, "svg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("SVG root element must be <svg>.");
        }

        var width  = TryParseSvgLength(root.Attribute("width")?.Value);
        var height = TryParseSvgLength(root.Attribute("height")?.Value);
        if (width is > 0m && height is > 0m)
        {
            return new LogoIntrinsicSize(width.Value, height.Value);
        }

        var viewBox = root.Attribute("viewBox")?.Value;
        if (string.IsNullOrWhiteSpace(viewBox))
        {
            throw new InvalidDataException("SVG must declare positive width/height or a viewBox.");
        }

        var values = viewBox.Replace(',', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 4
            || !decimal.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || !decimal.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            || !decimal.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxWidth)
            || !decimal.TryParse(values[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewBoxHeight)
            || viewBoxWidth <= 0m
            || viewBoxHeight <= 0m)
        {
            throw new InvalidDataException(
                "SVG viewBox must contain four finite numeric values with positive width and height.");
        }

        return new LogoIntrinsicSize(viewBoxWidth, viewBoxHeight);
    }

    private static decimal? TryParseSvgLength(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed     = value.Trim();
        var numerator   = 1m;
        var denominator = 1m;
        if (trimmed.Length >= 2)
        {
            var suffix = trimmed[^2..].ToLowerInvariant();
            (decimal Numerator, decimal Denominator)? unit = suffix switch
            {
                "px" => (1m, 1m),
                "pt" => (96m, 72m),
                "pc" => (16m, 1m),
                "in" => (96m, 1m),
                "cm" => (96m, 2.54m),
                "mm" => (96m, 25.4m),
                _ => null,
            };
            if (unit is not null)
            {
                numerator   = unit.Value.Numerator;
                denominator = unit.Value.Denominator;
                trimmed     = trimmed[..^2].TrimEnd();
            }
        }

        if (!decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
        {
            return null;
        }

        try
        {
            return result * numerator / denominator;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private sealed record ParsedManifest(JsonElement Brands, JsonElement SizingRules);

    private sealed record LogoRegistrySizingRule(
        string? Id,
        decimal? MinAspectRatio,
        decimal? WidthLogical,
        decimal? HeightLogical);

    private sealed record ParsedSlot(
        LogoKind Kind,
        bool IsAlias,
        LogoKind? AliasTarget,
        LogoVariantResource? Color,
        LogoVariantResource? OnDark,
        LogoVariantResource? Mono);

    private sealed record ParsedBrand(
        string Slug,
        string BrandId,
        string DisplayName,
        bool HasExplicitMatch,
        IReadOnlyList<string>? MakePatterns,
        ParsedSlot? SymbolSlot,
        ParsedSlot? WordmarkSlot,
        IReadOnlyList<MutableExtra> Extras);

    private sealed record MutableExtra(string Slug, string AssetId, string Name, ParsedSlot Slot);

    private sealed class MutableBrand(string slug, string brandId, string displayName)
    {
        public string                Slug         { get; }      = slug;
        public string                BrandId      { get; }      = brandId;
        public string                DisplayName  { get; set; } = displayName;
        public IReadOnlyList<string> MakePatterns { get; set; } = Array.Empty<string>();
        public ParsedSlot?           SymbolSlot   { get; set; }
        public ParsedSlot?           WordmarkSlot { get; set; }
        public List<MutableExtra>    Extras       { get; }      = new();

        public void MergeExtra(MutableExtra incoming)
        {
            var index = Extras.FindIndex(item => IdComparer.Equals(item.Slug, incoming.Slug));
            if (index >= 0)
            {
                Extras[index] = incoming;
            }
            else
            {
                Extras.Add(incoming);
            }
        }
    }

    private sealed record BrandEntry(
        string BrandId,
        IReadOnlyList<string> MakePatterns,
        string? PrimarySymbolId,
        string? PrimaryWordmarkId,
        IReadOnlyList<LogoResource> Resources);

    private sealed record LoadResult(
        IReadOnlyDictionary<string, LogoResource> Resources,
        IReadOnlyList<LogoResource> OrderedResources,
        IReadOnlyList<BrandEntry> Brands,
        IReadOnlyList<LogoRegistryWarning> Warnings);
}
