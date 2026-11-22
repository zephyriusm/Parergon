using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>One choice of the separator picker: a glyph drawn between logos, or plain space.</summary>
public sealed class GallerySeparatorOption(string glyph, string label, SeparatorSpec value) : ViewModelBase
{
    private bool _isSelected;

    /// <summary>What the button shows; the space choice shows an open-box mark instead of nothing.</summary>
    public string Glyph
    {
        get;
    } = glyph;

    public string Label
    {
        get;
    } = label;

    internal SeparatorSpec Value
    {
        get;
    } = value;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    internal bool Matches(SeparatorSpec? spec) => (Value, spec) switch
    {
        (GlyphSeparator own, GlyphSeparator other) => own.Text == other.Text,
        (LineSeparator own, LineSeparator other) => own.Width <= 0 && other.Width <= 0,
        // No separator draws nothing between the items, as plain space does.
        (LineSeparator own, null) => own.Width <= 0,
        _ => false,
    };
}

/// <summary>
/// The stack separator as a row of fixed choices. Plain space is a zero-width line: the
/// layout keeps the stack gap between items and draws nothing in it.
/// </summary>
public sealed partial class GalleryFieldEditorViewModel
{
    private SeparatorSpec?                         _separator;
    private IReadOnlyList<GallerySeparatorOption>? _separatorOptions;

    public bool IsSeparatorPicker => Field.Rule.Property == "stack.separator";

    public IReadOnlyList<GallerySeparatorOption> SeparatorOptions => _separatorOptions ??= BuildSeparatorOptions();

    public GallerySeparatorOption? SelectedSeparator
    {
        get => SeparatorOptions.FirstOrDefault(option => option.Matches(CurrentSeparator));
        set
        {
            if (!IsEditable || value is null || ReferenceEquals(value, SelectedSeparator))
            {
                return;
            }

            _separator = value.Value;
            OnPropertyChanged(nameof(SelectedSeparator));
            Changed();
        }
    }

    private SeparatorSpec? CurrentSeparator => _separator ?? (_original as GalleryValue<SeparatorSpec>)?.Value;

    private GalleryOverrideValue SeparatorCandidate() =>
        _separator is null ? _original : new GalleryValue<SeparatorSpec>(_separator);

    private IReadOnlyList<GallerySeparatorOption> BuildSeparatorOptions()
    {
        if (!IsSeparatorPicker)
        {
            return [];
        }

        var options = new[]
        {
            new GallerySeparatorOption("|", Text("Gallery_SeparatorBar", "Vertical bar"),
                new GlyphSeparator { Text = "|" }),
            new GallerySeparatorOption("×", Text("Gallery_SeparatorCross", "Times"),
                new GlyphSeparator { Text = "×" }),
            new GallerySeparatorOption("␣", Text("Gallery_SeparatorSpace", "Space"),
                new LineSeparator
                {
                    Width      = 0,
                    Length     = new AbsoluteLength(0),
                    Foreground = new SolidForeground { Color = "#00000000" },
                }),
            new GallerySeparatorOption("·", Text("Gallery_SeparatorDot", "Middle dot"),
                new GlyphSeparator { Text = "·" }),
        };
        var current = CurrentSeparator;
        foreach (var option in options)
        {
            option.IsSelected = option.Matches(current);
        }

        return options;
    }

    private void SyncSeparatorSelection()
    {
        if (_separatorOptions is not { } options)
        {
            return;
        }

        var current = CurrentSeparator;
        foreach (var option in options)
        {
            option.IsSelected = option.Matches(current);
        }
    }

    private string SeparatorState() => _separator is null
        ? ""
        : JsonSerializer.Serialize(_separator, TemplateDocumentSerializer.Options);

    private void RestoreSeparatorState(string? state)
    {
        _separator = string.IsNullOrEmpty(state)
            ? null
            : JsonSerializer.Deserialize<SeparatorSpec>(state, TemplateDocumentSerializer.Options);
    }
}
