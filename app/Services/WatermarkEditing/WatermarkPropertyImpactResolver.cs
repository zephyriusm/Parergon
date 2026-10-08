using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.WatermarkEditing;

public sealed class WatermarkPropertyImpactResolver
{
    private readonly WatermarkPropertySupportRegistry _supportRegistry;

    public WatermarkPropertyImpactResolver(
        WatermarkPropertySupportRegistry supportRegistry)
    {
        _supportRegistry = supportRegistry
            ?? throw new ArgumentNullException(nameof(supportRegistry));
    }

    public PreviewImpact Resolve(WatermarkPropertyKey propertyKey)
    {
        ArgumentNullException.ThrowIfNull(propertyKey);
        if (!_supportRegistry.TryGetSupport(propertyKey, out var support))
        {
            throw new ArgumentException(
                $"Unknown watermark property key '{propertyKey.CanonicalName}'.",
                nameof(propertyKey));
        }

        return support.PreviewImpact;
    }
}
