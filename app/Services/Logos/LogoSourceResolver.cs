using Watermark.App.Models.Logos;

namespace Watermark.App.Services.Logos;

/// <summary>
/// Resolves an explicit configured LogoSource for the current image. Auto is
/// intentionally independent from the registry fallback entry: no Make match
/// means that no Logo resource is rendered.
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

        logo = null;
        var assetId = source switch {
            NoneLogoSource => null,
            AutoLogoSource => _logoRegistry.TryResolveAssetIdByMake(cameraMake),
            RegisteredLogoSource registered => registered.AssetId,
            _ => null,
        };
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
