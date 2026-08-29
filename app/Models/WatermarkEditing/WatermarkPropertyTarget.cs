namespace Watermark.App.Models.WatermarkEditing;

/// <summary>
/// Stable identity of the template content targeted by a property edit. The
/// identity is deliberately independent from the fixed capability key.
/// </summary>
public sealed record WatermarkPropertyTarget(
    string? InfoBarId = null,
    string? ItemId = null,
    string? CombinationItemId = null,
    string? LeafId = null) {
    public bool IsCombinationLeaf =>
        !string.IsNullOrWhiteSpace(CombinationItemId)
        || !string.IsNullOrWhiteSpace(LeafId);
}
