using Watermark.App.Models.Native;

namespace Watermark.App.Models.Rendering;

/// <summary>
/// Immutable identity of one renderable PreviewBitmap result. Revisions make a
/// stale result distinguishable even when paths or template IDs are reused.
/// </summary>
public readonly record struct PreviewRequestKey(
    string ImageIdentity,
    long ImageVersion,
    long EffectiveTemplateRevision,
    long MetadataRevision,
    PreviewProxyLevel ProxyLevel,
    NativePreviewColorConfiguration ColorConfiguration);
