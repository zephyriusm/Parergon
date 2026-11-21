namespace Parergon.App.Models.Fonts;

public enum FontRegistryWarningCode
{
    ManifestUnavailable,
    ManifestInvalid,
    InvalidFontEntry,
    DuplicateFontId,
    FontFileUnavailable,
    RequestedFontUnavailable,
    DefaultFontUnavailable,
}

/// <summary>
/// A non-fatal managed font-registry or resolution diagnostic. Native text
/// rendering has independent per-render diagnostics for glyph-level warnings.
/// </summary>
public sealed record FontRegistryWarning(
    FontRegistryWarningCode Code,
    string Message,
    string? Path = null);

public enum FontResolutionErrorCode
{
    NoUsableFonts,
    RequiredFontUnavailable,
}

public sealed class FontResolutionException : InvalidOperationException
{
    public FontResolutionException(FontResolutionErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    public FontResolutionErrorCode Code
    {
        get;
    }
}

public sealed record FontResolution(
    FontResource Resource,
    IReadOnlyList<FontRegistryWarning> Warnings);
