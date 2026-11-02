using Parergon.App.Models.Templates;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Fonts;

public interface IFontFallbackHintService {
    Task<string?> GetResolvedHintAsync(FontFallbackHintRequest request,
        CancellationToken cancellationToken = default);

    Task<string?> GetHintAsync(FontSpec font, string text,
        CancellationToken cancellationToken = default);
}
