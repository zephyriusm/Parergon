using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Fonts;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;
using Parergon.App.Views.Controls;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// The text style of one text or container, as the values actually used: font, weight, italic, size,
/// colour, alignment and line height. A value the object does not set itself shows what it takes from
/// the template, the info bar, the containers around it or its shared style; nothing is shown as
/// “inherit”. Editing a child omits redundant overrides matching the level above; editing a container
/// propagates down by clearing descendant overrides on the changed fields except font size.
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
    private Fields _shown;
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
        _shown = inputs is not null && inputs.TryGetValue(Key, out var buffered)
            ? JsonSerializer.Deserialize<Fields>(buffered) ?? _original
            : _original;
        AlignOptions =
        [
            .. Enum.GetNames<TextAlignment>().Select(value =>
                new StudioPropertyOption(value, Text("StudioEnum_TextAlignment_" + value, value)))
        ];
        ToggleItalicCommand = new RelayCommand(() => Set(_shown with { Italic = !_shown.Italic }));
        AlignLeftCommand    = new RelayCommand(() => SetAlign(TextAlignment.Left));
        AlignCenterCommand  = new RelayCommand(() => SetAlign(TextAlignment.Center));
        AlignRightCommand   = new RelayCommand(() => SetAlign(TextAlignment.Right));
    }

    private string Key   => InputPrefix + _source.NodeId;
    private Fields Shown => _shown;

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

            Set(Shown with { Weight = FontWeightTiers.Weight(tier) });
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
        set => Set(Shown with { Size = value?.Trim() ?? "" });
    }

    /// <summary>#AARRGGBB; empty while the colour is chosen automatically against the photo.</summary>
    public string Color
    {
        get => Shown.Color;
        set => Set(Shown with { Color = value?.Trim() ?? "" });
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
                Set(Shown with { Align = value.Value });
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
        set => Set(Shown with { LineHeight = value?.Trim() ?? "" });
    }

    public bool HasChanges => _shown != _original;

    private void SetAlign(TextAlignment align) => Set(Shown with { Align = align.ToString() });

    /// <summary>A new family keeps the weight and slant asked for; what it lacks is met by its nearest face.</summary>
    private void SetFamily(string family) => Set(Shown with { Family = family });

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

    private void Set(Fields next)
    {
        if (next == _shown)
        {
            return;
        }

        Publish(next);
    }

    private void Publish(Fields next)
    {
        _shown = next;
        NotifyAll();
        _setInput(Key, JsonSerializer.Serialize(_shown), JsonSerializer.Serialize(_original));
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
    }

    /// <summary>
    /// Writes changed values to this node, omitting values that match what it inherits; on a container,
    /// clears descendant overrides on changed fields (except font size) while skipping GlyphSeparator groups.
    /// </summary>
    internal DesignNode BuildCandidate(DesignNode node)
    {
        if (!HasChanges)
        {
            return node;
        }

        bool Write(string field) => Value(_shown, field) != Value(_original, field);
        var  style = node.TextStyle ?? new TextStyle();
        var  font  = style.Font ?? new FontRequest();

        var writeFamily     = Write(FamilyField);
        var writeWeight     = Write(WeightField);
        var writeItalic     = Write(ItalicField);
        var writeSize       = Write(SizeField);
        var writeColor      = Write(ColorField);
        var writeAlign      = Write(AlignField);
        var writeLineHeight = Write(LineHeightField);

        if (writeFamily)
        {
            font = font with
            {
                FamilyId = string.Equals(_shown.Family, _inherited.Family, StringComparison.Ordinal)
                    ? null
                    : StyleValue<string>.Explicit(_shown.Family)
            };
        }

        if (writeWeight)
        {
            font = font with
            {
                Weight = _shown.Weight == _inherited.Weight
                    ? null
                    : StyleValue<int>.Explicit(_shown.Weight)
            };
        }

        if (writeItalic)
        {
            font = font with
            {
                Slant = _shown.Italic == _inherited.Italic
                    ? null
                    : StyleValue<FontSlant>.Explicit(_shown.Italic ? FontSlant.Italic : FontSlant.Normal)
            };
        }

        style = style with { Font = font };

        if (writeSize)
        {
            if (!double.TryParse(_shown.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ||
                !double.IsFinite(size) || size <= 0)
            {
                throw new StudioInputException("Studio_InvalidFontSize", "Enter a font size greater than zero.");
            }

            var sameAsInherited =
                double.TryParse(_inherited.Size, NumberStyles.Float, CultureInfo.InvariantCulture, out var inheritedSize)
                && inheritedSize == size;
            style = style with
            {
                FontSize = sameAsInherited
                    ? null
                    : StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = size })
            };
        }

        if (writeColor)
        {
            if (_shown.Color.Length == 0)
            {
                // 留空表示切换为自动对比色；若继承值已是自动对比色则省略冗余覆写。
                style = style with
                {
                    Foreground = _inherited.Color.Length == 0
                        ? null
                        : StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground
                        {
                            Reference = ContrastReference.PlacementBackground
                        })
                };
            }
            else
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(_shown.Color, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$"))
                {
                    throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB.");
                }

                // Templates store #AARRGGBB; a typed #RRGGBB is opaque.
                var color = _shown.Color.ToUpperInvariant();
                if (color.Length == 7)
                {
                    color = "#FF" + color[1..];
                }

                style = style with
                {
                    Foreground = string.Equals(color, _inherited.Color, StringComparison.OrdinalIgnoreCase)
                        ? null
                        : StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = color })
                };
            }
        }

        if (writeAlign)
        {
            style = style with
            {
                Alignment = string.Equals(_shown.Align, _inherited.Align, StringComparison.Ordinal)
                    ? null
                    : StyleValue<TextAlignment>.Explicit(Enum.Parse<TextAlignment>(_shown.Align))
            };
        }

        if (writeLineHeight)
        {
            if (_shown.LineHeight.Length == 0)
            {
                if (_inherited.LineHeight.Length != 0)
                {
                    throw new StudioInputException("Studio_InvalidLineHeight",
                        "Enter a line height greater than zero.");
                }

                style = style with { LineHeight = null };
            }
            else
            {
                if (!double.TryParse(_shown.LineHeight, NumberStyles.Float, CultureInfo.InvariantCulture,
                        out var multiplier) || !double.IsFinite(multiplier) || multiplier <= 0)
                {
                    throw new StudioInputException("Studio_InvalidLineHeight",
                        "Enter a line height greater than zero.");
                }

                var sameAsInherited =
                    double.TryParse(_inherited.LineHeight, NumberStyles.Float, CultureInfo.InvariantCulture,
                        out var inheritedMultiplier) && inheritedMultiplier == multiplier;
                style = style with
                {
                    LineHeight = sameAsInherited
                        ? null
                        : StyleValue<LineHeight>.Explicit(new LineHeight { Multiplier = multiplier })
                };
            }
        }

        var updated = node with { TextStyle = NormalizeStyle(style) };
        if (updated is ContainerNode container &&
            (writeFamily || writeWeight || writeItalic || writeColor || writeAlign || writeLineHeight))
        {
            // 容器样式向下统一：清除后代节点对应改动项的显式覆盖（排除字号），跳过带字符分隔符的组合容器。
            return container with
            {
                Children =
                [
                    .. container.Children.Select(slot => slot with
                    {
                        Node = ClearDescendantOverrides(slot.Node, writeFamily, writeWeight, writeItalic, writeColor,
                            writeAlign, writeLineHeight)
                    })
                ]
            };
        }

        return updated;
    }

    private static TextStyle? NormalizeStyle(TextStyle? style)
    {
        if (style is null)
        {
            return null;
        }

        var font = style.Font;
        if (font is not null && font.FamilyId is null && font.Weight is null && font.Slant is null &&
            font.FallbackFamilyIds is null)
        {
            style = style with { Font = null };
        }

        var empty = style.Font is null && style.FontSize is null && style.LineHeight is null &&
                    style.Foreground is null && style.Alignment is null;
        return empty ? null : style;
    }

    private static DesignNode ClearDescendantOverrides(
        DesignNode node,
        bool family,
        bool weight,
        bool italic,
        bool color,
        bool align,
        bool lineHeight)
    {
        // 保护带字符分隔符的品牌/铭牌组合容器（如 classic-brand）及其内部子项不被外层容器样式覆盖。
        if (node is ContainerNode { Layout: StackLayout { Separator: GlyphSeparator } })
        {
            return node;
        }

        if (node.TextStyle is { } style)
        {
            var font = style.Font;
            if (font is not null)
            {
                font = font with
                {
                    FamilyId = family ? null : font.FamilyId,
                    Weight   = weight ? null : font.Weight,
                    Slant    = italic ? null : font.Slant,
                };
            }

            style = style with
            {
                Font       = font,
                Foreground = color ? null : style.Foreground,
                Alignment  = align ? null : style.Alignment,
                LineHeight = lineHeight ? null : style.LineHeight,
            };
            node = node with { TextStyle = NormalizeStyle(style) };
        }

        if (node is not ContainerNode container)
        {
            return node;
        }

        return container with
        {
            Children =
            [
                .. container.Children.Select(slot => slot with
                {
                    Node = ClearDescendantOverrides(slot.Node, family, weight, italic, color, align, lineHeight)
                })
            ]
        };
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
        var typed = _shown;
        _original = published with
        {
            Size = SameNumber(typed.Size, published.Size) ? typed.Size : published.Size,
            LineHeight = SameNumber(typed.LineHeight, published.LineHeight)
                ? typed.LineHeight
                : published.LineHeight,
        };
        _shown = _original;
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
