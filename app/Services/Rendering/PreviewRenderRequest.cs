using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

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
    internal PreviewTimingOperation? Timings { get; init; }

    public PreviewRequestKey Key => new(
        ImageIdentity,
        ImageVersion,
        EffectiveTemplateRevision,
        MetadataRevision,
        ProxyLevel,
        ColorConfiguration);
}
