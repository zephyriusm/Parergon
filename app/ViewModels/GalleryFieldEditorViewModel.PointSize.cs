using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryFieldEditorViewModel {
    internal sealed record PointSizeInput(string Text, string BackendText, string Mode, string Unit, double PixelsPerDu, double Ppi);
    private PointSizeInput? _pointSizeInput;
    private bool _settingPointSize;

    internal string GetFontSizePointsText(ContainerOutputContext context, DesignFontSize? effective) {
        if (_pointSizeInput is { } input && (_settingPointSize || input.BackendText == FontSizeText
            && input.Mode == SelectedMode.Value && input.Unit == SelectedFontUnit.Value
            && input.PixelsPerDu == context.PixelsPerDu && input.Ppi == context.OutputPpi)) {
            return GalleryFontSizeInputPolicy.TryNormalize(input.Text, out var normalized) ? normalized : input.Text;
        }
        var size = effective;
        if (IsExplicitFontSize) {
            if (!double.TryParse(FontSizeText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number) || number <= 0) return FontSizeText;
            size = new DesignFontSize { Value = number, Unit = SelectedFontUnit.Value == "pt" ? FontSizeUnit.Pt : FontSizeUnit.Du };
        }
        if (size is null) return "";
        try { return GalleryFontSizeInputPolicy.Format(GalleryFontSizeConverter.ToPoints(size, context)); }
        catch (ArgumentException) { return ""; }
    }

    internal void SetFontSizePointsText(string text, ContainerOutputContext context) {
        if (!IsFontSize || !IsEditable || context.OutputPpi is not { } ppi) return;
        text ??= "";
        if (GalleryFontSizeInputPolicy.TryNormalize(text, out var normalizedText)) text = normalizedText;
        var unit = Field.Rule.AllowedUnits.IsDefaultOrEmpty || Field.Rule.AllowedUnits.Contains(FontSizeUnit.Du) ? FontSizeUnit.Du : FontSizeUnit.Pt;
        var allowedSizes = ReadAllowedFontSizes().ToArray();
        var hasDuValues = allowedSizes.Any(size => size.Unit == FontSizeUnit.Du);
        var hasPtValues = allowedSizes.Any(size => size.Unit == FontSizeUnit.Pt);
        if (hasPtValues && !hasDuValues && (Field.Rule.AllowedUnits.IsDefaultOrEmpty || Field.Rule.AllowedUnits.Contains(FontSizeUnit.Pt))) unit = FontSizeUnit.Pt;
        var backend = text;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var points) && double.IsFinite(points) && points > 0) {
            try {
                var allowed = allowedSizes.Where(size => MatchesPoints(size, points, context))
                    .OrderBy(size => size.Unit == FontSizeUnit.Du ? 0 : 1).FirstOrDefault();
                double magnitude;
                if (allowed is not null) {
                    unit = allowed.Unit;
                    magnitude = allowed.Value;
                } else {
                    magnitude = GalleryFontSizeConverter.FromPoints(points, unit, context);
                    var range = unit == FontSizeUnit.Du ? Field.Rule.Ranges?.Du : Field.Rule.Ranges?.Pt;
                    if (range?.Min is { } min && MatchesPoints(new() { Value = min, Unit = unit }, points, context)) magnitude = min;
                    else if (range?.Max is { } max && MatchesPoints(new() { Value = max, Unit = unit }, points, context)) magnitude = max;
                }
                backend = magnitude.ToString("G17", CultureInfo.InvariantCulture);
            }
            catch (ArgumentException) { backend = "NaN"; }
        }
        _pointSizeInput = new(text, backend, "explicit", unit == FontSizeUnit.Du ? "du" : "pt", context.PixelsPerDu, ppi);
        _settingPointSize = true;
        try {
            SelectedFontUnit = FontUnitOptions.First(option => option.Value == _pointSizeInput.Unit);
            FontSizeText = backend;
            SelectedMode = ModeOptions.First(option => option.Value == "explicit");
        } finally { _settingPointSize = false; }
    }

    private IEnumerable<DesignFontSize> ReadAllowedFontSizes() {
        if (Field.Rule.AllowedValues.IsDefaultOrEmpty) yield break;
        foreach (var value in Field.Rule.AllowedValues) {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("value", out var magnitude)
                || magnitude.ValueKind != JsonValueKind.Number || !magnitude.TryGetDouble(out var number)
                || !double.IsFinite(number) || number <= 0 || !value.TryGetProperty("unit", out var unitElement)
                || unitElement.ValueKind != JsonValueKind.String || unitElement.GetString() is not ("du" or "pt")) continue;
            var unit = unitElement.GetString() == "du" ? FontSizeUnit.Du : FontSizeUnit.Pt;
            if (!Field.Rule.AllowedUnits.IsDefaultOrEmpty && !Field.Rule.AllowedUnits.Contains(unit)) continue;
            yield return new() { Value = number, Unit = unit };
        }
    }

    private static bool MatchesPoints(DesignFontSize size, double points, ContainerOutputContext context) {
        double converted;
        try { converted = GalleryFontSizeConverter.ToPoints(size, context); }
        catch (ArgumentException) { return false; }
        if (converted < GalleryFontSizeInputPolicy.Minimum - 1 || converted > GalleryFontSizeInputPolicy.Maximum + 1) return false;
        var number = decimal.Parse(converted.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
        var rounded = decimal.Round(number, 1, MidpointRounding.AwayFromZero);
        return rounded >= (decimal)GalleryFontSizeInputPolicy.Minimum && rounded <= (decimal)GalleryFontSizeInputPolicy.Maximum && (double)rounded == points;
    }
}
