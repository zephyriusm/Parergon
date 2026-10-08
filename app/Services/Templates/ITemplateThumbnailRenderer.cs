using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates;

public interface ITemplateThumbnailRenderer {
    /// <summary>
    /// Renders a catalog snapshot. The caller owns the returned bitmap.
    /// </summary>
    Bitmap Render(TemplateThumbnailRequest request);
}
