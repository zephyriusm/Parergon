using System.Globalization;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryFieldEditorViewModel
{
    /// <summary>The points text as typed, with the du value and photo context it was converted for.</summary>
    internal sealed record PointSizeInput(string Text, string BackendText, string Mode, double PixelsPerDu, double Ppi);

    private PointSizeInput? _pointSizeInput;
    private bool            _settingPointSize;

    /// <summary>The size in points for this photo. The stored value is always du.</summary>
    internal string GetFontSizePointsText(ContainerOutputContext context, DesignFontSize? effective)
    {
        if (_pointSizeInput is { } input && (_settingPointSize || input.BackendText == FontSizeText
                && input.Mode == SelectedMode.Value
                && input.PixelsPerDu == context.PixelsPerDu && input.Ppi == context.OutputPpi))
        {
            return GalleryFontSizeInputPolicy.TryNormalize(input.Text, out var normalized) ? normalized : input.Text;
        }

        var size = effective;
        if (IsExplicitFontSize)
        {
            if (!double.TryParse(FontSizeText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number) || number <= 0)
            {
                return FontSizeText;
            }

            size = new DesignFontSize { Value = number };
        }

        if (size is null)
        {
            return "";
        }

        try
        {
            return GalleryFontSizeInputPolicy.Format(GalleryFontSizeConverter.ToPoints(size, context));
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    /// <summary>The size in du, as stored. An explicit size shows as it is held; anything else shows the size in effect.</summary>
    internal string GetFontSizeDuText(DesignFontSize? effective)
    {
        if (IsExplicitFontSize)
        {
            return double.TryParse(FontSizeText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                   double.IsFinite(number) && number > 0
                ? DuFontSizeInputPolicy.Display(number)
                : FontSizeText;
        }

        return effective is null ? "" : DuFontSizeInputPolicy.Display(effective.Value);
    }

    /// <summary>Takes a size typed in du: a whole number, kept as the field's own value.</summary>
    internal void SetFontSizeDuText(string text)
    {
        if (!IsFontSize || !IsEditable)
        {
            return;
        }

        if (DuFontSizeInputPolicy.TryNormalize(text, out var normalized))
        {
            text = normalized;
        }

        _pointSizeInput = null;
        FontSizeText    = text ?? "";
        SelectedMode    = ModeOptions.First(option => option.Value == "explicit");
    }

    /// <summary>Takes points typed for this photo and keeps the equivalent du value as the field's value.</summary>
    internal void SetFontSizePointsText(string text, ContainerOutputContext context)
    {
        if (!IsFontSize || !IsEditable || context.OutputPpi is not { } ppi)
        {
            return;
        }

        text ??= "";
        if (GalleryFontSizeInputPolicy.TryNormalize(text, out var normalizedText))
        {
            text = normalizedText;
        }

        var backend = text;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var points) &&
            double.IsFinite(points) && points > 0)
        {
            try
            {
                backend = GalleryFontSizeConverter.FromPoints(points, context)
                    .ToString("G17", CultureInfo.InvariantCulture);
            }
            catch (ArgumentException)
            {
                backend = "NaN";
            }
        }

        _pointSizeInput   = new(text, backend, "explicit", context.PixelsPerDu, ppi);
        _settingPointSize = true;
        try
        {
            FontSizeText = backend;
            SelectedMode = ModeOptions.First(option => option.Value == "explicit");
        }
        finally
        {
            _settingPointSize = false;
        }
    }
}
