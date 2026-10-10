namespace Parergon.App.Services.Templates;

/// <summary>Expands a text's font variant against its InfoBar default without changing explicit font IDs.</summary>
public static class TemplateFontIdResolver {
    public static string Resolve(string fontId, string? defaultFontId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(fontId);

        // Complete IDs retain their existing precedence and registry fallback behavior.
        if (fontId.Contains('.')) {
            return fontId;
        }

        if (!IsVariantKey(fontId)) {
            throw new ArgumentException(
                $"Font variant '{fontId}' must contain lowercase letters or digits separated by single hyphens.",
                nameof(fontId));
        }

        var separator = defaultFontId?.LastIndexOf('.') ?? -1;
        if (defaultFontId is null
            || !defaultFontId.StartsWith("font.", StringComparison.Ordinal)
            || separator <= "font.".Length
            || !IsVariantKey(defaultFontId["font.".Length..separator])
            || !IsVariantKey(defaultFontId[(separator + 1)..])) {
            throw new ArgumentException(
                $"Font variant '{fontId}' requires an InfoBar defaultFontId in the form 'font.family.variant'.",
                nameof(defaultFontId));
        }

        return defaultFontId[..(separator + 1)] + fontId;
    }

    private static bool IsVariantKey(string value) {
        if (value.Length == 0 || value[0] == '-' || value[^1] == '-') {
            return false;
        }

        for (var index = 0; index < value.Length; index++) {
            var character = value[index];
            if (character is >= 'a' and <= 'z' or >= '0' and <= '9') {
                continue;
            }
            if (character != '-' || (index > 0 && value[index - 1] == '-')) {
                return false;
            }
        }

        return true;
    }
}
