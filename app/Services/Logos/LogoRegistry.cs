using System.Text;
using System.Text.Json;
using System.Xml;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Logos;

/// <summary>
/// Resolves application-owned and user-owned Logo resources from v4 logos.json manifests.
/// Templates name only stable logical IDs; Native receives resolved absolute paths and formats.
/// </summary>
public sealed class LogoRegistry
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;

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

        var logoDirectory = Path.GetFullPath(options.LogoDirectory);
        var manifestPath  = ResolveManifestPath(logoDirectory, options.ManifestPath);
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

    public IReadOnlyList<LogoRegistryWarning> Warnings { get; }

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

        var color    = AvailableVariant(resource.ColorVariant);
        var onDark   = AvailableVariant(resource.OnDarkVariant);
        var mono     = AvailableVariant(resource.MonoVariant);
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

        var builtInManifestPath = options.ManifestPath!;
        if (!File.Exists(builtInManifestPath))
        {
            warnings.Add(new LogoRegistryWarning(
                LogoRegistryWarningCode.ManifestUnavailable,
                $"Logo registry manifest '{builtInManifestPath}' does not exist.",
                builtInManifestPath));
            return EmptyResult(warnings);
        }

        if (!TryReadManifest(builtInManifestPath, warnings, isUserManifest: false, out var builtInBrands))
        {
            return EmptyResult(warnings);
        }

        MergeManifestBrands(options.LogoDirectory, builtInManifestPath, builtInBrands, brands, brandsBySlug, warnings);

        // 加载可选的用户目录配置：目录/文件不存在时静默跳过，配置错误只记录警告而不影响内置品牌。
        if (!string.IsNullOrWhiteSpace(options.UserLogoDirectory)
            && !string.IsNullOrWhiteSpace(options.UserManifestPath)
            && File.Exists(options.UserManifestPath))
        {
            if (TryReadManifest(options.UserManifestPath, warnings, isUserManifest: true, out var userBrands))
            {
                MergeManifestBrands(options.UserLogoDirectory, options.UserManifestPath, userBrands, brands,
                    brandsBySlug, warnings);
            }
        }

        return FinalizeBrands(brands, warnings);
    }

    private static LoadResult EmptyResult(List<LogoRegistryWarning> warnings) =>
        new(new Dictionary<string, LogoResource>(IdComparer),
            Array.Empty<LogoResource>(),
            Array.Empty<BrandEntry>(),
            warnings.AsReadOnly());

    private static bool TryReadManifest(
        string manifestPath,
        List<LogoRegistryWarning> warnings,
        bool isUserManifest,
        out IReadOnlyList<JsonElement> brandElements)
    {
        brandElements = Array.Empty<JsonElement>();
        try
        {
            using var stream = File.OpenRead(manifestPath);
            var       dto    = JsonSerializer.Deserialize<LogoManifestDto>(stream, LogoManifestJson.Options);
            if (dto is null)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.ManifestInvalid,
                    "Logo registry manifest root must be a JSON object.",
                    manifestPath));
                return false;
            }

            if (dto.ExtensionData is not null)
            {
                foreach (var key in dto.ExtensionData.Keys)
                {
                    if (string.Equals(key, "$schema", StringComparison.Ordinal)
                        || string.Equals(key, "sizingRules", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    warnings.Add(new LogoRegistryWarning(
                        LogoRegistryWarningCode.ManifestInvalid,
                        $"Unknown root property '{key}' in logo manifest.",
                        manifestPath));
                    return false;
                }
            }

            if (dto.Version != 4 || dto.Brands is null)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.ManifestInvalid,
                    "Logo registry manifest must declare version 4 and a brands array.",
                    manifestPath));
                return false;
            }

            brandElements = dto.Brands;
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
        IReadOnlyList<JsonElement> brandElements,
        List<MutableBrand> brands,
        Dictionary<string, MutableBrand> brandsBySlug,
        List<LogoRegistryWarning> warnings)
    {
        var seenInManifest = new HashSet<string>(IdComparer);
        foreach (var entry in brandElements)
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.InvalidLogoEntry,
                    "Each brand entry must be a JSON object.",
                    manifestPath));
                continue;
            }

            LogoBrandDto? dto;
            try
            {
                dto = entry.Deserialize<LogoBrandDto>(LogoManifestJson.Options);
            }
            catch (JsonException exception)
            {
                warnings.Add(new LogoRegistryWarning(
                    LogoRegistryWarningCode.InvalidLogoEntry,
                    $"Brand entry has invalid field types: {exception.Message}",
                    manifestPath));
                continue;
            }

            if (dto is null || !TryBuildBrand(dto, logoDirectory, manifestPath, warnings, out var parsed))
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
        }
    }

    private static bool TryBuildBrand(
        LogoBrandDto dto,
        string logoDirectory,
        string manifestPath,
        List<LogoRegistryWarning> warnings,
        out ParsedBrand parsed)
    {
        parsed = default!;
        if (dto.ExtensionData is { Count: > 0 })
        {
            var unknownKey = dto.ExtensionData.Keys.First();
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Unknown property '{unknownKey}' on brand entry.", manifestPath));
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                "Each brand requires a non-empty 'name'.", manifestPath));
            return false;
        }

        var displayName = dto.Name.Trim();
        var idSource    = dto.Id?.Trim();
        if (idSource is not null && idSource.StartsWith("brand.", StringComparison.OrdinalIgnoreCase))
        {
            idSource = idSource["brand.".Length..];
        }

        if (!TryNormalizeSlug(idSource ?? displayName, out var brandSlug))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Brand '{displayName}' does not yield a valid logical id.", manifestPath));
            return false;
        }

        var brandId = "brand." + brandSlug;
        if (!TryValidateSubdirectory(dto.Dir, manifestPath, brandId, warnings, out var dirPrefix))
        {
            return false;
        }

        ParsedSlot? symbolSlot = null;
        if (dto.Symbol is not null)
        {
            symbolSlot = ParseSlot(dto.Symbol, LogoKind.Symbol, brandId + ".symbol", allowAlias: true, logoDirectory,
                dirPrefix, manifestPath, warnings);
            if (symbolSlot is null)
            {
                return false;
            }
        }

        ParsedSlot? wordmarkSlot = null;
        if (dto.Wordmark is not null)
        {
            wordmarkSlot = ParseSlot(dto.Wordmark, LogoKind.Wordmark, brandId + ".wordmark", allowAlias: true,
                logoDirectory, dirPrefix, manifestPath, warnings);
            if (wordmarkSlot is null)
            {
                return false;
            }
        }

        var extras     = new List<MutableExtra>();
        var extraSlugs = new HashSet<string>(IdComparer);
        if (dto.Extras is not null)
        {
            foreach (var extraElem in dto.Extras)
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

        var hasMatch      = dto.Match is not null;
        var matchPatterns = hasMatch ? NormalizeMakePatterns(dto.Match) : null;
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

        LogoExtraDto? dto;
        try
        {
            dto = element.Deserialize<LogoExtraDto>(LogoManifestJson.Options);
        }
        catch (JsonException exception)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Extra entry in '{brandId}' has invalid field types: {exception.Message}", manifestPath));
            return false;
        }

        if (dto is null)
        {
            return false;
        }

        if (dto.ExtensionData is { Count: > 0 })
        {
            var unknownKey = dto.ExtensionData.Keys.First();
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Unknown property '{unknownKey}' on extra entry in '{brandId}'.", manifestPath));
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Each extra in '{brandId}' requires a non-empty 'name'.", manifestPath));
            return false;
        }

        var hasSymbol   = dto.Symbol is not null;
        var hasWordmark = dto.Wordmark is not null;
        if (hasSymbol == hasWordmark)
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Extra '{dto.Name.Trim()}' in '{brandId}' must declare exactly one of 'symbol' or 'wordmark'.",
                manifestPath));
            return false;
        }

        var idSource = dto.Id?.Trim();
        var prefix   = "brand." + brandSlug + ".";
        if (idSource is not null && idSource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            idSource = idSource[prefix.Length..];
        }

        if (!TryNormalizeSlug(idSource ?? dto.Name, out var extraSlug) || extraSlug is "symbol" or "wordmark")
        {
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry,
                $"Extra '{dto.Name.Trim()}' in '{brandId}' has an invalid or reserved slug.", manifestPath));
            return false;
        }

        var assetId = prefix + extraSlug;
        var kind    = hasSymbol ? LogoKind.Symbol : LogoKind.Wordmark;
        var slot = ParseSlot((hasSymbol ? dto.Symbol : dto.Wordmark)!, kind, assetId, allowAlias: false, logoDirectory,
            dirPrefix, manifestPath, warnings);
        if (slot is null)
        {
            return false;
        }

        extra = new MutableExtra(extraSlug, assetId, dto.Name.Trim(), slot);
        return true;
    }

    private static ParsedSlot? ParseSlot(
        LogoSlotDto dto,
        LogoKind kind,
        string assetId,
        bool allowAlias,
        string logoDirectory,
        string? dirPrefix,
        string manifestPath,
        List<LogoRegistryWarning> warnings)
    {
        if (dto.IsShorthand)
        {
            var raw = dto.Shorthand!.Trim();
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

                return new ParsedSlot(kind, IsAlias: true,
                    AliasTarget: kind == LogoKind.Symbol ? LogoKind.Wordmark : LogoKind.Symbol,
                    null, null, null);
            }

            var colorVariant = LoadVariant(logoDirectory, dirPrefix, assetId, "color", raw, warnings);
            return colorVariant is null
                ? null
                : new ParsedSlot(kind, IsAlias: false, null, colorVariant, null, null);
        }

        var color  = LoadVariant(logoDirectory, dirPrefix, assetId, "color", dto.Color, warnings);
        var onDark = LoadVariant(logoDirectory, dirPrefix, assetId, "onDark", dto.OnDark, warnings);
        var mono   = LoadVariant(logoDirectory, dirPrefix, assetId, "mono", dto.Mono, warnings);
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
                    ColorVariant          = slot.Color,
                    OnDarkVariant         = slot.OnDark,
                    MonoVariant           = slot.Mono,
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
        if (SafeRelativePathResolver.TryValidateRelativeSubdirectory(rawDir, out dirPrefix, out var failure))
        {
            return true;
        }

        var message = failure == SafeRelativePathFailure.Rooted
            ? $"Brand '{brandId}' 'dir' must be a relative path."
            : $"Brand '{brandId}' 'dir' cannot escape the logo directory.";
        warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry, message, manifestPath));
        return false;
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

        var builder     = new StringBuilder(trimmed.Length);
        var lastWasDash = true;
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
        if (!SafeRelativePathResolver.TryResolve(logoDirectory, relativePath, out var absolutePath, out var failure,
                out var errorDetail))
        {
            var message = failure == SafeRelativePathFailure.InvalidPath
                ? $"Logo '{assetId}' {variantName} variant has an invalid path: {errorDetail}"
                : $"Logo '{assetId}' {variantName} variant escapes the logo directory.";
            warnings.Add(new LogoRegistryWarning(LogoRegistryWarningCode.InvalidLogoEntry, message, relativePath));
            return null;
        }

        var format = FormatFromExtension(absolutePath);
        if (format is null)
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
            var intrinsicSize = LogoIntrinsicSizeReader.Read(absolutePath, format.Value);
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
        public string Slug { get; } = slug;

        public string BrandId { get; } = brandId;

        public string DisplayName { get; set; } = displayName;

        public IReadOnlyList<string> MakePatterns { get; set; } = Array.Empty<string>();

        public ParsedSlot? SymbolSlot { get; set; }

        public ParsedSlot? WordmarkSlot { get; set; }

        public List<MutableExtra> Extras { get; } = new();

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
