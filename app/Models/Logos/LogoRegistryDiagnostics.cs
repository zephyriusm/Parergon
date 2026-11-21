namespace Parergon.App.Models.Logos;

public enum LogoRegistryWarningCode
{
    ManifestUnavailable,
    ManifestInvalid,
    InvalidLogoEntry,
    DuplicateLogoId,
    MultipleFallbackLogos,
    LogoFileUnavailable,
}

public sealed record LogoRegistryWarning(
    LogoRegistryWarningCode Code,
    string Message,
    string? Path = null);

public enum LogoResolutionErrorCode
{
    UnknownLogo,
    LogoFileUnavailable,
}

public sealed class LogoResolutionException : InvalidOperationException
{
    public LogoResolutionException(LogoResolutionErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    public LogoResolutionErrorCode Code
    {
        get;
    }
}
