using System.Globalization;
using System.Text.RegularExpressions;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

/// <summary>
/// The short panel for one selected object: the few values an author sets for its kind. A logo has its
/// source, box, tint and opacity; a line its direction, length, thickness and colour; a spacer its box; a
/// text its label. Every kind also has a size, a field it depends on, and what happens when it is empty.
/// Values that this panel cannot express (a relative length, a minimum or maximum) are shown as
/// “defined in the template file” and left untouched.
/// </summary>
public sealed partial class StudioObjectPanelViewModel : ViewModelBase
{
    public const string InputPrefix = "studio.object.";
    public const string Content     = "content";
    public const string Fixed       = "fixed";
    public const string Fill        = "fill";

    /// <summary>A size this panel does not edit: relative, or with a minimum or maximum.</summary>
    public const string Custom = "custom";

    private static readonly Regex ColorPattern =
        new("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant);

    private readonly Action<string, string, string> _setInput;
    private readonly ILocalizationService           _localization;
    private readonly Func<DuSize?>?                   _measureSize;
    private          DesignNode                     _source;
    private          Dictionary<string, string>     _original;
    private readonly Dictionary<string, string>     _current;

    internal StudioObjectPanelViewModel(DesignNode source, IReadOnlyList<StudioPropertyOption> logos,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs,
        ILocalizationService localization,
        InfoBar? bar = null,
        Func<DuSize?>? measureSize = null)
    {
        _bar          = bar;
        _source       = source;
        _setInput     = setInput;
        _localization = localization;
        _measureSize  = measureSize;
        _original     = Read(source, bar);
        _current      = new(_original, StringComparer.Ordinal);
        if (inputs is not null)
        {
            foreach (var name in _original.Keys)
            {
                if (inputs.TryGetValue(Key(name), out var buffered))
                {
                    _current[name] = buffered;
                }
            }
        }

        string T(string key, string fallback) => localization.Get(key, fallback);
        SourceOptions =
        [
            new("auto", T("Studio_LogoAuto", "Automatic (by camera make)")), new("none", T("Studio_LogoNone", "None")),
            .. logos
        ];
        TintOptions =
        [
            new("none", T("Studio_TintNone", "Original colours")),
            new("foreground", T("Studio_TintForeground", "Follow the text colour")),
            new("solid", T("Studio_TintSolid", "One colour"))
        ];
        LabelOptions =
        [
            new("none", T("Studio_LabelNone", "None")), new("plain", T("Studio_LabelPlain", "Text")),
            new("outline", T("Studio_LabelOutline", "Framed"))
        ];
        SizeOptions =
        [
            new(Content, T("Studio_SizeContent", "Fit content")), new(Fixed, T("Studio_SizeFixed", "Fixed")),
            new(Fill, T("Studio_SizeFill", "Fill"))
        ];
        CustomSizeOptions = [.. SizeOptions, new(Custom, T("Studio_SizeCustom", "Defined in the template file"))];
        InitializeContainerOptions(localization);
        EmptyOptions =
        [
            new(nameof(EmptyBehavior.Collapse), T("Studio_EmptyCollapse", "Take no space")),
            new(nameof(EmptyBehavior.Keep), T("Studio_EmptyKeep", "Keep its space"))
        ];
    }

    private string Key(string name) => InputPrefix + _source.NodeId + "." + name;
    public bool IsLogo   => _source is LogoNode;
    public bool IsRule   => _source is RuleNode;
    public bool IsSpacer => _source is SpacerNode;
    public bool IsText   => _source is TextNode;

    /// <summary>A spacer is a box whose width and height are set independently.</summary>
    public bool HasBox => IsSpacer;

    /// <summary>Texts and containers size themselves; their size sits under “More”.</summary>
    public bool HasSizeUnderMore => _source is TextNode or ContainerNode && _bar is null;

    public bool HasChanges => _original.Any(item => _current[item.Key] != item.Value);

    public IReadOnlyList<StudioPropertyOption> SourceOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> TintOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> LabelOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> SizeOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> CustomSizeOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> EmptyOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> WidthOptions =>
        _original["widthMode"] == Custom ? CustomSizeOptions : SizeOptions;

    public IReadOnlyList<StudioPropertyOption> HeightOptions =>
        _original["heightMode"] == Custom ? CustomSizeOptions : SizeOptions;

    // Size
    public StudioPropertyOption? WidthMode
    {
        get => Option(WidthOptions, "widthMode");
        set => ChooseAxisMode("widthMode", "width", value, SuggestedWidth, nameof(IsWidthFixed));
    }

    public StudioPropertyOption? HeightMode
    {
        get => Option(HeightOptions, "heightMode");
        set => ChooseAxisMode("heightMode", "height", value, SuggestedHeight, nameof(IsHeightFixed));
    }

    public bool IsWidthFixed  => _current["widthMode"] == Fixed;
    public bool IsHeightFixed => _current["heightMode"] == Fixed;

    public string? SuggestedWidth  => DuInputPolicy.TryFormatMeasuredWhole(_measureSize?.Invoke()?.Width);
    public string? SuggestedHeight => DuInputPolicy.TryFormatMeasuredWhole(_measureSize?.Invoke()?.Height);

    internal void NotifyMeasuredSizeChanged()
    {
        OnPropertyChanged(nameof(SuggestedWidth));
        OnPropertyChanged(nameof(SuggestedHeight));
    }

    private void ChooseAxisMode(
        string modeField,
        string valueField,
        StudioPropertyOption? value,
        string? suggestedValue,
        string flagName)
    {
        if (value is null || string.Equals(_current[modeField], value.Value, StringComparison.Ordinal))
        {
            return;
        }

        if (value.Value == Fixed && _current[valueField].Length == 0 && suggestedValue is not null)
        {
            Set(valueField, suggestedValue);
        }
        else if (value.Value != Fixed && _current[valueField].Length != 0)
        {
            Set(valueField, "");
        }

        Set(modeField, value.Value, flagName);
    }

    public string Width
    {
        get => _current["width"];
        set => Set("width", value);
    }

    public string Height
    {
        get => _current["height"];
        set => Set("height", value);
    }

    // Empty. A “shown when the photo has …” condition has no control: a text without its information is empty
    // anyway, and the condition would hide it before the template's replacement text. One already in a template stays.
    public StudioPropertyOption? WhenEmpty
    {
        get => Option(EmptyOptions, "empty");
        set => Choose("empty", value);
    }

    // Logo
    public StudioPropertyOption? Source
    {
        get => Option(SourceOptions, "source");
        set => Choose("source", value);
    }

    public StudioPropertyOption? Tint
    {
        get => Option(TintOptions, "tint");
        set => Choose("tint", value, nameof(IsTintSolid));
    }

    public bool IsTintSolid => _current["tint"] == "solid";

    public string TintColor
    {
        get => _current["tintColor"];
        set => Set("tintColor", value, nameof(TintPickerColor));
    }

    public string TintPickerColor
    {
        get => ColorPattern.IsMatch(TintColor) ? TintColor : "#FF000000";
        set => TintColor = value;
    }

    /// <summary>0–100.</summary>
    public string Opacity
    {
        get => _current["opacity"];
        set => Set("opacity", value);
    }

    /// <summary>“auto” or a du size in [16, 240].</summary>
    public string LogoSize
    {
        get => _current["logoSize"];
        set => Set("logoSize", value);
    }

    // Line
    public bool IsHorizontalRule => _current["direction"] == nameof(RuleDirection.Horizontal);
    public bool IsVerticalRule   => _current["direction"] == nameof(RuleDirection.Vertical);

    public CommunityToolkit.Mvvm.Input.RelayCommand SetHorizontalRuleCommand =>
        new(() => SetRuleDirection(RuleDirection.Horizontal));

    public CommunityToolkit.Mvvm.Input.RelayCommand SetVerticalRuleCommand =>
        new(() => SetRuleDirection(RuleDirection.Vertical));

    public void SetRuleDirection(RuleDirection direction) => Set("direction", direction.ToString(),
        nameof(IsHorizontalRule), nameof(IsVerticalRule));

    public string Length
    {
        get => _current["length"];
        set => Set("length", value);
    }

    public string Thickness
    {
        get => _current["thickness"];
        set => Set("thickness", value);
    }

    public string LineColor
    {
        get => _current["lineColor"];
        set => Set("lineColor", value, nameof(LinePickerColor));
    }

    public string LinePickerColor
    {
        get => ColorPattern.IsMatch(LineColor) ? LineColor : "#FF000000";
        set => LineColor = value;
    }

    /// <summary>The line follows the photo or the bar behind it; the panel leaves that as it is.</summary>
    public bool IsLineColorAutomatic =>
        _source is RuleNode { Foreground: AutoContrastForeground } && LineColor.Length == 0;

    // Text label
    public StudioPropertyOption? Label
    {
        get => Option(LabelOptions, "label");
        set => Choose("label", value, nameof(HasLabel));
    }

    public bool HasLabel => _current["label"] != "none";

    public string LabelText
    {
        get => _current["labelText"];
        set => Set("labelText", value);
    }

    private StudioPropertyOption? Option(IReadOnlyList<StudioPropertyOption> options, string name) =>
        options.FirstOrDefault(option => option.Value == _current[name]) ?? options.FirstOrDefault();

    private void Choose(string name, StudioPropertyOption? value, params string[] also)
    {
        if (value is not null)
        {
            Set(name, value.Value, also);
        }
    }

    private void Set(string name, string? value, params string[] also)
    {
        value = value?.Trim() ?? "";
        if (_current[name] == value)
        {
            return;
        }

        _current[name] = value;
        OnPropertyChanged(string.Empty);
        _ = also;
        _setInput(Key(name), value, _original[name]);
    }

    private static string Number(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    private static (string Mode, string Value) ReadAxis(AxisSize? axis) => axis switch
    {
        null or ContentAxisSize { Min: AbsoluteLength { Value: 0 }, Max: null } => (Content, ""),
        FixedAxisSize { Value: AbsoluteLength length, Min: AbsoluteLength { Value: 0 }, Max: null } => (Fixed,
            Number(length.Value)),
        FillAxisSize { Min: AbsoluteLength { Value: 0 }, Max: null, Weight: 1 } => (Fill, ""),
        _ => (Custom, ""),
    };

    private static Dictionary<string, string> Read(DesignNode node, InfoBar? bar = null)
    {
        var (widthMode, width)   = ReadAxis(node.Size?.Width);
        var (heightMode, height) = ReadAxis(node.Size?.Height);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["widthMode"]  = widthMode,
            ["width"]      = width,
            ["heightMode"] = heightMode,
            ["height"]     = height,
            ["empty"]      = node.EmptyBehavior.ToString(),
            ["source"]     = "",
            ["tint"]       = "none",
            ["tintColor"]  = "",
            ["opacity"]    = "100",
            ["logoSize"]   = "",
            ["direction"]  = nameof(RuleDirection.Horizontal),
            ["length"]     = "",
            ["thickness"]  = "",
            ["lineColor"]  = "",
            ["label"]      = "none",
            ["labelText"]  = "",
        };
        switch (node)
        {
            case LogoNode logo:
                fields["source"] = logo.Source switch
                {
                    AutoLogoSource => "auto",
                    RegisteredLogoSource registered => registered.AssetId,
                    _ => "none"
                };
                fields["tint"] = logo.Tint switch
                {
                    ForegroundGraphicTint => "foreground",
                    SolidGraphicTint => "solid",
                    _ => "none"
                };
                fields["tintColor"] = logo.Tint is SolidGraphicTint solid ? solid.Color : "";
                fields["opacity"]   = Number(Math.Round(logo.Opacity * 100, 2));
                fields["logoSize"]  = LogoSizePolicy.ReadDisplaySize(logo.Size);
                break;
            case RuleNode rule:
                fields["direction"] = rule.Direction.ToString();
                // A line's length is its size along its direction; its thickness is the stroke.
                fields["length"]    = rule.Direction == RuleDirection.Horizontal ? width : height;
                fields["thickness"] = Number(rule.StrokeWidth);
                fields["lineColor"] = rule.Foreground is SolidForeground color ? color.Color : "";
                break;
            case TextNode { Label: { } label }:
                fields["label"]     = label.Box == TextLabelBox.Outline ? "outline" : "plain";
                fields["labelText"] = label.Text;
                break;
        }

        ReadContainer(fields, node, bar);
        return fields;
    }

    /// <summary>Follows the published version of the same object, keeping this panel and its controls alive.</summary>
    internal bool TryRebase(DesignNode node, InfoBar? bar = null)
    {
        if ((bar is null) != (_bar is null) || bar is not null && bar.Id != _bar!.Id)
        {
            return false;
        }

        _bar = bar;
        if (node.NodeId != _source.NodeId || node.GetType() != _source.GetType())
        {
            return false;
        }

        _source = node;
        var published = Read(node, bar);
        foreach (var (name, value) in published)
        {
            // A number typed as "24.0" stays as typed while it means the published value.
            var typed = _current[name];
            _current[name] = double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                             && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) &&
                             a == b
                ? typed
                : value;
        }

        _original = new(_current, StringComparer.Ordinal);
        OnPropertyChanged(string.Empty);
        return true;
    }

    private bool Changed(params string[] names) => names.Any(name => _current[name] != _original[name]);

    private static double WholeDu(string text, string key, string message, bool allowZero = true) =>
        DuInputPolicy.TryParseWhole(text, out var value, allowZero)
            ? value
            : throw new StudioInputException(key, message);

    private static double StrokeDu(string text, string key, string message, bool allowZero = true) =>
        DuInputPolicy.TryParseStroke(text, out var value, allowZero)
            ? value
            : throw new StudioInputException(key, message);

    private static string Colour(string text)
    {
        if (!ColorPattern.IsMatch(text))
        {
            throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB.");
        }

        var color = text.ToUpperInvariant();
        return color.Length == 7 ? "#FF" + color[1..] : color;
    }

    private AxisSize Axis(string mode, string value, AxisSize? published) => _current[mode] switch
    {
        Content => new ContentAxisSize(),
        Fill => new FillAxisSize(),
        Fixed => new FixedAxisSize
        {
            Value = new AbsoluteLength(WholeDu(_current[value], "Studio_InvalidSize", "Enter a size of zero or more."))
        },
        _ => published ?? new ContentAxisSize(),
    };

    /// <summary>The node with the changed values written; untouched values stay as published.</summary>
    internal DesignNode BuildCandidate(DesignNode node)
    {
        if (!HasChanges)
        {
            return node;
        }

        if (Changed("widthMode", "width", "heightMode", "height") && node is not RuleNode and not LogoNode &&
            _bar is null)
        {
            var size = node.Size ?? new NodeSize();
            if (Changed("widthMode", "width"))
            {
                size = size with { Width = Axis("widthMode", "width", node.Size?.Width) };
            }

            if (Changed("heightMode", "height"))
            {
                size = size with { Height = Axis("heightMode", "height", node.Size?.Height) };
            }

            node = node with { Size = size };
        }

        if (Changed("empty"))
        {
            node = node with { EmptyBehavior = Enum.Parse<EmptyBehavior>(_current["empty"]) };
        }

        switch (node)
        {
            case LogoNode logo:
                if (Changed("source"))
                {
                    logo = logo with
                    {
                        Source = _current["source"] switch
                        {
                            "auto" => new AutoLogoSource(),
                            "none" => new NoLogoSource(),
                            var asset => new RegisteredLogoSource { AssetId = asset },
                        }
                    };
                }

                if (Changed("tint", "tintColor"))
                {
                    logo = logo with
                    {
                        Tint = _current["tint"] switch
                        {
                            "foreground" => new ForegroundGraphicTint(),
                            "solid" => new SolidGraphicTint
                            {
                                Color = Colour(_current["tintColor"].Length == 0
                                    ? "#FF000000"
                                    : _current["tintColor"])
                            },
                            _ => new NoGraphicTint(),
                        }
                    };
                }

                if (Changed("opacity"))
                {
                    if (!double.TryParse(_current["opacity"], NumberStyles.Float, CultureInfo.InvariantCulture,
                            out var percent) || !double.IsFinite(percent) || percent < 0 || percent > 100)
                    {
                        throw new StudioInputException("Studio_InvalidOpacity", "Enter an opacity from 0 to 100.");
                    }

                    logo = logo with { Opacity = percent / 100 };
                }

                if (Changed("logoSize"))
                {
                    var autoLabel = _localization.Get("Studio_LogoSizeAuto", "Auto");
                    if (!LogoSizePolicy.TryNormalize(_current["logoSize"], out var normalized, autoLabel))
                    {
                        throw new StudioInputException("Studio_InvalidLogoSize",
                            "Enter Auto or a Logo size between 16 and 240.");
                    }

                    logo = logo with { Size = LogoSizePolicy.CreateNodeSize(normalized) };
                }

                return logo;
            case RuleNode rule:
                if (Changed("direction", "length", "thickness"))
                {
                    var direction = Enum.Parse<RuleDirection>(_current["direction"]);
                    var thickness = StrokeDu(_current["thickness"], "Studio_InvalidThickness",
                        "Enter a thickness greater than zero.", allowZero: false);
                    var length = WholeDu(_current["length"], "Studio_InvalidLength", "Enter a length greater than zero.",
                        allowZero: false);
                    AxisSize Along(double value) => new FixedAxisSize { Value = new AbsoluteLength(value) };
                    rule = rule with
                    {
                        Direction = direction,
                        StrokeWidth = thickness,
                        Size = direction == RuleDirection.Horizontal
                            ? new NodeSize { Width = Along(length), Height    = Along(thickness) }
                            : new NodeSize { Width = Along(thickness), Height = Along(length) },
                    };
                }

                if (Changed("lineColor") && _current["lineColor"].Length != 0)
                {
                    rule = rule with { Foreground = new SolidForeground { Color = Colour(_current["lineColor"]) } };
                }

                return rule;
            case TextNode text when Changed("label", "labelText"):
                if (_current["label"] == "none")
                {
                    return text with { Label = null };
                }

                if (string.IsNullOrWhiteSpace(_current["labelText"]))
                {
                    throw new StudioInputException("Studio_InvalidLabel", "Enter the label's text, such as F or ISO.");
                }

                return text with
                {
                    Label = new TextLabel
                    {
                        Text = _current["labelText"],
                        Box  = _current["label"] == "outline" ? TextLabelBox.Outline : TextLabelBox.None,
                    }
                };
            case ContainerNode container:
                return BuildContainer(container);
            default:
                return node;
        }
    }
}
