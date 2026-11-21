namespace Parergon.App.Services.Logos;

/// <summary>
/// Resolves the final Logo assetId for a Logo InfoBar item with the priority:
///   1. UI runtime selection (highest),
///   2. EXIF camera Make brand match,
///   3. the registry fallback entry,
///   4. the template default assetId.
/// </summary>
public sealed class LogoBrandResolver
{
    private readonly LogoRegistry _logoRegistry;

    public LogoBrandResolver(LogoRegistry logoRegistry)
    {
        _logoRegistry = logoRegistry ?? throw new ArgumentNullException(nameof(logoRegistry));
    }

    /// <param name="uiAssetId">
    /// Reserved for the upcoming UI. A non-blank UI selection always wins over
    /// every automatic source. The CLI pipeline currently passes null; the UI
    /// integration must pass its selection here once available.
    /// </param>
    /// <param name="cameraMake">EXIF Make value; may be null or blank.</param>
    /// <param name="templateDefaultAssetId">The template Logo item's default assetId.</param>
    public string? ResolveAssetId(
        string? uiAssetId,
        string? cameraMake,
        string? templateDefaultAssetId)
    {
        if (!string.IsNullOrWhiteSpace(uiAssetId))
        {
            return uiAssetId;
        }

        var matched = _logoRegistry.TryResolveAssetIdByMake(cameraMake);
        if (matched is not null)
        {
            return matched;
        }

        var fallback = _logoRegistry.TryGetFallbackAssetId();
        if (fallback is not null)
        {
            return fallback;
        }

        return string.IsNullOrWhiteSpace(templateDefaultAssetId)
            ? null
            : templateDefaultAssetId;
    }
}
