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

    public Task<string?> GetResolvedHintAsync(FontFallbackHintRequest request,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Font);
        ArgumentNullException.ThrowIfNull(request.Text);
        if (!double.IsFinite(request.FontSizePixels) || request.FontSizePixels <= 0) {
            throw new ArgumentOutOfRangeException(nameof(request), "The resolved font size must be positive and finite.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.Text)) return Task.FromResult<string?>(null);
        return Task.Run(() => {
            using var timingContext = PreviewTimingOperation.EnterCurrent("font_hint");
            return Diagnose(() => Describe(request, request.Font.DisplayName, cancellationToken), cancellationToken);
        }, cancellationToken);
    }

    private string? GetHint(FontSpec font, string text, CancellationToken cancellationToken) => Diagnose(() => {
        var primary = fontRegistry.ResolveForText(font.FontId, text).Resource;
        var queues = fontRegistry.ResolveGlyphFallbacks(primary, font.Bold, font.Italic);
        var selectedName = fontRegistry.Resources.FirstOrDefault(resource => resource.Id == font.FontId)?.DisplayName ?? font.FontId;
        return Describe(new FontFallbackHintRequest(primary, (double)font.FontSizePt * 96d / 72d, queues, text,
            font.Italic && !FontStyleSelector.IsItalic(primary), font.Bold && !FontStyleSelector.IsBold(primary)),
            selectedName, cancellationToken);
    }, cancellationToken);

    private string? Describe(FontFallbackHintRequest request, string selectedName, CancellationToken cancellationToken) {
        if (request.Fallbacks is null) return null;
        var usages = new List<FontFallbackUsage>();
        foreach (var line in request.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')) {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var result = diagnosticsService.MeasureWithFallbackDiagnostics(request.Font.AbsolutePath, line, request.FontSizePixels,
                request.Font.FreeTypeFaceIndex, request.SyntheticItalic, request.SyntheticBold, request.Fallbacks);
            usages.AddRange(result.Fallbacks);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (usages.Count == 0) return null;
        var entries = usages.GroupBy(usage => (usage.FontPath, usage.FontFaceIndex))
            .Select(group => localizationService.Format("Content_FontFallbackEntryFormat", selectedName,
                FindFontName(group.Key.FontPath, group.Key.FontFaceIndex),
                PreviewText(string.Concat(group.Select(usage => usage.Text)))));
        return localizationService.Format("Content_FontFallbackHintFormat", string.Join("; ", entries));
    }

    private string? Diagnose(Func<string?> diagnostic, CancellationToken cancellationToken) {
        try {
            return diagnostic();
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
