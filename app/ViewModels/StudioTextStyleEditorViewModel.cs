using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>
/// The text style of one text or container, as the values actually used: font, bold, italic, size,
/// colour, alignment and line height. A value the object does not set itself shows what it takes from
/// the template, the info bar, the containers around it or its shared style; nothing is shown as
/// “inherit”. Only the values the author changes are written to the object, and each can be handed
/// back to the level above with “Use the value from above”.
/// </summary>
public sealed class StudioTextStyleEditorViewModel : ViewModelBase {
    public const string InputPrefix = "studio.style.";
    internal const string FamilyField = "family", WeightField = "weight", ItalicField = "italic", SizeField = "size",
        ColorField = "color", AlignField = "align", LineHeightField = "lineHeight";

    private readonly Action<string, string, string> _setInput;
    private readonly ILocalizationService _localization;
    private readonly IReadOnlyList<FontResource> _faces;
    private readonly IReadOnlyList<StudioPropertyOption> _families;
    private DesignNode _source;
    private Resolved _parent;
    private TextStyle? _shared;
    /// <summary>What each value is when this object sets none of its own.</summary>
    private Fields _inherited;
    private Fields _original;
    private State _state;

    /// <summary>The values shown. Font size and line height are kept as typed.</summary>
    internal sealed record Fields(string Family, int Weight, bool Italic, string Size, string Color, string Align, string LineHeight);
    /// <summary>The values shown and the ones handed back to the level above.</summary>
    private sealed record State(Fields Shown, string[] Reset);

    /// <summary>A text style with every value filled in.</summary>
    internal sealed record Resolved(string Family, int Weight, FontSlant Slant, IReadOnlyList<string> Fallbacks, double Size,
        ForegroundSpec Foreground, TextAlignment Align, double? LineHeight);

    internal StudioTextStyleEditorViewModel(DesignNode source, Resolved parent, TextStyle? shared, IReadOnlyList<StudioPropertyOption> families,
        IReadOnlyList<FontResource> faces, Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs,
        ILocalizationService localization) {
        _source = source;
        _parent = parent;
        _shared = shared;
        _families = families;
        _faces = faces;
        _setInput = setInput;
        _localization = localization;
        _inherited = Show(Apply(parent, shared, null));
        _original = Show(Apply(parent, shared, source.TextStyle));
        _state = inputs is not null && inputs.TryGetValue(Key, out var buffered)
            ? JsonSerializer.Deserialize<State>(buffered) ?? new State(_original, []) : new State(_original, []);
        AlignOptions = [.. Enum.GetNames<TextAlignment>().Select(value => new StudioPropertyOption(value, Text("StudioEnum_TextAlignment_" + value, value)))];
        ToggleBoldCommand = new RelayCommand(() => { if (BoldWeight is { } weight) Set(Shown with { Weight = weight }, WeightField); }, () => BoldWeight is not null);
        ToggleItalicCommand = new RelayCommand(() => Set(Shown with { Italic = !Shown.Italic }, ItalicField), () => CanItalic);
        AlignLeftCommand = new RelayCommand(() => SetAlign(TextAlignment.Left));
        AlignCenterCommand = new RelayCommand(() => SetAlign(TextAlignment.Center));
        AlignRightCommand = new RelayCommand(() => SetAlign(TextAlignment.Right));
        ResetCommand = new RelayCommand<string?>(field => { if (field is not null) Reset(field); }, field => field is not null && CanReset(field));
    }

    private string Key => InputPrefix + _source.NodeId;
    private Fields Shown => _state.Shown;

    /// <summary>The installed families, and the one in use if it is not installed.</summary>
    public IReadOnlyList<StudioPropertyOption> FamilyOptions => _families.Any(option => option.Value == Shown.Family) || Shown.Family.Length == 0
        ? _families : [new StudioPropertyOption(Shown.Family, Shown.Family), .. _families];
    public IReadOnlyList<StudioPropertyOption> AlignOptions { get; }

    public StudioPropertyOption? Family {
        get => FamilyOptions.FirstOrDefault(option => option.Value == Shown.Family);
        set { if (value is not null && value.Value != Shown.Family) SetFamily(value.Value); }
    }
    public bool IsBold => Shown.Weight >= 600;
    public bool IsItalic => Shown.Italic;
    public RelayCommand ToggleBoldCommand { get; }
    public RelayCommand ToggleItalicCommand { get; }
    public string BoldHint => BoldWeight is not null ? Text("Gallery_TextBold", "Bold") : Text("Studio_StyleUnavailable", "This font has no such face.");
    public string ItalicHint => CanItalic ? Text("Gallery_TextItalic", "Italic") : Text("Studio_StyleUnavailable", "This font has no such face.");
    /// <summary>The weight in use as a number, for tests and tooltips.</summary>
    public int Weight => Shown.Weight;

    /// <summary>The size in du.</summary>
    public string FontSize { get => Shown.Size; set => Set(Shown with { Size = value?.Trim() ?? "" }, SizeField); }
    /// <summary>#AARRGGBB; empty while the colour is chosen automatically against the photo.</summary>
    public string Color { get => Shown.Color; set => Set(Shown with { Color = value?.Trim() ?? "" }, ColorField); }
    public string PickerColor { get => Shown.Color.Length == 0 ? "#FF000000" : Shown.Color; set => Color = value; }
    public bool IsColorAutomatic => Shown.Color.Length == 0;
    /// <summary>The colour as typed beside the swatch: no “#”, and no alpha while it is opaque. Empty while automatic.</summary>
    public string ColorHex {
        get {
            var hex = Shown.Color.TrimStart('#');
            return hex.Length == 8 && hex.StartsWith("FF", StringComparison.OrdinalIgnoreCase) ? hex[2..] : hex;
        }
    }

    /// <summary>Takes RGB, RRGGBB or AARRGGBB, with or without “#”; anything else is refused and nothing changes.</summary>
    public bool TrySetColorHex(string? text) {
        var hex = (text ?? "").Trim().TrimStart('#').ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(hex, "^([0-9A-F]{3}|[0-9A-F]{6}|[0-9A-F]{8})$")) return false;
        if (hex.Length == 3) hex = string.Concat(hex.Select(digit => new string(digit, 2)));
        Color = "#" + (hex.Length == 6 ? "FF" + hex : hex);
        return true;
    }

    public StudioPropertyOption? Align {
        get => AlignOptions.FirstOrDefault(option => option.Value == Shown.Align);
        set { if (value is not null) Set(Shown with { Align = value.Value }, AlignField); }
    }
    public bool IsAlignLeft => Shown.Align == nameof(TextAlignment.Left);
    public bool IsAlignCenter => Shown.Align == nameof(TextAlignment.Center);
    public bool IsAlignRight => Shown.Align == nameof(TextAlignment.Right);
    public RelayCommand AlignLeftCommand { get; }
    public RelayCommand AlignCenterCommand { get; }
    public RelayCommand AlignRightCommand { get; }

    /// <summary>A multiple of the font size; empty while the font's own spacing is used.</summary>
    public string LineHeight { get => Shown.LineHeight; set => Set(Shown with { LineHeight = value?.Trim() ?? "" }, LineHeightField); }

    /// <summary>Hands one value back to the level above: the object stops setting it.</summary>
    public RelayCommand<string?> ResetCommand { get; }
    public bool HasChanges => _state.Shown != _original || _state.Reset.Length > 0;

    internal bool CanReset(string field) => Declared(field) && !_state.Reset.Contains(field) || Value(Shown, field) != Value(_original, field);

    private void Reset(string field) {
        if (!CanReset(field)) return;
        var shown = With(Shown, field, Value(_inherited, field));
        var reset = Declared(field) ? _state.Reset.Append(field).Distinct().ToArray() : _state.Reset;
        Publish(new State(shown, reset));
    }

    private void SetAlign(TextAlignment align) => Set(Shown with { Align = align.ToString() }, AlignField);

    /// <summary>A new family keeps bold and italic where it has them; otherwise it takes its nearest face.</summary>
    private void SetFamily(string family) {
        var next = Shown with { Family = family };
        if (_faces.Count > 0 && !HasFace(family, next.Weight, next.Italic)) {
            var face = Faces(family).OrderBy(face => FontStyleSelector.IsItalic(face) != next.Italic)
                .ThenBy(face => Math.Abs(face.Weight - next.Weight)).FirstOrDefault();
            if (face is not null) next = next with { Weight = face.Weight, Italic = FontStyleSelector.IsItalic(face) };
        }
        Set(next, FamilyField, WeightField, ItalicField);
    }

    /// <summary>The weight bold switches to: the family's face nearest 700, or nearest 400 when turning bold off.</summary>
    private int? BoldWeight {
        get {
            var bold = !IsBold;
            if (_faces.Count == 0) return bold ? 700 : 400;
            return Faces(Shown.Family).Where(face => FontStyleSelector.IsItalic(face) == Shown.Italic && (face.Weight >= 600) == bold
                    && HasFace(Shown.Family, face.Weight, Shown.Italic))
                .OrderBy(face => Math.Abs(face.Weight - (bold ? 700 : 400))).Select(face => (int?)face.Weight).FirstOrDefault();
        }
    }
    private bool CanItalic => _faces.Count == 0 || HasFace(Shown.Family, Shown.Weight, !Shown.Italic);

    private IEnumerable<FontResource> Faces(string family) =>
        _faces.Where(face => face.IsAvailable && face.Id.StartsWith("font." + family + ".", StringComparison.Ordinal));
    /// <summary>The family has this face. Fallback families without it are left out when the style is written.</summary>
    private bool HasFace(string family, int weight, bool italic) =>
        Faces(family).Any(face => face.Weight == weight && FontStyleSelector.IsItalic(face) == italic);

    private void Set(Fields next, params string[] fields) {
        if (next == Shown) return;
        Publish(new State(next, [.. _state.Reset.Except(fields)]));
    }

    private void Publish(State next) {
        _state = next;
        NotifyAll();
        _setInput(Key, JsonSerializer.Serialize(_state), JsonSerializer.Serialize(new State(_original, [])));
    }

    private void NotifyAll() {
        foreach (var name in new[] { nameof(FamilyOptions), nameof(Family), nameof(IsBold), nameof(IsItalic), nameof(Weight), nameof(BoldHint),
            nameof(ItalicHint), nameof(FontSize), nameof(Color), nameof(ColorHex), nameof(PickerColor), nameof(IsColorAutomatic), nameof(Align), nameof(IsAlignLeft),
            nameof(IsAlignCenter), nameof(IsAlignRight), nameof(LineHeight) }) OnPropertyChanged(name);
        foreach (var command in new[] { ToggleBoldCommand, ToggleItalicCommand }) command.NotifyCanExecuteChanged();
        ResetCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The node with the changed values written to its own style; values handed back are removed.</summary>
    internal DesignNode BuildCandidate(DesignNode node) {
        if (!HasChanges) return node;
        bool Write(string field) => Value(Shown, field) != Value(_original, field) && !_state.Reset.Contains(field);
        bool Clear(string field) => _state.Reset.Contains(field);
        var style = node.TextStyle ?? new TextStyle();
        var font = style.Font ?? new FontRequest();
        if (Clear(FamilyField)) font = font with { FamilyId = null };
        else if (Write(FamilyField)) font = font with { FamilyId = StyleValue<string>.Explicit(Shown.Family) };
        if (Clear(WeightField)) font = font with { Weight = null };
        else if (Write(WeightField)) font = font with { Weight = StyleValue<int>.Explicit(Shown.Weight) };
        if (Clear(ItalicField)) font = font with { Slant = null };
        else if (Write(ItalicField)) font = font with { Slant = StyleValue<FontSlant>.Explicit(Shown.Italic ? FontSlant.Italic : FontSlant.Normal) };
        // Every fallback family must have the face too, or the text cannot be drawn. A fallback without it,
        // such as a math font that is only regular, is left out for this object, as the bundled templates do.
        if (_faces.Count > 0 && (Write(FamilyField) || Write(WeightField) || Write(ItalicField))) {
            var fallbacks = Apply(_parent, _shared, node.TextStyle).Fallbacks;
            var kept = fallbacks.Where(family => Faces(family).Any(face => face.Weight == Shown.Weight && FontStyleSelector.IsItalic(face) == Shown.Italic)).ToList();
            if (kept.Count != fallbacks.Count) font = font with { FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit([.. kept]) };
        }
        style = style with { Font = font.FamilyId is null && font.Weight is null && font.Slant is null && font.FallbackFamilyIds is null ? null : font };
        if (Clear(SizeField)) style = style with { FontSize = null };
        else if (Write(SizeField)) {
            if (!double.TryParse(Shown.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || !double.IsFinite(size) || size <= 0) {
                throw new StudioInputException("Studio_InvalidFontSize", "Enter a font size greater than zero.");
            }
            style = style with { FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = size }) };
        }
        if (Clear(ColorField)) style = style with { Foreground = null };
        else if (Write(ColorField)) {
            if (!System.Text.RegularExpressions.Regex.IsMatch(Shown.Color, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")) {
                throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB.");
            }
            // Templates store #AARRGGBB; a typed #RRGGBB is opaque.
            var color = Shown.Color.ToUpperInvariant();
            if (color.Length == 7) color = "#FF" + color[1..];
            style = style with { Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = color }) };
        }
        if (Clear(AlignField)) style = style with { Alignment = null };
        else if (Write(AlignField)) style = style with { Alignment = StyleValue<TextAlignment>.Explicit(Enum.Parse<TextAlignment>(Shown.Align)) };
        if (Clear(LineHeightField)) style = style with { LineHeight = null };
        else if (Write(LineHeightField)) {
            if (!double.TryParse(Shown.LineHeight, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier) || !double.IsFinite(multiplier) || multiplier <= 0) {
                throw new StudioInputException("Studio_InvalidLineHeight", "Enter a line height greater than zero.");
            }
            style = style with { LineHeight = StyleValue<LineHeight>.Explicit(new LineHeight { Multiplier = multiplier }) };
        }
        var empty = style.Font is null && style.FontSize is null && style.LineHeight is null && style.Foreground is null && style.Alignment is null;
        return node with { TextStyle = empty ? null : style };
    }

    /// <summary>Follows the published version of the same object, keeping this editor (and its controls) alive.</summary>
    internal bool TryRebase(DesignNode node, Resolved parent, TextStyle? shared) {
        if (node.NodeId != _source.NodeId) return false;
        _source = node;
        _parent = parent;
        _shared = shared;
        _inherited = Show(Apply(parent, shared, null));
        var published = Show(Apply(parent, shared, node.TextStyle));
        // A number typed as "24.0" stays as typed while it means the published value.
        var typed = Shown;
        _original = published with {
            Size = SameNumber(typed.Size, published.Size) ? typed.Size : published.Size,
            LineHeight = SameNumber(typed.LineHeight, published.LineHeight) ? typed.LineHeight : published.LineHeight,
        };
        _state = new State(_original, []);
        NotifyAll();
        return true;
    }

    /// <summary>Whether the object's own style mentions this value, so handing it back changes something.</summary>
    private bool Declared(string field) {
        var style = _source.TextStyle;
        return field switch {
            FamilyField => style?.Font?.FamilyId is not null,
            WeightField => style?.Font?.Weight is not null,
            ItalicField => style?.Font?.Slant is not null,
            SizeField => style?.FontSize is not null,
            ColorField => style?.Foreground is not null,
            AlignField => style?.Alignment is not null,
            LineHeightField => style?.LineHeight is not null,
            _ => false,
        };
    }

    private static string Value(Fields fields, string field) => field switch {
        FamilyField => fields.Family,
        WeightField => fields.Weight.ToString(CultureInfo.InvariantCulture),
        ItalicField => fields.Italic ? "true" : "false",
        SizeField => fields.Size,
        ColorField => fields.Color,
        AlignField => fields.Align,
        LineHeightField => fields.LineHeight,
        _ => "",
    };

    private static Fields With(Fields fields, string field, string value) => field switch {
        FamilyField => fields with { Family = value },
        WeightField => fields with { Weight = int.Parse(value, CultureInfo.InvariantCulture) },
        ItalicField => fields with { Italic = value == "true" },
        SizeField => fields with { Size = value },
        ColorField => fields with { Color = value },
        AlignField => fields with { Align = value },
        LineHeightField => fields with { LineHeight = value },
        _ => fields,
    };

    private static Fields Show(Resolved style) => new(style.Family, style.Weight, style.Slant == FontSlant.Italic,
        Number(style.Size), style.Foreground is SolidForeground solid ? solid.Color : "", style.Align.ToString(),
        style.LineHeight is { } multiplier ? Number(multiplier) : "");

    private static string Number(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    /// <summary>The template's default text style with every value filled in.</summary>
    internal static Resolved Root(TextStyle root) => new(root.Font?.FamilyId?.Value ?? "", root.Font?.Weight?.Value ?? 400,
        root.Font?.Slant?.Value ?? FontSlant.Normal, List(root.Font?.FallbackFamilyIds?.Value),
        root.FontSize?.Value?.Value ?? 12, root.Foreground?.Value ?? new SolidForeground { Color = "#FF000000" },
        root.Alignment?.Value ?? TextAlignment.Left, root.LineHeight?.Value?.Multiplier);

    /// <summary>One level of the cascade, as the renderer applies it: the object's own value, else its shared style's, else the parent's.</summary>
    internal static Resolved Apply(Resolved parent, TextStyle? shared, TextStyle? inline) => new(
        Pick(inline?.Font?.FamilyId, shared?.Font?.FamilyId, parent.Family),
        Pick(inline?.Font?.Weight, shared?.Font?.Weight, parent.Weight),
        Pick(inline?.Font?.Slant, shared?.Font?.Slant, parent.Slant),
        List(Pick(inline?.Font?.FallbackFamilyIds, shared?.Font?.FallbackFamilyIds, parent.Fallbacks.ToImmutableArray())),
        Pick(inline?.FontSize, shared?.FontSize, new DesignFontSize { Value = parent.Size }).Value,
        Pick(inline?.Foreground, shared?.Foreground, parent.Foreground),
        Pick(inline?.Alignment, shared?.Alignment, parent.Align),
        Pick(inline?.LineHeight, shared?.LineHeight, new LineHeight { Multiplier = parent.LineHeight }).Multiplier);

    private static IReadOnlyList<string> List(ImmutableArray<string>? families) => families is { IsDefault: false } list ? [.. list] : [];

    private static T Pick<T>(StyleValue<T>? inline, StyleValue<T>? shared, T parent) {
        if (inline is not null) return inline.Inherit ? parent : inline.Value!;
        return shared is null || shared.Inherit ? parent : shared.Value!;
    }

    /// <summary>
    /// What an object in an info bar receives from above: the template's style, the bar's and every container
    /// around it, in order. The object's own shared style is returned apart, since it sits between the two.
    /// </summary>
    internal static (Resolved Parent, TextStyle? Shared) Context(TemplateDefinition definition, InfoBar bar, string nodeId) {
        TextStyle? Shared(string? id) => id is null ? null : definition.TextStyles.FirstOrDefault(style => style.StyleId == id);
        var style = Apply(Root(definition.RootTextStyle), Shared(bar.StyleId), bar.TextStyle);
        var path = PathTo(bar.Root, nodeId) ?? [bar.Root];
        foreach (var node in path.Take(path.Count - 1)) style = Apply(style, Shared(node.StyleId), node.TextStyle);
        return (style, Shared(path[^1].StyleId));
    }

    private static List<DesignNode>? PathTo(DesignNode node, string nodeId) {
        if (node.NodeId == nodeId) return [node];
        if (node is ContainerNode container) foreach (var child in container.Children) {
            if (PathTo(child.Node, nodeId) is { } path) { path.Insert(0, node); return path; }
        }
        return null;
    }

    private static bool SameNumber(string typed, string published) =>
        double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
        && double.TryParse(published, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && a == b;

    private string Text(string key, string fallback) => _localization.Get(key, fallback);
}
