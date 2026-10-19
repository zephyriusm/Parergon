using System.Text;
using System.Text.Json;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Fonts;

/// <summary>Explains actual Native glyph selection without changing the text draft.</summary>
public sealed class FontFallbackHintService(
    FontRegistry fontRegistry,
    IFontFallbackDiagnosticsService diagnosticsService,
    ILocalizationService localizationService) : IFontFallbackHintService {
    public Task<string?> GetHintAsync(FontSpec font, string text,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(font);
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text)) {
            return Task.FromResult<string?>(null);
        }

        return Task.Run(() => {
            using var timingContext = PreviewTimingOperation.EnterCurrent("font_hint");
            return GetHint(font, text, cancellationToken);
        }, cancellationToken);
    }

    private string? GetHint(FontSpec font, string text, CancellationToken cancellationToken) {
        try {
            var primary = fontRegistry.ResolveForText(font.FontId, text).Resource;
            var queues = fontRegistry.ResolveGlyphFallbacks(primary, font.Bold, font.Italic);
            if (queues is null) {
                return null;
            }

            var usages = new List<FontFallbackUsage>();
            foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n').Split('\n')) {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line)) {
                    continue;
                }
                var result = diagnosticsService.MeasureWithFallbackDiagnostics(
                    primary.AbsolutePath, line, (double)font.FontSizePt * 96d / 72d,
                    primary.FreeTypeFaceIndex,
                    font.Italic && !FontStyleSelector.IsItalic(primary),
                    font.Bold && !FontStyleSelector.IsBold(primary), queues);
                usages.AddRange(result.Fallbacks);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (usages.Count == 0) {
                return null;
            }

            var selectedName = fontRegistry.Resources.FirstOrDefault(resource => resource.Id == font.FontId)
                ?.DisplayName ?? font.FontId;
            var entries = usages.GroupBy(usage => (usage.FontPath, usage.FontFaceIndex))
                .Select(group => localizationService.Format("Content_FontFallbackEntryFormat",
                    selectedName, FindFontName(group.Key.FontPath, group.Key.FontFaceIndex),
                    PreviewText(string.Concat(group.Select(usage => usage.Text)))));
            return localizationService.Format("Content_FontFallbackHintFormat", string.Join("; ", entries));
        } catch (FontResolutionException) {
            cancellationToken.ThrowIfCancellationRequested();
            return localizationService.Get("Content_FontFallbackFailed");
        } catch (InvalidOperationException exception) {
            cancellationToken.ThrowIfCancellationRequested();
            return localizationService.Get(exception.Message.Contains("fallback queue exhausted", StringComparison.Ordinal)
                ? "Content_FontFallbackFailed" : "Content_FontFallbackUnavailable");
        } catch (Exception exception) when (exception is ArgumentException or JsonException or OverflowException) {
            cancellationToken.ThrowIfCancellationRequested();
            return localizationService.Get("Content_FontFallbackUnavailable");
        }
    }

    private string FindFontName(string path, int faceIndex) {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fontRegistry.Resources.FirstOrDefault(resource =>
            string.Equals(resource.AbsolutePath, path, comparison)
            && resource.FreeTypeFaceIndex == faceIndex)?.DisplayName ?? Path.GetFileName(path);
    }

    private static string PreviewText(string text) {
        var runes = text.EnumerateRunes().Take(33).ToArray();
        var builder = new StringBuilder();
        foreach (var rune in runes.Take(32)) {
            builder.Append(rune.ToString());
        }
        if (runes.Length > 32) {
            builder.Append('…');
        }
        return builder.ToString();
    }
}
