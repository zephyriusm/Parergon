using Watermark.App.Models.Images;
using Watermark.App.Models.Native;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Rendering;

/// <summary>
/// Immutable Managed input snapshot for one asynchronous preview request.
/// NativeCompositionPlan remains internal to NativePreviewBitmapRenderer.
/// </summary>
public sealed record PreviewRenderRequest(
    string ImageIdentity,
    long ImageVersion,
    long EffectiveTemplateRevision,
    long MetadataRevision,
    LoadedImage SourceImage,
    EffectiveTemplate EffectiveTemplate,
    PreviewProxyLevel ProxyLevel,
    NativePreviewColorConfiguration ColorConfiguration)
{
    public PreviewRequestKey Key => new(
        ImageIdentity,
        ImageVersion,
        EffectiveTemplateRevision,
        MetadataRevision,
        ProxyLevel,
        ColorConfiguration);
}
