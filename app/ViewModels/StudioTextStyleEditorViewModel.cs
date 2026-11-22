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
/// The text style of one text or container, as the values actually used: font, weight, italic, size,
/// colour, alignment and line height. A value the object does not set itself shows what it takes from
/// the template, the info bar, the containers around it or its shared style; nothing is shown as
/// “inherit”. Only the values the author changes are written to the object, and each can be handed
/// back to the level above with “Use the value from above”.
/// </summary>
public sealed class StudioTextStyleEditorViewModel : ViewModelBase
{
    public const string InputPrefix = "studio.style.";

    internal const string FamilyField = "family",
        WeightField                   = "weight",
        ItalicField                   = "italic",
        SizeField                     = "size",
        ColorField                    = "color",
        AlignField                    = "align",
        LineHeightField               = "lineHeight";

    private readonly Action<string, string, string>      _setInput;
    private readonly ILocalizationService                _localization;
    private readonly IReadOnlyList<FontResource>         _faces;
    private readonly IReadOnlyList<StudioPropertyOption> _families;
    private          DesignNode                          _source;
    private          Resolved                            _parent;
    private          TextStyle?                          _shared;

    /// <summary>What each value is when this object sets none of its own.</summary>
    private Fields _inherited;

    private Fields _original;
    private State  _state;
    private bool   _alignmentRoom;

    /// <summary>The values shown. Font size and line height are kept as typed.</summary>
    internal sealed record Fields(
        string Family,
        int Weight,
        bool Italic,
        string Size,
        string Color,
        string Align,
        string LineHeight);

    /// <summary>The values shown and the ones handed back to the level above.</summary>
    private sealed record State(Fields Shown, string[] Reset);

    /// <summary>A text style with every value filled in.</summary>
    internal sealed record Resolved(
        string Family,
        int Weight,
        FontSlant Slant,
        IReadOnlyList<string> Fallbacks,
        double Size,
        ForegroundSpec Foreground,
        TextAlignment Align,
        double? LineHeight);

    internal StudioTextStyleEditorViewModel(DesignNode source, Resolved parent, TextStyle? shared,
        IReadOnlyList<StudioPropertyOption> families,
        IReadOnlyList<FontResource> faces, Action<string, string, string> setInput,
        IReadOnlyDictionary<string, string>? inputs,
        ILocalizationService localization, bool alignmentRoom = true)
    {
        _alignmentRoom = alignmentRoom;
        _source        = source;
        _parent        = parent;
        _shared        = shared;
        _families      = families;
        _faces         = faces;
        _setInput      = setInput;
        _localization  = localization;
        _inherited     = Show(Apply(parent, shared, null));
        _original      = Show(Apply(parent, shared, source.TextStyle));
        _state = inputs is not null && inputs.TryGetValue(Key, out var buffered)
            ? JsonSerializer.Deserialize<State>(buffered) ?? new State(_original, [])
            : new State(_original, []);
        AlignOptions =
        [
            .. Enum.GetNames<TextAlignment>().Select(value =>
                new StudioPropertyOption(value, Text("StudioEnum_TextAlignment_" + value, value)))
        ];
        ToggleItalicCommand = new RelayCommand(() => Set(Shown with { Italic = !Shown.Italic }, ItalicField));
        AlignLeftCommand    = new RelayCommand(() => SetAlign(TextAlignment.Left));
        AlignCenterCommand  = new RelayCommand(() => SetAlign(TextAlignment.Center));
        AlignRightCommand   = new RelayCommand(() => SetAlign(TextAlignment.Right));
        ResetCommand = new RelayCommand<string?>(field =>
        {
            if (field is not null)
            {
                Reset(field);
            }
        }, field => field is not null && CanReset(field));
    }

    private string Key   => InputPrefix + _source.NodeId;
    private Fields Shown => _state.Shown;

    /// <summary>The installed families, and the one in use if it is not installed.</summary>
    public IReadOnlyList<StudioPropertyOption> FamilyOptions =>
        _families.Any(option => option.Value == Shown.Family) || Shown.Family.Length == 0
            ? _families
            : [new StudioPropertyOption(Shown.Family, Shown.Family), .. _families];

    public IReadOnlyList<StudioPropertyOption> AlignOptions
    {
        get;
    }

    public StudioPropertyOption? Family
    {
        get => FamilyOptions.FirstOrDefault(option => option.Value == Shown.Family);
        set
        {
            if (value is not null && value.Value != Shown.Family)
            {
                SetFamily(value.Value);
            }
        }
    }

    /// <summary>
    /// The weights the font in use can show: each tier it has a face for, and a synthesized bold when it has
    /// no heavy face. Every tier is listed while the registered faces are not known.
    /// </summary>
    public IReadOnlyList<StudioPropertyOption> WeightOptions
    {
        get
        {
            var options = _faces.Count == 0 ? [] : FontWeightTiers.Options(Faces(Shown.Family));
            if (options.Count == 0)
            {
                options = [.. FontWeightTiers.All.Select(tier => new FontWeightOption(tier, false))];
            }

            StudioPropertyOption[] next =
            [
                .. options.Select(option =>
                    new StudioPropertyOption(FontWeightTiers.Name(option.Tier), WeightLabel(option)))
            ];
            // The same list is handed out while its content is unchanged, so the control keeps its items.
            return _weightOptions is { } current && current.SequenceEqual(next) ? current : _weightOptions = next;
        }
    }

    private StudioPropertyOption[]? _weightOptions;

    /// <summary>
    /// The weight drawn. A weight the font lacks shows as the one that stands in for it, while the object
    /// keeps what was asked for and gets it back with a font that has it.
    /// </summary>
    public StudioPropertyOption? Weight
    {
        get
        {
            var name    = FontWeightTiers.Name(ShownTier);
            var options = WeightOptions;
            return options.FirstOrDefault(option => option.Value == name) ?? options.FirstOrDefault();
        }
        set
        {
            if (value is null || !FontWeightTiers.TryParse(value.Value, out var tier) || tier == ShownTier)
            {
                return;
            }

            Set(Shown with { Weight = FontWeightTiers.Weight(tier) }, WeightField);
        }
    }

    /// <summary>The weight asked for, as stored: 300, 400, 600 or 700 once it is set here.</summary>
    public int WeightValue => Shown.Weight;

    /// <summary>Bold is drawn by thickening the regular face, because the font has no heavy face.</summary>
    public bool IsWeightSynthetic => Chosen?.SyntheticBold == true;

    public string WeightHint => IsWeightSynthetic
        ? Text("Studio_WeightSyntheticHint",
            "This font has no bold face. Bold is drawn by thickening the regular face.")
        : Text("Studio_FieldWeight", "Weight");

    public bool IsItalic => Shown.Italic;

    public RelayCommand ToggleItalicCommand
    {
        get;
    }

    public string ItalicHint => Shown.Italic && Chosen?.SyntheticItalic == true
        ? Text("Studio_ItalicSyntheticHint", "This font has no italic face. The upright face is slanted.")
        : Text("Gallery_TextItalic", "Italic");

    /// <summary>The size in du.</summary>
    public string FontSize
    {
        get => Shown.Size;
        set => Set(Shown with { Size = value?.Trim() ?? "" }, SizeField);
    }

    /// <summary>#AARRGGBB; empty while the colour is chosen automatically against the photo.</summary>
    public string Color
    {
        get => Shown.Color;
        set => Set(Shown with { Color = value?.Trim() ?? "" }, ColorField);
    }

    public string PickerColor
    {
        get => Shown.Color.Length == 0 ? "#FF000000" : Shown.Color;
        set => Color = value;
    }

    public bool IsColorAutomatic => Shown.Color.Length == 0;

    public StudioPropertyOption? Align
    {
        get => AlignOptions.FirstOrDefault(option => option.Value == Shown.Align);
        set
        {
            if (value is not null)
            {
                Set(Shown with { Align = value.Value }, AlignField);
            }
        }
    }

    /// <summary>
    /// Alignment moves the lines inside the text's box, so it is offered only where the box can be wider than
    /// a line (see <see cref="ParagraphAlignmentRoom"/>), or where the object already sets one that can be handed back.
    /// </summary>
    public bool ShowsAlignment => _alignmentRoom || Declared(AlignField);

    /// <summary>Italic sits beside the alignment, and takes its place at the left without it.</summary>
    public int ItalicColumn => ShowsAlignment ? 1 : 0;

    public bool IsAlignLeft   => Shown.Align == nameof(TextAlignment.Left);
    public bool IsAlignCenter => Shown.Align == nameof(TextAlignment.Center);
    public bool IsAlignRight  => Shown.Align == nameof(TextAlignment.Right);

    public RelayCommand AlignLeftCommand
    {
        get;
    }

    public RelayCommand AlignCenterCommand
    {
        get;
    }

    public RelayCommand AlignRightCommand
    {
        get;
    }

    /// <summary>A multiple of the font size; empty while the font's own spacing is used.</summary>
    public string LineHeight
    {
        get => Shown.LineHeight;
        set => Set(Shown with { LineHeight = value?.Trim() ?? "" }, LineHeightField);
    }

    /// <summary>Hands one value back to the level above: the object stops setting it.</summary>
    public RelayCommand<string?> ResetCommand
    {
        get;
    }

    public bool HasChanges => _state.Shown != _original || _state.Reset.Length > 0;

    internal bool CanReset(string field) => Declared(field) && !_state.Reset.Contains(field) ||
                                            Value(Shown, field) != Value(_original, field);

    private void Reset(string field)
    {
        if (!CanReset(field))
        {
            return;
        }

        var shown = With(Shown, field, Value(_inherited, field));
        var reset = Declared(field) ? _state.Reset.Append(field).Distinct().ToArray() : _state.Reset;
        Publish(new State(shown, reset));
    }

    private void SetAlign(TextAlignment align) => Set(Shown with { Align = align.ToString() }, AlignField);

    /// <summary>A new family keeps the weight and slant asked for; what it lacks is met by its nearest face.</summary>
    private void SetFamily(string family) => Set(Shown with { Family = family }, FamilyField);

    private IEnumerable<FontResource> Faces(string family) => FontWeightTiers.Family(_faces, family);

    private FontFaceChoice? Chosen =>
        _faces.Count == 0 ? null : FontWeightTiers.Choose(Faces(Shown.Family), Shown.Weight, Shown.Italic);

    private FontWeightTier ShownTier => Chosen?.Tier ?? FontWeightTiers.Of(Shown.Weight);

    private string WeightLabel(FontWeightOption option)
    {
        var name = Text("Studio_Weight" + FontWeightTiers.Weight(option.Tier), FontWeightTiers.Name(option.Tier));
        return option.Synthetic
            ? string.Format(CultureInfo.CurrentCulture, Text("Studio_WeightSynthetic", "{0} (synthesized)"), name)
            : name;
    }

    private void Set(Fields next, params string[] fields)
    {
        if (next == Shown)
        {
            return;
        }

        Publish(new State(next, [.. _state.Reset.Except(fields)]));
    }

    private void Publish(State next)
    {
        _state = next;
        NotifyAll();
        _setInput(Key, JsonSerializer.Serialize(_state), JsonSerializer.Serialize(new State(_original, [])));
    }

    private void NotifyAll()
    {
        foreach (var name in new[]
                 {
                     nameof(FamilyOptions), nameof(Family), nameof(WeightOptions), nameof(Weight),
                     nameof(WeightValue), nameof(IsWeightSynthetic), nameof(WeightHint), nameof(IsItalic),
                     nameof(ItalicHint), nameof(FontSize), nameof(Color), nameof(PickerColor),
                     nameof(IsColorAutomatic), nameof(Align), nameof(IsAlignLeft), nameof(IsAlignCenter),
                     nameof(IsAlignRight), nameof(ShowsAlignment), nameof(ItalicColumn), nameof(LineHeight)
                 })
        {
            OnPropertyChanged(name);
        }

        ResetCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The node with the changed values written to its own style; values handed back are removed.</summary>
    internal DesignNode BuildCandidate(DesignNode node)
    {
        if (!HasChanges)
        {
            return node;
        }

        bool Write(string field) => Value(Shown, field) != Value(_original, field) && !_state.Reset.Contains(field);
        bool Clear(string field) => _state.Reset.Contains(field);
        var style = node.TextStyle ?? new TextStyle();
        var font  = style.Font ?? new FontRequest();
        if (Clear(FamilyField))
        {
            font = font with { FamilyId = null };
        }
        else if (Write(FamilyField))
        {
            font = font with { FamilyId = StyleValue<string>.Explicit(Shown.Family) };
        }

        if (Clear(WeightField))
        {
            font = font with { Weight = null };
        }
        else if (Write(WeightField))
        {
            font = font with { Weight = StyleValue<int>.Explicit(Shown.Weight) };
        }

        if (Clear(ItalicField))
        {
            font = font with { Slant = null };
        }
        else if (Write(ItalicField))
        {
            font = font with
            {
                Slant = StyleValue<FontSlant>.Explicit(Shown.Italic ? FontSlant.Italic : FontSlant.Normal)
            };
        }

        style = style with
        {
            Font = font.FamilyId is null && font.Weight is null && font.Slant is null &&
                   font.FallbackFamilyIds is null
                ? null
                : font
        };
        if (Clear(SizeField))
        {
            style = style with { FontSize = null };
        }
        else if (Write(SizeField))
        {
            if (!double.TryParse(Shown.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ||
                !double.IsFinite(size) || size <= 0)
            {
                throw new StudioInputException("Studio_InvalidFontSize", "Enter a font size greater than zero.");
            }

            style = style with { FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = size }) };
        }

        if (Clear(ColorField))
        {
            style = style with { Foreground = null };
        }
        else if (Write(ColorField))
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(Shown.Color, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"))
            {
                throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB.");
            }

            // Templates store #AARRGGBB; a typed #RRGGBB is opaque.
            var color = Shown.Color.ToUpperInvariant();
            if (color.Length == 7)
            {
                color = "#FF" + color[1..];
            }

            style = style with
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = color })
            };
        }

        if (Clear(AlignField))
        {
            style = style with { Alignment = null };
        }
        else if (Write(AlignField))
        {
            style = style with
            {
                Alignment = StyleValue<TextAlignment>.Explicit(Enum.Parse<TextAlignment>(Shown.Align))
            };
        }

        if (Clear(LineHeightField))
        {
            style = style with { LineHeight = null };
        }
        else if (Write(LineHeightField))
        {
            if (!double.TryParse(Shown.LineHeight, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var multiplier) || !double.IsFinite(multiplier) || multiplier <= 0)
            {
                throw new StudioInputException("Studio_InvalidLineHeight", "Enter a line height greater than zero.");
            }

            style = style with
            {
                LineHeight = StyleValue<LineHeight>.Explicit(new LineHeight { Multiplier = multiplier })
            };
        }

        var empty = style.Font is null && style.FontSize is null && style.LineHeight is null &&
                    style.Foreground is null && style.Alignment is null;
        return node with { TextStyle = empty ? null : style };
    }

    /// <summary>Follows the published version of the same object, keeping this editor (and its controls) alive.</summary>
    internal bool TryRebase(DesignNode node, Resolved parent, TextStyle? shared, bool alignmentRoom = true)
    {
        if (node.NodeId != _source.NodeId)
        {
            return false;
        }

        _alignmentRoom = alignmentRoom;
        _source        = node;
        _parent        = parent;
        _shared        = shared;
        _inherited     = Show(Apply(parent, shared, null));
        var published = Show(Apply(parent, shared, node.TextStyle));
        // A number typed as "24.0" stays as typed while it means the published value.
        var typed     = Shown;
        _original = published with
        {
            Size = SameNumber(typed.Size, published.Size) ? typed.Size : published.Size,
            LineHeight = SameNumber(typed.LineHeight, published.LineHeight)
                ? typed.LineHeight
                : published.LineHeight,
        };
        _state = new State(_original, []);
        NotifyAll();
        return true;
    }

    /// <summary>Whether the object's own style mentions this value, so handing it back changes something.</summary>
    private bool Declared(string field)
    {
        var style = _source.TextStyle;
        return field switch
        {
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

    private static string Value(Fields fields, string field) => field switch
    {
        FamilyField => fields.Family,
        WeightField => fields.Weight.ToString(CultureInfo.InvariantCulture),
        ItalicField => fields.Italic ? "true" : "false",
        SizeField => fields.Size,
        ColorField => fields.Color,
        AlignField => fields.Align,
        LineHeightField => fields.LineHeight,
        _ => "",
    };

    private static Fields With(Fields fields, string field, string value) => field switch
    {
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
    internal static Resolved Root(TextStyle root) => new(root.Font?.FamilyId?.Value ?? "",
        root.Font?.Weight?.Value ?? 400,
        root.Font?.Slant?.Value ?? FontSlant.Normal, List(root.Font?.FallbackFamilyIds?.Value),
        root.FontSize?.Value?.Value ?? 12, root.Foreground?.Value ?? new SolidForeground { Color = "#FF000000" },
        root.Alignment?.Value ?? TextAlignment.Left, root.LineHeight?.Value?.Multiplier);

    /// <summary>One level of the cascade, as the renderer applies it: the object's own value, else its shared style's, else the parent's.</summary>
    internal static Resolved Apply(Resolved parent, TextStyle? shared, TextStyle? inline) => new(
        Pick(inline?.Font?.FamilyId, shared?.Font?.FamilyId, parent.Family),
        Pick(inline?.Font?.Weight, shared?.Font?.Weight, parent.Weight),
        Pick(inline?.Font?.Slant, shared?.Font?.Slant, parent.Slant),
        List(Pick(inline?.Font?.FallbackFamilyIds, shared?.Font?.FallbackFamilyIds,
            parent.Fallbacks.ToImmutableArray())),
        Pick(inline?.FontSize, shared?.FontSize, new DesignFontSize { Value = parent.Size }).Value,
        Pick(inline?.Foreground, shared?.Foreground, parent.Foreground),
        Pick(inline?.Alignment, shared?.Alignment, parent.Align),
        Pick(inline?.LineHeight, shared?.LineHeight, new LineHeight { Multiplier = parent.LineHeight }).Multiplier);

    private static IReadOnlyList<string> List(ImmutableArray<string>? families) =>
        families is { IsDefault: false } list ? [.. list] : [];

    private static T Pick<T>(StyleValue<T>? inline, StyleValue<T>? shared, T parent)
    {
        if (inline is not null)
        {
            return inline.Inherit ? parent : inline.Value!;
        }

        return shared is null || shared.Inherit ? parent : shared.Value!;
    }

    /// <summary>
    /// What an object in an info bar receives from above: the template's style, the bar's and every container
    /// around it, in order. The object's own shared style is returned apart, since it sits between the two.
    /// </summary>
    internal static (Resolved Parent, TextStyle? Shared) Context(TemplateDefinition definition, InfoBar bar,
        string nodeId)
    {
        TextStyle? Shared(string? id) =>
            id is null ? null : definition.TextStyles.FirstOrDefault(style => style.StyleId == id);

        var style = Apply(Root(definition.RootTextStyle), Shared(bar.StyleId), bar.TextStyle);
        var path  = PathTo(bar.Root, nodeId) ?? [bar.Root];
        foreach (var node in path.Take(path.Count - 1))
        {
            style = Apply(style, Shared(node.StyleId), node.TextStyle);
        }

        return (style, Shared(path[^1].StyleId));
    }

    private static List<DesignNode>? PathTo(DesignNode node, string nodeId)
    {
        if (node.NodeId == nodeId)
        {
            return [node];
        }

        if (node is ContainerNode container)
        {
            foreach (var child in container.Children)
            {
                if (PathTo(child.Node, nodeId) is { } path)
                {
                    path.Insert(0, node);
                    return path;
                }
            }
        }

        return null;
    }

    private static bool SameNumber(string typed, string published) =>
        double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
        && double.TryParse(published, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && a == b;

    private string Text(string key, string fallback) => _localization.Get(key, fallback);
}
