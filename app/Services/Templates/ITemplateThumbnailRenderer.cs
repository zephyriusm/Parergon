using Avalonia.Media.Imaging;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

public interface ITemplateThumbnailRenderer {
    /// <summary>
    /// Renders a catalog snapshot. The caller owns the returned bitmap.
    /// </summary>
    Bitmap Render(TemplateThumbnailRequest request);
}
