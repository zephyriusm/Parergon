using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryObjectCardViewModel
{
    private readonly ContainerOutputContext? _fontSizeOutputContext;
    private          AsyncRelayCommand?      _resetFontSizeCommand;

    /// <summary>The rows of a composite card that have a size of their own.</summary>
    private GalleryObjectCardViewModel[] SizedRows => [.. _rows.Where(row => row.FontSizeField is not null)];

    /// <summary>
    /// A composite card with no size of its own shows the size of its first row. Changing it scales every
    /// row by the same ratio, so the rows keep their relative sizes; each row's own size stays adjustable
    /// when the card is split.
    /// </summary>
    public bool SharesFontSize => FontSizeField is null && SizedRows.Length != 0;

    public bool HasFontSizeControl     => FontSizeField is not null || SharesFontSize;
    public bool HasWeightOrSizeControl => HasWeightControl || HasFontSizeControl;

    /// <summary>
    /// The unit the size box shows. Only the box changes with it: the field behind it always holds du,
    /// and points are converted for the photo in view.
    /// </summary>
    public FontSizeUnit FontSizeUnit
    {
        get;
        init;
    } = FontSizeDisplay.Unit;

    public string FontSizeUnitLabel => FontSizeDisplay.Label(FontSizeUnit);

    public bool CanEditFontSize => SharesFontSize
        ? SizedRows.All(row => row.CanEditFontSize)
        : FontSizeField?.IsEditable == true &&
          (FontSizeUnit == FontSizeUnit.Du || _fontSizeOutputContext?.OutputPpi is > 0);

    public string FontSizeHint => SharesFontSize
        ? Text("Gallery_SharedFontSizeHint", "Font size of the first item. The other items are scaled with it.")
        : Text("Gallery_FieldFontSize", "Font size");

    public string FontSizeText
    {
        get
        {
            if (SharesFontSize)
            {
                return SizedRows[0].FontSizeText;
            }

            if (FontSizeField is not { } editor)
            {
                return "";
            }

            var effective = EffectiveObject("text.fontSize") as DesignFontSize;
            if (FontSizeUnit == FontSizeUnit.Du)
            {
                return editor.GetFontSizeDuText(effective);
            }

            return _fontSizeOutputContext is { } context ? editor.GetFontSizePointsText(context, effective) : "";
        }
        set
        {
            if (SharesFontSize)
            {
                ScaleRows(value);
                return;
            }

            if (!CanEditFontSize || FontSizeField is not { } editor)
            {
                return;
            }

            if (FontSizeUnit == FontSizeUnit.Du)
            {
                editor.SetFontSizeDuText(value);
            }
            else if (_fontSizeOutputContext is { } context)
            {
                editor.SetFontSizePointsText(value, context);
            }
        }
    }

    /// <summary>Hands the size back to the template: this card's, or every row's on a composite card in one edit.</summary>
    public AsyncRelayCommand ResetFontSizeCommand => _resetFontSizeCommand ??= new AsyncRelayCommand(async () =>
    {
        if (!SharesFontSize)
        {
            if (FontSizeField is { } own)
            {
                await own.ResetCommand.ExecuteAsync(null);
            }

            return;
        }

        GalleryFieldEditorViewModel[] sizes =
            [.. SizedRows.Select(row => row.FontSizeField!).Where(editor => editor.IsEditable)];
        if (sizes.Length != 0 && _resetAppearance is not null)
        {
            await _resetAppearance(sizes);
        }
    });

    /// <summary>
    /// Gives the first row the typed size and the others the same ratio. The ratio stops where a row would
    /// leave the allowed sizes, so the rows never lose their proportions at a limit. In du every row is
    /// rounded to a whole number, so a proportion can shift by the rounding of one du.
    /// </summary>
    private void ScaleRows(string? text)
    {
        var rows = SizedRows;
        var unit = FontSizeUnit;
        if (!CanEditFontSize || !FontSizeDisplay.TryNormalize(unit, text, out var normalized)
                             || !TryPoints(normalized, out var target))
        {
            return;
        }

        var sizes = new double[rows.Length];
        for (var index = 0; index < rows.Length; index++)
        {
            if (!TryPoints(rows[index].FontSizeText, out sizes[index]))
            {
                return;
            }
        }

        var ratio = target / sizes[0];
        ratio = Math.Min(ratio, sizes.Min(size => FontSizeDisplay.Maximum(unit) / size));
        ratio = Math.Max(ratio, sizes.Max(size => FontSizeDisplay.Minimum(unit) / size));
        if (!double.IsFinite(ratio) || ratio <= 0)
        {
            return;
        }

        for (var index = 0; index < rows.Length; index++)
        {
            // The first row takes what was typed; the others are rounded as a typed size would be.
            var next = index == 0 && ratio == target / sizes[0]
                ? normalized
                : FontSizeDisplay.Format(unit, sizes[index] * ratio);
            if (next != rows[index].FontSizeText)
            {
                rows[index].FontSizeText = next;
            }
        }

        OnPropertyChanged(nameof(FontSizeText));
    }

    private static bool TryPoints(string? text, out double points) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out points) &&
        double.IsFinite(points) && points > 0;
}
