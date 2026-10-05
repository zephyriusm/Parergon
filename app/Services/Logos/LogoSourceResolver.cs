using Watermark.App.Models.Logos;

namespace Watermark.App.Services.Logos;

/// <summary>
/// Resolves an explicit configured LogoSource for the current image. Auto
/// uses the registry fallback when Make is missing, unmatched, or its resource
/// is unavailable. Explicit registered and None sources never fall back.
/// </summary>
public sealed class LogoSourceResolver {
    private readonly LogoRegistry _logoRegistry;

    public LogoSourceResolver(LogoRegistry logoRegistry) {
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
    }

    public bool TryResolve(
        LogoSource source,
        string? cameraMake,
        out ResolvedLogo? logo) {
        ArgumentNullException.ThrowIfNull(source);

        if (source is AutoLogoSource) {
            return TryResolveAsset(_logoRegistry.TryResolveAssetIdByMake(cameraMake), out logo)
                || TryResolveAsset(_logoRegistry.TryGetFallbackAssetId(), out logo);
        }

        logo = null;
        var assetId = source switch {
            NoneLogoSource => null,
            RegisteredLogoSource registered => registered.AssetId,
            _ => null,
        };
        return TryResolveAsset(assetId, out logo);
    }

    private bool TryResolveAsset(string? assetId, out ResolvedLogo? logo) {
        logo = null;
        if (string.IsNullOrWhiteSpace(assetId)) {
            return false;
        }

        try {
            logo = _logoRegistry.ResolveRequired(assetId);
            return true;
        }
        catch (LogoResolutionException) {
            return false;
        }
    }
}
