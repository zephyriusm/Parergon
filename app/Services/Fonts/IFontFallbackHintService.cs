using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Fonts;

public interface IFontFallbackHintService {
    Task<string?> GetHintAsync(FontSpec font, string text,
        CancellationToken cancellationToken = default);
}
