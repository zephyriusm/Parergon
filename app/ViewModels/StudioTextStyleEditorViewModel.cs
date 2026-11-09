using System.Globalization;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// The design tab's text style for one object, as plain fields: font, weight, italic, size, colour,
/// alignment and line height. An empty field means “not set here” and inherits from the container,
/// the shared style or the template. Only fields the author changed are written back, so editors
/// in “Advanced” keep their own changes.
/// </summary>
public sealed class StudioTextStyleEditorViewModel : ViewModelBase {
    public const string InputPrefix = "studio.style.";
    private readonly Action<string, string, string> _setInput;
    private readonly ILocalizationService _localization;
    private DesignNode _source;
    private Fields _original;
    private Fields _current;

    private sealed record Fields(string Family, string Weight, string Slant, string Size, string Unit, string Color, string Align, string LineHeight);

    internal StudioTextStyleEditorViewModel(DesignNode source, IReadOnlyList<StudioPropertyOption> families,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs, ILocalizationService localization) {
        _source = source;
        _setInput = setInput;
        _localization = localization;
        _original = Read(source.TextStyle);
        _current = inputs is not null && inputs.TryGetValue(Key, out var buffered)
            ? JsonSerializer.Deserialize<Fields>(buffered) ?? _original : _original;
        var inherit = new StudioPropertyOption("", Text("Studio_StyleInherit", "Inherit"));
        FamilyOptions = [inherit, .. families];
        WeightOptions = [inherit, .. new[] { 100, 200, 300, 400, 500, 600, 700, 800, 900 }
            .Select(weight => new StudioPropertyOption(weight.ToString(CultureInfo.InvariantCulture),
                weight.ToString(CultureInfo.InvariantCulture) + " " + Text("Studio_Weight" + weight, ""))) ];
        SlantOptions = [inherit, new(nameof(FontSlant.Normal), Text("StudioEnum_FontSlant_Normal", "Upright")),
            new(nameof(FontSlant.Italic), Text("StudioEnum_FontSlant_Italic", "Italic"))];
        UnitOptions = [new("Du", "du"), new("Pt", "pt")];
        AlignOptions = [inherit, .. Enum.GetNames<TextAlignment>().Select(value => new StudioPropertyOption(value,
            Text("StudioEnum_TextAlignment_" + value, value)))];
    }

    private string Key => InputPrefix + _source.NodeId;
    public IReadOnlyList<StudioPropertyOption> FamilyOptions { get; }
    public IReadOnlyList<StudioPropertyOption> WeightOptions { get; }
    public IReadOnlyList<StudioPropertyOption> SlantOptions { get; }
    public IReadOnlyList<StudioPropertyOption> UnitOptions { get; }
    public IReadOnlyList<StudioPropertyOption> AlignOptions { get; }

    public StudioPropertyOption? Family {
        get => Option(FamilyOptions, _current.Family);
        set { if (value is not null) Set(_current with { Family = value.Value }, nameof(Family)); }
    }
    public StudioPropertyOption? Weight {
        get => Option(WeightOptions, _current.Weight);
        set { if (value is not null) Set(_current with { Weight = value.Value }, nameof(Weight)); }
    }
    public StudioPropertyOption? Slant {
        get => Option(SlantOptions, _current.Slant);
        set { if (value is not null) Set(_current with { Slant = value.Value }, nameof(Slant)); }
    }
    /// <summary>Empty inherits the size.</summary>
    public string FontSize { get => _current.Size; set => Set(_current with { Size = value?.Trim() ?? "" }, nameof(FontSize)); }
    public StudioPropertyOption? FontSizeUnit {
        get => Option(UnitOptions, _current.Unit);
        set { if (value is not null) Set(_current with { Unit = value.Value }, nameof(FontSizeUnit)); }
    }
    /// <summary>A #RRGGBB or #AARRGGBB colour; empty inherits it.</summary>
    public string Color { get => _current.Color; set => Set(_current with { Color = value?.Trim() ?? "" }, nameof(Color), nameof(PickerColor)); }
    /// <summary>The swatch shows black while the colour is inherited.</summary>
    public string PickerColor { get => _current.Color.Length == 0 ? "#FF000000" : _current.Color; set => Color = value; }
    public StudioPropertyOption? Align {
        get => Option(AlignOptions, _current.Align);
        set { if (value is not null) Set(_current with { Align = value.Value }, nameof(Align)); }
    }
    /// <summary>A multiple of the font size; empty inherits it.</summary>
    public string LineHeight { get => _current.LineHeight; set => Set(_current with { LineHeight = value?.Trim() ?? "" }, nameof(LineHeight)); }
    public bool HasChanges => _current != _original;

    private static StudioPropertyOption? Option(IReadOnlyList<StudioPropertyOption> options, string value) =>
        options.FirstOrDefault(option => option.Value == value) ?? options.FirstOrDefault();

    private void Set(Fields next, params string[] names) {
        if (next == _current) return;
        _current = next;
        foreach (var name in names) OnPropertyChanged(name);
        _setInput(Key, JsonSerializer.Serialize(_current), JsonSerializer.Serialize(_original));
    }

    private static Fields Read(TextStyle? style) {
        static string Explicit<T>(StyleValue<T>? value, Func<T, string> text) => value is { Inherit: false, Value: { } payload } ? text(payload) : "";
        return new(
            Explicit(style?.Font?.FamilyId, value => value),
            Explicit(style?.Font?.Weight, value => value.ToString(CultureInfo.InvariantCulture)),
            Explicit(style?.Font?.Slant, value => value.ToString()),
            Explicit(style?.FontSize, value => value.Value.ToString("G", CultureInfo.InvariantCulture)),
            style?.FontSize?.Value?.Unit.ToString() ?? nameof(Models.Templates.Documents.FontSizeUnit.Du),
            Explicit(style?.Foreground, value => value is SolidForeground solid ? solid.Color : ""),
            Explicit(style?.Alignment, value => value.ToString()),
            Explicit(style?.LineHeight, value => value.Multiplier?.ToString("G", CultureInfo.InvariantCulture) ?? ""));
    }

    /// <summary>The node with the changed fields written to its text style; untouched fields stay as published.</summary>
    internal DesignNode BuildCandidate(DesignNode node) {
        if (!HasChanges) return node;
        var style = node.TextStyle ?? new TextStyle();
        var font = style.Font ?? new FontRequest();
        if (_current.Family != _original.Family) font = font with { FamilyId = _current.Family.Length == 0 ? null : StyleValue<string>.Explicit(_current.Family) };
        if (_current.Weight != _original.Weight) font = font with { Weight = _current.Weight.Length == 0 ? null : StyleValue<int>.Explicit(int.Parse(_current.Weight, CultureInfo.InvariantCulture)) };
        if (_current.Slant != _original.Slant) font = font with { Slant = _current.Slant.Length == 0 ? null : StyleValue<FontSlant>.Explicit(Enum.Parse<FontSlant>(_current.Slant)) };
        style = style with { Font = font.FamilyId is null && font.Weight is null && font.Slant is null && font.FallbackFamilyIds is null ? null : font };
        if (_current.Size != _original.Size || _current.Unit != _original.Unit) {
            if (_current.Size.Length == 0) style = style with { FontSize = null };
            else if (!double.TryParse(_current.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || !double.IsFinite(size) || size <= 0) {
                throw new StudioInputException("Studio_InvalidFontSize", "Enter a font size greater than zero, or leave it empty to inherit.");
            } else style = style with { FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize {
                Value = size, Unit = Enum.Parse<Models.Templates.Documents.FontSizeUnit>(_current.Unit) }) };
        }
        if (_current.Color != _original.Color) {
            if (_current.Color.Length == 0) style = style with { Foreground = null };
            else if (!System.Text.RegularExpressions.Regex.IsMatch(_current.Color, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")) {
                throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB, or leave it empty to inherit.");
            } else {
                // Templates store #AARRGGBB; a typed #RRGGBB is opaque.
                var color = _current.Color.ToUpperInvariant();
                if (color.Length == 7) color = "#FF" + color[1..];
                style = style with { Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = color }) };
            }
        }
        if (_current.Align != _original.Align) style = style with {
            Alignment = _current.Align.Length == 0 ? null : StyleValue<TextAlignment>.Explicit(Enum.Parse<TextAlignment>(_current.Align)) };
        if (_current.LineHeight != _original.LineHeight) {
            if (_current.LineHeight.Length == 0) style = style with { LineHeight = null };
            else if (!double.TryParse(_current.LineHeight, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier) || !double.IsFinite(multiplier) || multiplier <= 0) {
                throw new StudioInputException("Studio_InvalidLineHeight", "Enter a line height greater than zero, or leave it empty to inherit.");
            } else style = style with { LineHeight = StyleValue<LineHeight>.Explicit(new LineHeight { Multiplier = multiplier }) };
        }
        var empty = style.Font is null && style.FontSize is null && style.LineHeight is null && style.Foreground is null && style.Alignment is null;
        return node with { TextStyle = empty && node.TextStyle is null ? null : style };
    }

    /// <summary>Follows the published version of the same object, keeping this editor (and its controls) alive.</summary>
    internal bool TryRebase(DesignNode node) {
        if (node.NodeId != _source.NodeId) return false;
        _source = node;
        var published = Read(node.TextStyle);
        // A number typed as "24.0" stays as typed while it means the published value.
        var typed = _current;
        _current = published with {
            Size = SameNumber(typed.Size, published.Size) ? typed.Size : published.Size,
            LineHeight = SameNumber(typed.LineHeight, published.LineHeight) ? typed.LineHeight : published.LineHeight,
        };
        _original = _current;
        foreach (var name in new[] { nameof(Family), nameof(Weight), nameof(Slant), nameof(FontSize), nameof(FontSizeUnit),
            nameof(Color), nameof(PickerColor), nameof(Align), nameof(LineHeight) }) OnPropertyChanged(name);
        return true;
    }

    private static bool SameNumber(string typed, string published) =>
        double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
        && double.TryParse(published, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && a == b;

    private string Text(string key, string fallback) => _localization.Get(key, fallback);
}
