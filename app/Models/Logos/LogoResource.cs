using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Logos;

/// <summary>
/// Registered logo visual form.
/// </summary>
public enum LogoKind
{
    Symbol,
    Wordmark,
}

/// <summary>
/// One selectable logo design from assets/logos/logos.json. Its brand and
/// color variants are registry-owned rather than embedded in a template.
/// </summary>
public sealed record LogoResource(
    string Id,
    string RelativePath,
    string AbsolutePath,
    LogoFormat Format,
    LogoIntrinsicSize? IntrinsicSize,
    bool IsAvailable,
    IReadOnlyList<string> MakePatterns)
{
    public string BrandId
    {
        get;
        init;
    } = Id;

    public string BrandName
    {
        get;
        init;
    } = LogoDisplayNameFormatter.FromAssetId(Id);

    public string Name
    {
        get;
        init;
    } = LogoDisplayNameFormatter.FromAssetId(Id);

    public bool HasMultipleBrandLogos
    {
        get;
        init;
    }

    public LogoKind Kind
    {
        get;
        init;
    } = LogoKind.Symbol;

    public bool IsExtra
    {
        get;
        init;
    }

    public LogoSizingRule? SizingRule
    {
        get;
        init;
    }

    public LogoVariantResource? ColorVariant
    {
        get;
        init;
    }

    public LogoVariantResource? OnDarkVariant
    {
        get;
        init;
    }

    public LogoVariantResource? MonoVariant
    {
        get;
        init;
    }

    public bool HasColor => ColorVariant?.IsAvailable == true;

    public bool IsMonochromeOnly => !HasColor && MonoVariant?.IsAvailable == true;

    /// <summary>
    /// Manifest-owned picker label, qualified by design for multi-logo brands.
    /// </summary>
    public string DisplayName => HasMultipleBrandLogos ? $"{BrandName} · {Name}" : BrandName;
}

public sealed record LogoIntrinsicSize(decimal WidthPx, decimal HeightPx);

public sealed record LogoVariantResource(
    string RelativePath,
    string AbsolutePath,
    LogoFormat Format,
    LogoIntrinsicSize? IntrinsicSize,
    bool IsAvailable);

internal static class LogoDisplayNameFormatter
{
    public static string FromAssetId(string assetId)
    {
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
/// Managed's fully resolved logo input, including validated color variants.
/// </summary>
public sealed record ResolvedLogo(
    string AssetId,
    string AbsolutePath,
    LogoFormat Format,
    LogoIntrinsicSize IntrinsicSize)
{
    public LogoKind Kind
    {
        get;
        init;
    } = LogoKind.Symbol;

    public ArgbColor? TintColor
    {
        get;
        init;
    }

    public bool AutoForeground
    {
        get;
        init;
    }

    public bool PreserveColor
    {
        get;
        init;
    }

    public bool HasColor
    {
        get;
        init;
    }

    public bool IsMonochromeOnly
    {
        get;
        init;
    }

    public LogoSizingRule? SizingRule
    {
        get;
        init;
    }

    public LogoVariantResource? OnDarkVariant
    {
        get;
        init;
    }

    public LogoVariantResource? MonoVariant
    {
        get;
        init;
    }
}
