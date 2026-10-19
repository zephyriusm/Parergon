using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates;

/// <summary>Prefers registered previews while retaining rendering for edited templates.</summary>
public sealed class RegisteredTemplateThumbnailRenderer : ITemplateThumbnailRenderer {
    private readonly TemplatePreviewRegistry _registry;
    private readonly TemplateThumbnailRenderer _fallback;

    public RegisteredTemplateThumbnailRenderer(
        TemplatePreviewRegistry registry,
        TemplateThumbnailRenderer fallback) {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
    }

    public Bitmap Render(TemplateThumbnailRequest request) =>
        (request.FormattingOptions.CameraModelSymbols ? null : _registry.TryLoad(request)) ?? _fallback.Render(request);
}
