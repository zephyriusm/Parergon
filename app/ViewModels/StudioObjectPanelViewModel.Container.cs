using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// A container's own values: the separator drawn between its objects, and under “More” its padding,
/// background, border line, corner radius and whether it clips. An info bar root also shows the bar's
/// background; the bar's thickness and inset belong to the whole layout, beside the frame.
/// </summary>
public sealed partial class StudioObjectPanelViewModel
{
    public const string None    = "none";
    public const string Glyph   = "glyph";
    public const string Line    = "line";
    public const string Space   = "space";
    public const string Solid   = "solid";
    public const string Blurred = "blurred";

    private InfoBar? _bar;

    public bool IsContainer => _source is ContainerNode;
    public bool IsStack     => _source is ContainerNode { Layout: StackLayout };

    /// <summary>The root of an info bar: it has the bar's background and no size of its own.</summary>
    public bool IsInfoBarRoot => _bar is not null;

    public IReadOnlyList<StudioPropertyOption> SeparatorOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> BackgroundOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> BarBackgroundOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> OverflowOptions
    {
        get;
        private set;
    } = [];

    public StudioPropertyOption? Separator
    {
        get => Option(SeparatorOptions, "separator");
        set => Choose("separator", value);
    }

    public bool IsGlyphSeparator => _current["separator"] == Glyph;
    public bool IsLineSeparator  => _current["separator"] == Line;

    public string SeparatorText
    {
        get => _current["separatorText"];
        set => Set("separatorText", value is null ? null : value.Length == 0 ? "" : value);
    }

    public string SeparatorThickness
    {
        get => _current["separatorThickness"];
        set => Set("separatorThickness", value);
    }

    public string SeparatorColor
    {
        get => _current["separatorColor"];
        set => Set("separatorColor", value);
    }

    /// <summary>Left and right padding; empty while the sides differ, which only the template file can express.</summary>
    public string PaddingX
    {
        get => _current["paddingX"];
        set => Set("paddingX", value);
    }

    public string PaddingY
    {
        get => _current["paddingY"];
        set => Set("paddingY", value);
    }

    public bool IsPaddingCustom => _original["paddingCustom"] == "true";
    public bool CanEditPadding  => !IsPaddingCustom;

    public StudioPropertyOption? Background
    {
        get => Option(BackgroundOptions, "background");
        set => Choose("background", value);
    }

    public bool IsBackgroundSolid => _current["background"] == Solid;

    public string BackgroundColor
    {
        get => _current["backgroundColor"];
        set => Set("backgroundColor", value);
    }

    public string BackgroundPickerColor
    {
        get => ColorPattern.IsMatch(BackgroundColor) ? BackgroundColor : "#FFFFFFFF";
        set => BackgroundColor = value;
    }

    /// <summary>Empty draws no line.</summary>
    public string BorderWidth
    {
        get => _current["borderWidth"];
        set => Set("borderWidth", value);
    }

    public string BorderColor
    {
        get => _current["borderColor"];
        set => Set("borderColor", value);
    }

    public string BorderPickerColor
    {
        get => ColorPattern.IsMatch(BorderColor) ? BorderColor : "#FF000000";
        set => BorderColor = value;
    }

    public string Radius
    {
        get => _current["radius"];
        set => Set("radius", value);
    }

    /// <summary>The colour of a border line matters only once it has a width.</summary>
    public bool HasBorder => BorderWidth.Length != 0;

    /// <summary>Corners show only on a background or a border line; a radius already set stays editable.</summary>
    public bool ShowsRadius => _current["background"] != None || HasBorder || Radius is not ("0" or "");

    public StudioPropertyOption? Overflow
    {
        get => Option(OverflowOptions, "overflow");
        set => Choose("overflow", value);
    }

    public StudioPropertyOption? BarBackground
    {
        get => Option(BarBackgroundOptions, "barBackground");
        set => Choose("barBackground", value);
    }

    public bool IsBarBackgroundSolid => _current["barBackground"] == Solid;

    public string BarColor
    {
        get => _current["barColor"];
        set => Set("barColor", value);
    }

    public string BarPickerColor
    {
        get => ColorPattern.IsMatch(BarColor) ? BarColor : "#FFFFFFFF";
        set => BarColor = value;
    }

    private void InitializeContainerOptions(Services.Localization.ILocalizationService localization)
    {
        string T(string key, string fallback) => localization.Get(key, fallback);
        SeparatorOptions =
        [
            new(None, T("Studio_SeparatorNone", "None")), new(Glyph, T("Studio_SeparatorGlyph", "Character")),
            new(Line, T("Studio_SeparatorLine", "Line")), new(Space, T("Studio_SeparatorSpace", "Space only"))
        ];
        BackgroundOptions =
            [new(None, T("Studio_BackgroundNone", "None")), new(Solid, T("Studio_BackgroundSolid", "Colour"))];
        if (_original["background"] == Blurred)
        {
            BackgroundOptions =
                [.. BackgroundOptions, new(Blurred, T("Studio_SizeCustom", "Defined in the template file"))];
        }

        BarBackgroundOptions =
        [
            new(Solid, T("Studio_BackgroundSolid", "Colour")),
            new(Blurred, T("Studio_BackgroundBlurred", "Blurred photo"))
        ];
        OverflowOptions =
        [
            new(nameof(OverflowMode.Clip), T("Studio_OverflowClip", "Cut off")),
            new(nameof(OverflowMode.Visible), T("Studio_OverflowVisible", "Let it show"))
        ];
    }

    private static void ReadContainer(Dictionary<string, string> fields, DesignNode node, InfoBar? bar)
    {
        fields["separator"]          = None;
        fields["separatorText"]      = "|";
        fields["separatorThickness"] = "1";
        fields["separatorColor"]     = "";
        fields["paddingX"]           = "0";
        fields["paddingY"]           = "0";
        fields["paddingCustom"]      = "false";
        fields["background"]         = None;
        fields["backgroundColor"]    = "";
        fields["borderWidth"]        = "";
        fields["borderColor"]        = "#FF000000";
        fields["radius"]             = "0";
        fields["overflow"]           = nameof(OverflowMode.Clip);
        fields["barBackground"]      = Solid;
        fields["barColor"]           = "";
        if (node is ContainerNode container)
        {
            switch ((container.Layout as StackLayout)?.Separator)
            {
                case GlyphSeparator glyph:
                    fields["separator"]     = Glyph;
                    fields["separatorText"] = glyph.Text;
                    break;
                case LineSeparator { Width: <= 0 }:
                    fields["separator"] = Space;
                    break;
                case LineSeparator line:
                    fields["separator"]          = Line;
                    fields["separatorThickness"] = Number(line.Width);
                    fields["separatorColor"]     = line.Foreground is SolidForeground solid ? solid.Color : "";
                    break;
            }

            var padding = container.Padding;
            if (padding.Left == padding.Right && padding.Top == padding.Bottom)
            {
                fields["paddingX"] = Number(padding.Left);
                fields["paddingY"] = Number(padding.Top);
            }
            else
            {
                fields["paddingX"]      = "";
                fields["paddingY"]      = "";
                fields["paddingCustom"] = "true";
            }

            fields["background"] = container.Background switch
            {
                SolidBackground => Solid,
                BlurredPhotoBackground => Blurred,
                _ => None
            };
            fields["backgroundColor"] = (container.Background as SolidBackground)?.Color ?? "";
            if (container.Border is { } border)
            {
                fields["borderWidth"] = Number(border.Width);
                fields["borderColor"] = border.Color;
            }

            fields["radius"]   = Number(container.Radius);
            fields["overflow"] = container.Overflow.ToString();
        }

        if (bar is not null)
        {
            fields["barBackground"] = bar.Background is BlurredPhotoBackground ? Blurred : Solid;
            fields["barColor"]      = (bar.Background as SolidBackground)?.Color ?? "";
        }
    }

    private ContainerNode BuildContainer(ContainerNode container)
    {
        if (container.Layout is StackLayout stack &&
            Changed("separator", "separatorText", "separatorThickness", "separatorColor"))
        {
            SeparatorSpec? separator = _current["separator"] switch
            {
                Glyph when string.IsNullOrWhiteSpace(_current["separatorText"])
                    => throw new StudioInputException("Studio_InvalidSeparator",
                        "Enter the character drawn between the objects."),
                Glyph => new GlyphSeparator { Text = _current["separatorText"] },
                Space => new LineSeparator
                {
                    Width      = 0,
                    Length     = new AbsoluteLength(0),
                    Foreground = new SolidForeground { Color = "#00000000" }
                },
                Line => new LineSeparator
                {
                    Width = StrokeDu(_current["separatorThickness"], "Studio_InvalidThickness",
                        "Enter a thickness greater than zero.", allowZero: false),
                    // A new line spans most of the row; an existing one keeps its length.
                    Length = (stack.Separator as LineSeparator)?.Length is { } length &&
                             stack.Separator is LineSeparator { Width: > 0 }
                        ? length
                        : new RelativeLength(0.7,
                            stack.Direction == StackDirection.Horizontal
                                ? LengthReference.ParentHeight
                                : LengthReference.ParentWidth),
                    Foreground = _current["separatorColor"].Length == 0
                        ? (stack.Separator as LineSeparator)?.Foreground ?? new SolidForeground { Color = "#FFCCCCCC" }
                        : new SolidForeground { Color = Colour(_current["separatorColor"]) },
                },
                _ => null,
            };
            container = container with { Layout = stack with { Separator = separator } };
        }

        if (Changed("paddingX", "paddingY") && !IsPaddingCustom)
        {
            var x = WholeDu(_current["paddingX"], "Studio_InvalidPadding", "Enter a padding of zero or more.");
            var y = WholeDu(_current["paddingY"], "Studio_InvalidPadding", "Enter a padding of zero or more.");
            container = container with { Padding = new Insets { Left = x, Right = x, Top = y, Bottom = y } };
        }

        if (Changed("background", "backgroundColor"))
        {
            container = container with
            {
                Background = _current["background"] switch
                {
                    Solid => new SolidBackground
                    {
                        Color = Colour(_current["backgroundColor"].Length == 0
                            ? "#FFFFFFFF"
                            : _current["backgroundColor"])
                    },
                    Blurred => container.Background,
                    _ => null,
                }
            };
        }

        if (Changed("borderWidth", "borderColor"))
        {
            container = container with
            {
                Border = _current["borderWidth"].Length == 0
                    ? null
                    : new ContainerBorder
                    {
                        Width = StrokeDu(_current["borderWidth"], "Studio_InvalidBorder",
                            "Enter a line width of zero or more, or leave it empty for no line."),
                        Color = Colour(_current["borderColor"].Length == 0
                            ? "#FF000000"
                            : _current["borderColor"]),
                    }
            };
        }

        if (Changed("radius"))
        {
            container = container with
            {
                Radius = WholeDu(_current["radius"], "Studio_InvalidRadius", "Enter a corner radius of zero or more.")
            };
        }

        if (Changed("overflow"))
        {
            container = container with { Overflow = Enum.Parse<OverflowMode>(_current["overflow"]) };
        }

        return container;
    }

    /// <summary>The info bar with the changed background written; null when nothing about the bar changed.</summary>
    internal InfoBar? BuildBarCandidate(InfoBar bar)
    {
        if (!Changed("barBackground", "barColor"))
        {
            return null;
        }

        BackgroundSpec background = _current["barBackground"] == Blurred
            ? bar.Background as BlurredPhotoBackground ?? new BlurredPhotoBackground()
            : new SolidBackground
            {
                Color = Colour(_current["barColor"].Length == 0 ? "#FFFFFFFF" : _current["barColor"])
            };
        return bar with { Background = background };
    }
}
