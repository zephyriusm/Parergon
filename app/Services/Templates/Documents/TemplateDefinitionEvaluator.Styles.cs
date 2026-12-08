using System.Collections.Immutable;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using TemplateModels = Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates.Documents;

public sealed partial class TemplateDefinitionEvaluator
{
    private sealed partial class Evaluation
    {
        private sealed record ResolvedStyle(
            string FamilyId,
            int Weight,
            FontSlant Slant,
            ImmutableArray<string> FallbackFamilyIds,
            DesignFontSize FontSize,
            double? LineHeightMultiplier,
            ForegroundSpec Foreground,
            TextAlignment Alignment);

        private static ResolvedStyle RootStyle(TextStyle root) => new(root.Font!.FamilyId!.Value!,
            root.Font.Weight!.Value,
            root.Font.Slant!.Value, root.Font.FallbackFamilyIds!.Value, root.FontSize!.Value!,
            root.LineHeight!.Value!.Multiplier, root.Foreground!.Value!, root.Alignment?.Value ?? TextAlignment.Left);

        private ResolvedStyle Cascade(ResolvedStyle parent, string? styleId, TextStyle? inline)
        {
            TextStyle? shared = styleId is null ? null : _styles[styleId];
            return new(
                Select(inline?.Font?.FamilyId, shared?.Font?.FamilyId, parent.FamilyId),
                Select(inline?.Font?.Weight, shared?.Font?.Weight, parent.Weight),
                Select(inline?.Font?.Slant, shared?.Font?.Slant, parent.Slant),
                Select(inline?.Font?.FallbackFamilyIds, shared?.Font?.FallbackFamilyIds, parent.FallbackFamilyIds),
                Select(inline?.FontSize, shared?.FontSize, parent.FontSize),
                Select(inline?.LineHeight, shared?.LineHeight,
                    new LineHeight { Multiplier = parent.LineHeightMultiplier }).Multiplier,
                Select(inline?.Foreground, shared?.Foreground, parent.Foreground),
                Select(inline?.Alignment, shared?.Alignment, parent.Alignment));
        }

        private static T Select<T>(StyleValue<T>? inline, StyleValue<T>? shared, T parent)
        {
            if (inline is not null)
            {
                return inline.Inherit ? parent : inline.Value!;
            }

            return shared is null || shared.Inherit ? parent : shared.Value!;
        }

        private ContainerTextPaint TextPaint(string text, ResolvedStyle style, string id, string infoBarId,
            string path, bool recordAutomatic = true)
        {
            var primary = Font(style.FamilyId, style.Weight, style.Slant, path + ".font");
            var fallbacks = style.FallbackFamilyIds.Select(family => Font(family, style.Weight, style.Slant,
                    path + ".font.fallbackFamilyIds[" + family + "]"))
                .Select(font => new NativeFontFace(font.Face.AbsolutePath, font.Face.FreeTypeFaceIndex,
                    font.SyntheticItalic, font.SyntheticBold)).ToArray();
            var size = new ContainerFontSize(style.FontSize.Value, ContainerFontSizeUnit.Du);
            _ = _output.ResolveFontSizeDu(size, path + ".fontSize");
            var foreground = recordAutomatic
                ? Foreground(style.Foreground, id, infoBarId)
                : style.Foreground is SolidForeground solidForeground
                    ? Color(solidForeground.Color)
                    : new TemplateModels.ArgbColor(255, 0, 0, 0);
            return new ContainerTextPaint(text, primary.Face.Id, size, foreground)
            {
                ResolvedFont = primary.Face,
                SyntheticBold = primary.SyntheticBold,
                SyntheticItalic = primary.SyntheticItalic,
                LineHeightMultiplier = style.LineHeightMultiplier,
                Alignment = style.Alignment,
                FontFallbacks = new NativeFontFallbacks(Array.AsReadOnly(fallbacks), Array.AsReadOnly(fallbacks)),
            };
        }

        /// <summary>
        /// The family's face for the weight tier and slant. A tier or slant the family lacks is met by its
        /// nearest face and synthetic styling; only a family with no usable face is an error.
        /// </summary>
        private FontFaceChoice Font(string familyId, int weight, FontSlant slant, string path) =>
            FontWeightTiers.Choose(FontWeightTiers.Family(_owner._fonts.Resources, familyId), weight,
                slant == FontSlant.Italic)
            ?? throw Failure(path, "No available registered font belongs to family '" + familyId + "'.");

        private TemplateModels.ArgbColor Foreground(ForegroundSpec source, string id, string infoBarId) =>
            ResolveForeground(source, id, infoBarId, _automatic);

        private TemplateModels.ArgbColor DecorationStroke(ForegroundSpec source, string id, string infoBarId) =>
            ResolveForeground(source, id, infoBarId, _automaticDecorations);

        private TemplateModels.ArgbColor ResolveForeground(ForegroundSpec source, string id, string infoBarId,
            Dictionary<string, TemplateAutomaticForeground> targets)
        {
            if (source is SolidForeground solid)
            {
                return Color(solid.Color);
            }

            var automatic = (AutoContrastForeground)source;
            targets[id] = new(automatic.Reference, infoBarId);
            // Actual color is selected only after final placement geometry and its content-free base exist.
            return new TemplateModels.ArgbColor(255, 0, 0, 0);
        }
    }
}
