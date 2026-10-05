using Watermark.App.Models.Templates;

namespace Watermark.App.Models.Logos;

/// <summary>
/// One application-owned resource from assets/logos/logos.json. File identity,
/// intrinsic dimensions, brand-matching patterns, and fallback role live here
/// rather than in a template.
/// </summary>
public sealed record LogoResource(
    string Id,
    string RelativePath,
    string AbsolutePath,
    LogoFormat Format,
    LogoIntrinsicSize? IntrinsicSize,
    bool IsAvailable,
    IReadOnlyList<string> MakePatterns,
    bool IsFallback) {
    /// <summary>
    /// Human-readable picker label derived from the logical registry ID.
    /// The UI never needs to inspect the resource path.
    /// </summary>
    public string DisplayName => LogoDisplayNameFormatter.FromAssetId(Id);
}

public sealed record LogoIntrinsicSize(decimal WidthPx, decimal HeightPx);

internal static class LogoDisplayNameFormatter {
    public static string FromAssetId(string assetId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);

        var name = assetId
            .Split('.', 2)
            .Last()
            .Replace('-', ' ')
            .Replace('_', ' ');
        return string.Join(
            " ",
            name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(static word => char.ToUpperInvariant(word[0]) + word[1..]));
    }
}

/// <summary>
/// Managed's fully resolved Logo input for the Native v8 plan.
/// </summary>
public sealed record ResolvedLogo(
    string AssetId,
    string AbsolutePath,
    LogoFormat Format,
    LogoIntrinsicSize IntrinsicSize) {
    public ArgbColor? TintColor { get; init; }

    public bool AutoForeground { get; init; }
}
