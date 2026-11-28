using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// A container's own values: the separator drawn between its objects and, for non-root containers,
/// on-demand box style (background, border line, corner radius and padding). An info bar root shows
/// the bar's background; its thickness and inset belong to the whole layout, beside the frame.
/// </summary>
public sealed partial class StudioObjectPanelViewModel
{
    public const string None    = "none";
    public const string Glyph   = "glyph";
    public const string Line    = "line";
    public const string Cross   = "cross";
    public const string Dot     = "dot";
    public const string Solid   = "solid";
    public const string Blurred = "blurred";

    private InfoBar? _bar;
    private bool     _boxStyleExpanded;

    public bool IsContainer => _source is ContainerNode;
    public bool IsStack     => _source is ContainerNode { Layout: StackLayout };

    /// <summary>横向堆叠容器（分隔符按竖向连接线展示）。</summary>
    public bool IsHorizontalStack => _source is ContainerNode { Layout: StackLayout { Direction: StackDirection.Horizontal } };

    /// <summary>纵向堆叠容器（分隔符按横向连接线展示）。</summary>
    public bool IsVerticalStack => _source is ContainerNode { Layout: StackLayout { Direction: StackDirection.Vertical } };

    /// <summary>仅当容器存在 2 个及以上子项，或已设定分隔符时显示分隔符设置区。</summary>
    public bool CanShowSeparator =>
        _source is ContainerNode { Layout: StackLayout } container
        && ((!container.Children.IsDefault && container.Children.Length >= 2) || _current["separator"] != None);

    /// <summary>只有含文字的容器（或历史已配置的字符分隔符）允许使用字符分隔符。</summary>
    public bool CanUseGlyphSeparator =>
        (_source is ContainerNode container && TemplateCapabilityCatalog.ContainsText(container))
        || IsGlyphSeparator;

    /// <summary>分段图标列数（无文字容器 4 列，含文字容器 5 列）。</summary>
    public int SeparatorModeColumns => CanUseGlyphSeparator ? 5 : 4;

    /// <summary>The root of an info bar: it has the bar's background and no size of its own.</summary>
    public bool IsInfoBarRoot => _bar is not null;

    /// <summary>Only non-root containers offer an optional box style section in Studio.</summary>
    public bool CanShowBoxStyle => IsContainer && !IsInfoBarRoot;

    /// <summary>Whether this container currently has any non-default box style value.</summary>
    public bool HasActiveBoxStyle =>
        _current["background"] != None
        || BorderWidth.Length != 0
        || Radius is not ("" or "0")
        || IsPaddingCustom
        || PaddingX is not ("" or "0")
        || PaddingY is not ("" or "0");

    public bool IsBoxStyleExpanded => CanShowBoxStyle && (_boxStyleExpanded || HasActiveBoxStyle);

    public RelayCommand AddBoxStyleCommand
    {
        get;
    }

    public RelayCommand RemoveBoxStyleCommand
    {
        get;
    }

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

    public RelayCommand SetSeparatorNoneCommand
    {
        get;
    }

    public RelayCommand SetSeparatorLineCommand
    {
        get;
    }

    public RelayCommand SetSeparatorCrossCommand
    {
        get;
    }

    public RelayCommand SetSeparatorDotCommand
    {
        get;
    }

    public RelayCommand SetSeparatorGlyphCommand
    {
        get;
    }

    public StudioPropertyOption? Separator
    {
        get => Option(SeparatorOptions, "separator");
        set => Choose("separator", value);
    }

    public bool IsNoneSeparator      => _current["separator"] == None;
    public bool IsLineSeparator      => _current["separator"] == Line;
    public bool IsCrossSeparator     => _current["separator"] == Cross;
    public bool IsDotSeparator       => _current["separator"] == Dot;
    public bool IsGlyphSeparator     => _current["separator"] == Glyph;
    public bool IsCrossOrDotSeparator => IsCrossSeparator || IsDotSeparator;
    public bool IsGeometricSeparator => IsLineSeparator || IsCrossSeparator || IsDotSeparator;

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

    public string SeparatorLineLength
    {
        get => _current["separatorLineLength"];
        set => Set("separatorLineLength", value);
    }

    public string SeparatorScale
    {
        get => _current[IsDotSeparator ? "separatorDotScale" : "separatorCrossScale"];
        set => Set(IsDotSeparator ? "separatorDotScale" : "separatorCrossScale", value);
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

    public bool IsPaddingCustom => _current["paddingCustom"] == "true";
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
        set
        {
            var wasEmpty = string.IsNullOrEmpty(_current["borderWidth"]);
            Set("borderWidth", value);
            // 首次开启容器边框且内边距仍为全 0 时，自动预设舒适的呼吸内边距，避免文字紧贴线框。
            if (wasEmpty
                && !IsPaddingCustom
                && IsZeroPadding(_current["paddingX"])
                && IsZeroPadding(_current["paddingY"])
                && Services.Rendering.DuInputPolicy.TryParseStroke(value ?? "", out var parsed, allowZero: false)
                && parsed > 0)
            {
                Set("paddingX", "8");
                Set("paddingY", "4");
            }
        }
    }

    private static bool IsZeroPadding(string text) =>
        text.Length == 0
        || (double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value)
            && value == 0);

    public string BorderColor
    {
        get => _current["borderColor"];
        set => Set("borderColor", value);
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

    private void AddBoxStyle()
    {
        if (!CanShowBoxStyle || _boxStyleExpanded)
        {
            return;
        }

        _boxStyleExpanded = true;
        OnPropertyChanged(nameof(IsBoxStyleExpanded));
    }

    private void RemoveBoxStyle()
    {
        if (!CanShowBoxStyle)
        {
            return;
        }

        _boxStyleExpanded = false;
        if (!HasActiveBoxStyle)
        {
            OnPropertyChanged(nameof(IsBoxStyleExpanded));
            return;
        }

        Set("background", None);
        Set("backgroundColor", "");
        Set("borderWidth", "");
        Set("borderColor", "");
        Set("radius", "0");
        Set("paddingCustom", "false");
        Set("paddingX", "0");
        Set("paddingY", "0");
    }

    private void InitializeContainerOptions(Services.Localization.ILocalizationService localization)
    {
        string T(string key, string fallback) => localization.Get(key, fallback);
        SeparatorOptions =
        [
            new(None, T("Studio_SeparatorNone", "None")),
            new(Line, T("Studio_SeparatorLine", "Line")),
            new(Cross, T("Studio_SeparatorCross", "Cross")),
            new(Dot, T("Studio_SeparatorDot", "Dot")),
            new(Glyph, T("Studio_SeparatorGlyph", "Character")),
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
    }

    private static void ReadContainer(Dictionary<string, string> fields, DesignNode node, InfoBar? bar)
    {
        fields["separator"]           = None;
        fields["separatorText"]       = "|";
        fields["separatorThickness"]  = "1";
        fields["separatorLineLength"] = "70";
        fields["separatorCrossScale"] = "32";
        fields["separatorDotScale"]   = "12";
        fields["separatorColor"]      = "#FFA6A6A6";
        fields["paddingX"]            = "0";
        fields["paddingY"]            = "0";
        fields["paddingCustom"]       = "false";
        fields["background"]          = None;
        fields["backgroundColor"]     = "";
        fields["borderWidth"]         = "";
        fields["borderColor"]         = "";
        fields["radius"]              = "0";
        fields["barBackground"]       = Solid;
        fields["barColor"]            = "";
        if (node is ContainerNode container)
        {
            static string SeparatorColorValue(ForegroundSpec foreground) =>
                foreground is SolidForeground solid ? solid.Color : "";

            switch ((container.Layout as StackLayout)?.Separator)
            {
                case GlyphSeparator glyph:
                    fields["separator"]     = Glyph;
                    fields["separatorText"] = glyph.Text;
                    break;
                case LineSeparator { Width: <= 0 }:
                    fields["separator"] = None;
                    break;
                case LineSeparator line:
                    fields["separator"]           = Line;
                    fields["separatorThickness"]  = Number(line.Width);
                    fields["separatorLineLength"] = line.Length is RelativeLength rel
                        ? Number(Math.Round(rel.Ratio * 100, 2))
                        : "";
                    fields["separatorColor"]      = SeparatorColorValue(line.Foreground);
                    break;
                case CrossSeparator cross:
                    fields["separator"]           = Cross;
                    fields["separatorCrossScale"] = Number(Math.Round(cross.Scale * 100, 2));
                    fields["separatorColor"]      = SeparatorColorValue(cross.Foreground);
                    break;
                case DotSeparator dot:
                    fields["separator"]         = Dot;
                    fields["separatorDotScale"] = Number(Math.Round(dot.Scale * 100, 2));
                    fields["separatorColor"]    = SeparatorColorValue(dot.Foreground);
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
                fields["borderColor"] = border.Foreground is SolidForeground solid ? solid.Color : "";
            }

            fields["radius"] = Number(container.Radius);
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
            Changed("separator", "separatorText", "separatorThickness", "separatorLineLength",
                "separatorCrossScale", "separatorDotScale", "separatorColor"))
        {
            var existingAutoForeground = (stack.Separator switch
            {
                LineSeparator existingLine => existingLine.Foreground,
                CrossSeparator existingCross => existingCross.Foreground,
                DotSeparator existingDot => existingDot.Foreground,
                _ => null
            }) as AutoContrastForeground;

            ForegroundSpec SeparatorForeground(string color) => color.Length == 0
                ? existingAutoForeground ?? new AutoContrastForeground
                {
                    Reference = ContrastReference.PlacementBackground
                }
                : new SolidForeground { Color = Colour(color) };

            SeparatorSpec? separator = _current["separator"] switch
            {
                Glyph when string.IsNullOrWhiteSpace(_current["separatorText"])
                    => throw new StudioInputException("Studio_InvalidSeparator",
                        "Enter the character drawn between the objects."),
                Glyph => new GlyphSeparator { Text = _current["separatorText"] },
                Line => new LineSeparator
                {
                    Width = StrokeDu(_current["separatorThickness"], "Studio_InvalidThickness",
                        "Enter a thickness greater than zero.", allowZero: false),
                    Length = _current["separatorLineLength"].Length == 0 && !Changed("separatorLineLength")
                             && stack.Separator is LineSeparator { Width: > 0 } existingLine
                        ? existingLine.Length
                        : new RelativeLength(
                            PercentageRatio(_current["separatorLineLength"], "Studio_InvalidSeparatorLength",
                                "Enter a length percentage between 1 and 100."),
                            stack.Direction == StackDirection.Horizontal
                                ? LengthReference.ParentHeight
                                : LengthReference.ParentWidth),
                    Foreground = SeparatorForeground(_current["separatorColor"]),
                },
                Cross => new CrossSeparator
                {
                    Scale = PercentageRatio(_current["separatorCrossScale"], "Studio_InvalidSeparatorScale",
                        "Enter a scale percentage between 1 and 100."),
                    Foreground = SeparatorForeground(_current["separatorColor"]),
                },
                Dot => new DotSeparator
                {
                    Scale = PercentageRatio(_current["separatorDotScale"], "Studio_InvalidSeparatorScale",
                        "Enter a scale percentage between 1 and 100."),
                    Foreground = SeparatorForeground(_current["separatorColor"]),
                },
                _ => null,
            };
            container = container with { Layout = stack with { Separator = separator } };
        }

        if (Changed("paddingX", "paddingY", "paddingCustom") && !IsPaddingCustom)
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
            var existingBorderAuto = container.Border?.Foreground as AutoContrastForeground;
            container = container with
            {
                Border = _current["borderWidth"].Length == 0
                    ? null
                    : new ContainerBorder
                    {
                        Width = StrokeDu(_current["borderWidth"], "Studio_InvalidBorder",
                            "Enter a line width of zero or more, or leave it empty for no line."),
                        Foreground = _current["borderColor"].Length == 0
                            ? existingBorderAuto ?? new AutoContrastForeground
                            {
                                Reference = ContrastReference.PlacementBackground
                            }
                            : new SolidForeground { Color = Colour(_current["borderColor"]) },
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
