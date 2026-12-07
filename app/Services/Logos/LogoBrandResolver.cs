using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Logos;

/// <summary>
/// Resolves the final Logo assetId for a Logo InfoBar item with the priority:
///   1. UI runtime selection (highest),
///   2. EXIF camera Make brand match (with slot preference),
///   3. the template default assetId.
/// </summary>
public sealed class LogoBrandResolver
{
    private readonly LogoRegistry _logoRegistry;

    public LogoBrandResolver(LogoRegistry logoRegistry)
    {
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
    }

    public string? ResolveAssetId(
        string? uiAssetId,
        string? cameraMake,
        string? templateDefaultAssetId,
        LogoPreference prefer = LogoPreference.Symbol,
        bool allowOtherKind = true)
    {
        if (!string.IsNullOrWhiteSpace(uiAssetId))
        {
            return uiAssetId;
        }

        var matched = _logoRegistry.TryResolveAssetIdByMake(cameraMake, prefer, allowOtherKind);
        if (matched is not null)
        {
            return matched;
        }

        return string.IsNullOrWhiteSpace(templateDefaultAssetId)
            ? null
            : templateDefaultAssetId;
    }
}
