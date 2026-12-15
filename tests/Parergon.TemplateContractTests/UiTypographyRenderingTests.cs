using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Parergon.App.Themes;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class UiTypographyRenderingTests
{
    private static readonly Regex FontSizeRegex = new(
        @"FontSize=""(?<val>[^""]+)""|Property=""FontSize""\s+Value=""(?<val>[^""]+)""",
        RegexOptions.Compiled);

    private static readonly Regex DisplaySerifUsageRegex = new(
        @"\b(brand-title|display-title|preview-empty-title|Font\.DisplaySerif)\b",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, int> AllowedElevenPxFiles = new(StringComparer.Ordinal)
    {
        ["app/Themes/CompositeInputs.axaml"]                    = 1, // composite-input-unit (du / %)
        ["app/Themes/Controls.axaml"]                           = 2, // image-data-affix, image-data-count-pill
        ["app/Themes/Gallery.axaml"]                            = 1, // gallery-logo-count
        ["app/Views/Controls/BlockColorPicker.axaml"]           = 2, // ColorPreviewAlphaLabel, %
        ["app/Views/Settings/SettingsWindow.axaml"]             = 5, // Log level / DEV badges + 3 hex swatches
        ["app/Views/Shared/TemplateLibraryFiltersView.axaml"]   = 1, // CountLabel
        ["app/Views/Shell/DiagnosticDetailCardView.axaml"]      = 1, // DiagnosticFlyoutTime
        ["app/Views/Shell/MainWindow.axaml"]                    = 2, // Header update badge + DEV badge
        ["app/Views/Studio/StudioCanvasInspectorView.axaml"]    = 1, // 44px overflow table cell
    };

    private static readonly Dictionary<string, int> AllowedViewDisplaySerifFiles = new(StringComparer.Ordinal)
    {
        ["app/Views/Shell/MainWindow.axaml"]                    = 1, // brand-title
        ["app/Views/Gallery/GalleryView.axaml"]                 = 1, // preview-empty-title
        ["app/Views/Studio/StudioTemplateBrowserView.axaml"]    = 1, // display-title
        ["app/Views/Studio/StudioView.axaml"]                   = 1, // preview-empty-title (!HasDraft)
        ["app/Views/Settings/SettingsWindow.axaml"]             = 1, // display-title (About ProductName)
    };

    [Theory]
    [InlineData(FontWeight.Normal)]
    [InlineData(FontWeight.Medium)]
    [InlineData(FontWeight.SemiBold)]
    [InlineData(FontWeight.Bold)]
    public async Task Ui_font_weights_resolve_to_embedded_inter_and_noto_sans_sc_without_pseudo_bold(FontWeight weight)
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var fontUi = GetFontResource("Font.UI");
            AssertMixedRuns(fontUi, weight, "Parergon摄影", "Inter", "Noto Sans SC");
        });
    }

    [Fact]
    public async Task Default_font_family_resolves_chinese_semibold_without_pseudo_bold()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            AssertMixedRuns(FontManager.Current.DefaultFontFamily, FontWeight.SemiBold, "Parergon曝光", "Inter", "Noto Sans SC");
        });
    }

    [Fact]
    public async Task Display_serif_font_resolves_to_source_serif_4_and_noto_serif_sc_without_pseudo_bold()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var fontSerif = GetFontResource("Font.DisplaySerif");
            AssertMixedRuns(fontSerif, FontWeight.SemiBold, "Parergon画廊", "Source Serif 4", "Noto Serif SC");
        });
    }

    [Fact]
    public async Task Rare_hanzi_outside_subset_falls_back_to_system_cjk_when_available()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var systemNames = FontManager.Current.SystemFonts.Select(static f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hasSystemCjk = systemNames.Overlaps(
            [
                "Microsoft YaHei UI",
                "Microsoft YaHei",
                "PingFang SC",
                "Noto Sans CJK SC",
                "Source Han Sans SC",
                "SimSun",
                "WenQuanYi Zen Hei",
                "WenQuanYi Micro Hei",
            ]);

            if (!hasSystemCjk)
            {
                return;
            }

            var fontUi = GetFontResource("Font.UI");
            using var layout = new TextLayout("碁裏衞", new Typeface(fontUi, FontStyle.Normal, FontWeight.Normal), 14, Brushes.Black);
            var runs = layout.TextLines.SelectMany(static l => l.TextRuns).OfType<ShapedTextRun>().ToList();
            Assert.NotEmpty(runs);
            foreach (var run in runs)
            {
                Assert.DoesNotContain(run.ShapedBuffer, static g => g.GlyphIndex == 0);
            }
        });
    }

    [Fact]
    public async Task Tabular_numbers_align_widths_across_numeric_controls()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            var unitField     = new UnitNumberField();
            var fontSizeField = new FontSizeEditor();
            var sliderEditor  = new SliderValueEditor();
            var colorField    = new ColorField();
            var exifValue     = new SelectableTextBlock { Classes = { "image-data-value" }, Text = "11111111" };

            var host = new Window
            {
                Width   = 600,
                Height  = 400,
                Content = new StackPanel { Children = { unitField, fontSizeField, sliderEditor, colorField, exifValue } },
            };
            host.ApplyStyling();
            host.ApplyTemplate();
            host.Measure(new Size(600, 400));
            host.Arrange(new Rect(0, 0, 600, 400));

            var unitInput       = unitField.GetVisualDescendants().OfType<TextBox>().First(tb => tb.Classes.Contains("composite-input-box"));
            var fontSizeInput   = fontSizeField.GetVisualDescendants().OfType<TextBox>().First(tb => tb.Classes.Contains("composite-input-box"));
            var sliderDisplay   = sliderEditor.GetVisualDescendants().OfType<TextBlock>().First(tb => tb.Classes.Contains("inspector-percentage-value"));
            var sliderInput     = sliderEditor.GetVisualDescendants().OfType<TextBox>().First(tb => tb.Classes.Contains("slider-value-input"));
            var colorHexInput   = colorField.GetVisualDescendants().OfType<TextBox>().First(tb => tb.Classes.Contains("gallery-color-hex"));

            AssertTabularAligned(unitInput, "UnitNumberField");
            AssertTabularAligned(fontSizeInput, "FontSizeEditor");
            AssertTabularAligned(sliderDisplay, "SliderValueEditor(display)");
            AssertTabularAligned(sliderInput, "SliderValueEditor(edit)");
            AssertTabularAligned(colorHexInput, "ColorField");
            AssertTabularAligned(exifValue, "SelectableTextBlock.image-data-value");
        });
    }

    [Fact]
    public async Task TopLevel_adaptive_rendering_and_child_non_shadowing_contract()
    {
        await AvaloniaTestRuntime.RunAsync(() =>
        {
            Assert.Equal(TextRenderingMode.SubpixelAntialias, UiRenderingOptions.ResolveTopLevelTextRenderingMode(true, ThemeVariant.Light, 1.0));
            Assert.Equal(TextRenderingMode.SubpixelAntialias, UiRenderingOptions.ResolveTopLevelTextRenderingMode(true, ThemeVariant.Light, 1.25));
            Assert.Equal(TextRenderingMode.Antialias, UiRenderingOptions.ResolveTopLevelTextRenderingMode(true, ThemeVariant.Light, 1.5));
            Assert.Equal(TextRenderingMode.Antialias, UiRenderingOptions.ResolveTopLevelTextRenderingMode(true, ThemeVariant.Dark, 1.0));
            Assert.Equal(TextRenderingMode.Antialias, UiRenderingOptions.ResolveTopLevelTextRenderingMode(false, ThemeVariant.Light, 1.0));

            var normalText  = new TextBlock { Text = "普通正文" };
            var button      = new Button { Content = "按钮" };
            var displayText = new TextBlock { Classes = { "display-title" }, Text = "Parergon" };
            var brandText   = new TextBlock { Classes = { "brand-title" }, Text = "Parergon" };
            var emptyText   = new TextBlock { Classes = { "preview-empty-title" }, Text = "从照片开始" };

            var window = new Window
            {
                RequestedThemeVariant = ThemeVariant.Light,
                Content = new StackPanel { Children = { normalText, button, displayText, brandText, emptyText } },
            };
            window.ApplyStyling();
            window.ApplyTemplate();

            var expectedLightMode = OperatingSystem.IsWindows() && window.RenderScaling <= 1.25
                ? TextRenderingMode.SubpixelAntialias
                : TextRenderingMode.Antialias;

            Assert.Equal(expectedLightMode, TextOptions.GetTextRenderingMode(window));
            Assert.Equal(TextHintingMode.Light, TextOptions.GetTextHintingMode(window));
            Assert.Equal(BaselinePixelAlignment.Aligned, TextOptions.GetBaselinePixelAlignment(window));
            Assert.Equal(EdgeMode.Antialias, RenderOptions.GetEdgeMode(window));

            Assert.Equal(TextRenderingMode.Unspecified, TextOptions.GetTextRenderingMode(normalText));
            Assert.Equal(TextRenderingMode.Unspecified, TextOptions.GetTextRenderingMode(button));

            foreach (var serifControl in new[] { displayText, brandText, emptyText })
            {
                Assert.Equal(TextRenderingMode.Antialias, TextOptions.GetTextRenderingMode(serifControl));
                Assert.Equal(TextHintingMode.Light, TextOptions.GetTextHintingMode(serifControl));
            }

            window.RequestedThemeVariant = ThemeVariant.Dark;
            Assert.Equal(TextRenderingMode.Antialias, TextOptions.GetTextRenderingMode(window));
        });
    }

    [Fact]
    public void Xaml_source_ratchet_guards_display_serif_whitelist_and_font_size_floor()
    {
        var repoRoot = FindRepositoryRoot();
        var appDir   = Path.Combine(repoRoot, "app");

        var elevenPxCounts  = new Dictionary<string, int>(StringComparer.Ordinal);
        var serifViewCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var violations      = new List<string>();

        foreach (var file in Directory.EnumerateFiles(appDir, "*.axaml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                foreach (Match match in FontSizeRegex.Matches(line))
                {
                    var val = match.Groups["val"].Value;
                    if (!double.TryParse(val, System.Globalization.CultureInfo.InvariantCulture, out var size))
                    {
                        continue;
                    }

                    if (size < 11d || val.Contains('.', StringComparison.Ordinal))
                    {
                        violations.Add($"Forbidden FontSize '{val}' at {rel}:{i + 1}");
                    }
                    else if (Math.Abs(size - 11d) < 0.001d)
                    {
                        elevenPxCounts[rel] = elevenPxCounts.GetValueOrDefault(rel) + 1;
                    }
                }

                if (rel.StartsWith("app/Views/", StringComparison.Ordinal))
                {
                    foreach (Match match in DisplaySerifUsageRegex.Matches(line))
                    {
                        serifViewCounts[rel] = serifViewCounts.GetValueOrDefault(rel) + 1;
                    }
                }
                else if (rel.StartsWith("app/Themes/", StringComparison.Ordinal)
                         && !string.Equals(rel, "app/Themes/Typography.axaml", StringComparison.Ordinal)
                         && DisplaySerifUsageRegex.IsMatch(line))
                {
                    violations.Add($"Unexpected display-serif theme reference at {rel}:{i + 1}: {line.Trim()}");
                }
            }
        }

        Assert.Empty(violations);
        Assert.Equal(AllowedElevenPxFiles, elevenPxCounts);
        Assert.Equal(AllowedViewDisplaySerifFiles, serifViewCounts);
    }

    private static FontFamily GetFontResource(string key)
    {
        var app = Application.Current ?? throw new InvalidOperationException("Application.Current is null.");
        Assert.True(app.TryFindResource(key, ThemeVariant.Dark, out var value) && value is FontFamily);
        return (FontFamily)value;
    }

    private static void AssertMixedRuns(
        FontFamily family,
        FontWeight weight,
        string text,
        string expectedLatinFamily,
        string expectedCjkFamily)
    {
        using var layout = new TextLayout(text, new Typeface(family, FontStyle.Normal, weight), 14, Brushes.Black);
        var runs = layout.TextLines.SelectMany(static l => l.TextRuns).OfType<ShapedTextRun>().ToList();
        Assert.Equal(2, runs.Count);

        var latinGt = runs[0].ShapedBuffer.GlyphTypeface;
        var cjkGt   = runs[1].ShapedBuffer.GlyphTypeface;

        Assert.Contains(expectedLatinFamily, latinGt.FamilyName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FontSimulations.None, latinGt.FontSimulations);

        Assert.Contains(expectedCjkFamily, cjkGt.FamilyName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(FontSimulations.None, cjkGt.FontSimulations);
    }

    private static void AssertTabularAligned(Control control, string label)
    {
        Assert.True(UiRenderingOptions.GetUseTabularNumbers(control), $"{label} must enable UseTabularNumbers.");
        var features = TextElement.GetFontFeatures(control);
        Assert.NotNull(features);
        Assert.Contains(features, static f => f.Tag == "tnum" && f.Value != 0);

        var fontFamily = TextElement.GetFontFamily(control);
        var fontSize   = TextElement.GetFontSize(control);
        var fontWeight = TextElement.GetFontWeight(control);
        var typeface   = new Typeface(fontFamily, FontStyle.Normal, fontWeight);

        using var narrow = new TextLayout("11111111", typeface, fontSize, Brushes.Black, fontFeatures: features);
        using var wide   = new TextLayout("88888888", typeface, fontSize, Brushes.Black, fontFeatures: features);
        Assert.True(
            Math.Abs(narrow.WidthIncludingTrailingWhitespace - wide.WidthIncludingTrailingWhitespace) < 0.001d,
            $"{label}: expected equal tabular widths for '11111111' ({narrow.WidthIncludingTrailingWhitespace}) and '88888888' ({wide.WidthIncludingTrailingWhitespace}).");
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Parergon.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Parergon repository root.");
    }
}
