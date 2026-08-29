namespace Watermark.App.Models.Logos;

/// <summary>
/// Configured Logo source selected by the Inspector. It deliberately carries
/// logical asset identity rather than a file path.
/// </summary>
public abstract record LogoSource {
    public static LogoSource Auto { get; } = new AutoLogoSource();

    public static LogoSource None { get; } = new NoneLogoSource();

    public static RegisteredLogoSource Registered(string assetId) {
        return new RegisteredLogoSource(assetId);
    }

    public static LogoSource FromTemplate(bool isActive, string? assetId) {
        return isActive && !string.IsNullOrWhiteSpace(assetId)
            ? Registered(assetId)
            : None;
    }
}

public sealed record AutoLogoSource : LogoSource;

public sealed record NoneLogoSource : LogoSource;

public sealed record RegisteredLogoSource : LogoSource {
    public RegisteredLogoSource(string assetId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);
        AssetId = assetId;
    }

    public string AssetId { get; }
}
