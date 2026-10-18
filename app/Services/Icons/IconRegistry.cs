using Parergon.App.Models.Logos;
using Parergon.App.Services.Logos;

namespace Parergon.App.Services.Icons;

/// <summary>
/// Resolves fixed template decorations from an independent manifest. The
/// private resource loader shares SVG/path validation with logos, but these
/// resources never enter brand matching, Logo slots, or the Logo picker.
/// </summary>
public sealed class IconRegistry {
    private readonly LogoRegistry _resources;

    public IconRegistry()
        : this(new IconRegistryOptions(Path.Combine(AppContext.BaseDirectory, "assets", "icons"))) {
    }

    public IconRegistry(IconRegistryOptions options) {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.IconDirectory);
        _resources = new LogoRegistry(new LogoRegistryOptions(
            options.IconDirectory,
            options.ManifestPath ?? Path.Combine(options.IconDirectory, "icons.json")) {
            UseIconManifest = true,
        });
    }

    public ResolvedLogo ResolveRequired(string assetId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);
        if (!assetId.StartsWith("icon.", StringComparison.Ordinal)) {
            throw new ArgumentException("Decorative icon references must use an icon.* resource ID.", nameof(assetId));
        }
        return _resources.ResolveRequired(assetId);
    }
}
