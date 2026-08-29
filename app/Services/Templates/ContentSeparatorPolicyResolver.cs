using System.Text;
using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Resolves the InfoBar-level and Slot-level separator policy without folding
/// automatic separators into user LiteralText tokens.
/// </summary>
public static class ContentSeparatorPolicyResolver {
    public const int MaximumCustomSeparatorRunes = 16;

    public static string GetTemplateDefaultSeparator(InfoBar infoBar) {
        ArgumentNullException.ThrowIfNull(infoBar);

        var separators = EnumerateTextContents(infoBar)
            .Select(static content => content.Separator ?? string.Empty)
            .ToArray();
        return separators.FirstOrDefault() ?? " ";
    }

    public static bool HasTemplateSeparatorDifference(
        InfoBar infoBar,
        TextContent content) {
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(content);
        return !string.Equals(
            content.Separator ?? string.Empty,
            GetTemplateDefaultSeparator(infoBar),
            StringComparison.Ordinal);
    }

    public static string ResolveDefaultSeparator(
        InfoBar infoBar,
        InfoBarRuntimeOverride? runtimeOverride) {
        ArgumentNullException.ThrowIfNull(infoBar);

        return ResolveOverride(
            runtimeOverride?.DefaultSeparatorOverride,
            GetTemplateDefaultSeparator(infoBar));
    }

    public static string ResolveSlotSeparator(
        InfoBar infoBar,
        TextContent templateContent,
        InfoBarRuntimeOverride? infoBarOverride,
        SeparatorOverride? slotOverride) {
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(templateContent);

        var defaultSeparator = ResolveDefaultSeparator(infoBar, infoBarOverride);
        if (slotOverride is not null) {
            return ResolveOverride(slotOverride, defaultSeparator);
        }

        // Before a global override is written, preserve a template whose
        // individual slot differs from the chosen InfoBar baseline. Once the
        // user changes the InfoBar default, the reducer materializes these
        // differences as explicit slot overrides.
        if (!HasActiveDefaultOverride(infoBarOverride)
            && HasTemplateSeparatorDifference(infoBar, templateContent)) {
            return templateContent.Separator ?? string.Empty;
        }

        return defaultSeparator;
    }

    public static SeparatorOverride ResolveSlotPolicyForInspector(
        InfoBar infoBar,
        TextContent templateContent,
        InfoBarRuntimeOverride? infoBarOverride,
        SeparatorOverride? slotOverride) {
        ArgumentNullException.ThrowIfNull(infoBar);
        ArgumentNullException.ThrowIfNull(templateContent);

        if (slotOverride is not null) {
            return Clone(slotOverride);
        }

        if (!HasActiveDefaultOverride(infoBarOverride)
            && HasTemplateSeparatorDifference(infoBar, templateContent)) {
            return new SeparatorOverride(
                SeparatorOverrideMode.Explicit,
                templateContent.Separator ?? string.Empty);
        }

        return new SeparatorOverride(SeparatorOverrideMode.Inherit);
    }

    public static ContentMode ResolveContentMode(
        ContentMode? mode,
        TextContent? contentOverride,
        TextContent? templateContent = null) {
        if (mode is { } explicitMode) {
            return explicitMode;
        }

        var content = contentOverride ?? templateContent;
        return content?.Segments.Any(static segment => segment is LiteralText) == true
            ? ContentMode.Custom
            : ContentMode.Standard;
    }

    public static void ValidateOverride(
        SeparatorOverride separatorOverride,
        string propertyName = "separator") {
        ArgumentNullException.ThrowIfNull(separatorOverride);
        switch (separatorOverride.Mode) {
            case SeparatorOverrideMode.Inherit:
            case SeparatorOverrideMode.None:
                if (separatorOverride.Value is not null) {
                    throw new ArgumentException(
                        $"{propertyName} {separatorOverride.Mode} cannot carry a value.",
                        propertyName);
                }

                return;
            case SeparatorOverrideMode.Explicit:
                ValidateCustomSeparator(separatorOverride.Value, propertyName);
                return;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(separatorOverride.Mode),
                    separatorOverride.Mode,
                    $"Unknown {propertyName} override mode.");
        }
    }

    public static void ValidateCustomSeparator(
        string? value,
        string propertyName = "separator") {
        if (string.IsNullOrEmpty(value)) {
            throw new ArgumentException(
                $"Custom {propertyName} cannot be empty.",
                propertyName);
        }

        if (value.Contains('\r') || value.Contains('\n')) {
            throw new ArgumentException(
                $"Custom {propertyName} cannot contain CR or LF.",
                propertyName);
        }

        var runeCount = value.EnumerateRunes().Count();
        if (runeCount > MaximumCustomSeparatorRunes) {
            throw new ArgumentException(
                $"Custom {propertyName} cannot exceed {MaximumCustomSeparatorRunes} Unicode scalar values.",
                propertyName);
        }
    }

    public static SeparatorOverride Clone(SeparatorOverride separatorOverride) {
        ArgumentNullException.ThrowIfNull(separatorOverride);
        return new SeparatorOverride(separatorOverride.Mode, separatorOverride.Value);
    }

    private static string ResolveOverride(
        SeparatorOverride? separatorOverride,
        string inheritedValue) {
        return separatorOverride?.Mode switch {
            null or SeparatorOverrideMode.Inherit => inheritedValue,
            SeparatorOverrideMode.None => string.Empty,
            SeparatorOverrideMode.Explicit => separatorOverride.Value!,
            _ => throw new ArgumentOutOfRangeException(
                nameof(separatorOverride.Mode),
                separatorOverride.Mode,
                "Unknown separator override mode."),
        };
    }

    private static bool HasActiveDefaultOverride(
        InfoBarRuntimeOverride? infoBarOverride) {
        return infoBarOverride?.DefaultSeparatorOverride?.Mode is
            SeparatorOverrideMode.Explicit or SeparatorOverrideMode.None;
    }

    private static IEnumerable<TextContent> EnumerateTextContents(InfoBar infoBar) {
        foreach (var item in infoBar.Items) {
            switch (item) {
                case TextInfoBarItem text:
                    yield return text.Content;
                    break;
                case CombinationInfoBarItem combination:
                    foreach (var leaf in combination.Items.OfType<CombinationTextInfoBarItem>()) {
                        yield return leaf.Content;
                    }

                    break;
            }
        }
    }
}
