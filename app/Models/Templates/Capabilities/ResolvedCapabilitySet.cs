using System.Collections;

namespace Watermark.App.Models.Templates.Capabilities;

/// <summary>
/// Stable, UI-facing capability output. It is immutable from the caller's
/// perspective and never exposes the sidecar JSON representation.
/// </summary>
public sealed class ResolvedCapabilitySet : IReadOnlyList<ResolvedCapability> {
    private readonly IReadOnlyList<ResolvedCapability> _capabilities;

    public ResolvedCapabilitySet(IEnumerable<ResolvedCapability> capabilities) {
        ArgumentNullException.ThrowIfNull(capabilities);
        _capabilities = Array.AsReadOnly(capabilities.ToArray());
    }

    public static ResolvedCapabilitySet Empty { get; } = new([]);

    public int Count => _capabilities.Count;

    public ResolvedCapability this[int index] => _capabilities[index];

    public bool Contains(WatermarkPropertyKey propertyKey) {
        ArgumentNullException.ThrowIfNull(propertyKey);
        return _capabilities.Any(capability => capability.PropertyKey == propertyKey);
    }

    public IEnumerator<ResolvedCapability> GetEnumerator() => _capabilities.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
