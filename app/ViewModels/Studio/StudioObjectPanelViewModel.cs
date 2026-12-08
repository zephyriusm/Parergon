using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// The short panel for one selected object: the values an author sets for its kind. A logo has its
/// source, tint, opacity and size; a text its label; a container its arrangement, separator and optional box
/// style. Values that this panel cannot express stay untouched in the template definition.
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
    private          DesignNode                     _source;
    private          Dictionary<string, string>     _original;
    private readonly Dictionary<string, string>     _current;

    internal StudioObjectPanelViewModel(DesignNode source, IReadOnlyList<StudioPropertyOption> logos,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs,
        ILocalizationService localization,
        InfoBar? bar = null)
    {
        _bar          = bar;
        _source       = source;
        _setInput     = setInput;
        _localization = localization;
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

        _boxStyleExpanded = CanShowBoxStyle && HasActiveBoxStyle;

        string T(string key, string fallback) => localization.Get(key, fallback);
        SourceOptions =
        [
            new("auto", T("Studio_LogoAuto", "Automatic (by camera make)")), new("none", T("Studio_LogoNone", "None")),
            .. logos
        ];
        AutoPreferOptions =
        [
            new("symbol", T("Studio_LogoPreferSymbol", "Symbol first")),
            new("wordmark", T("Studio_LogoPreferWordmark", "Wordmark first"))
        ];
        AutoFallbackOptions =
        [
            new("otherKind", T("Studio_LogoFallbackOtherKind", "Other brand form")),
            new("text", T("Studio_LogoFallbackText", "Camera make text")),
            new("hide", T("Studio_LogoFallbackHide", "Hide"))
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
        SetLabelNoneCommand     = new RelayCommand(() => Set("label", "none"));
        SetLabelPlainCommand    = new RelayCommand(() => Set("label", "plain"));
        SetLabelOutlineCommand  = new RelayCommand(() => Set("label", "outline"));
        SetSeparatorNoneCommand = new RelayCommand(() => Set("separator", None));
        SetSeparatorLineCommand = new RelayCommand(() => Set("separator", Line));
        SetSeparatorCrossCommand = new RelayCommand(() => Set("separator", Cross));
        SetSeparatorDotCommand   = new RelayCommand(() => Set("separator", Dot));
        SetSeparatorGlyphCommand = new RelayCommand(() => Set("separator", Glyph));
        AddBoxStyleCommand       = new RelayCommand(AddBoxStyle);
        RemoveBoxStyleCommand    = new RelayCommand(RemoveBoxStyle);
        InitializeContainerOptions(localization);
    }

    private string Key(string name) => InputPrefix + _source.NodeId + "." + name;
    public bool IsLogo => _source is LogoNode;
    public bool IsText => _source is TextNode;

    public bool HasChanges => _original.Any(item => _current[item.Key] != item.Value);

    public IReadOnlyList<StudioPropertyOption> SourceOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> AutoPreferOptions
    {
        get;
    }

    public IReadOnlyList<StudioPropertyOption> AutoFallbackOptions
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

    // Logo
    public bool IsAutoLogoSource => IsLogo && _current["source"] == "auto";

    public StudioPropertyOption? Source
    {
        get => Option(SourceOptions, "source");
        set => Choose("source", value, nameof(IsAutoLogoSource));
    }

    public StudioPropertyOption? AutoPrefer
    {
        get => Option(AutoPreferOptions, "autoPrefer");
        set => Choose("autoPrefer", value);
    }

    public StudioPropertyOption? AutoFallback
    {
        get => Option(AutoFallbackOptions, "autoFallback");
        set => Choose("autoFallback", value);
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

    // Text label
    public StudioPropertyOption? Label
    {
        get => Option(LabelOptions, "label");
        set => Choose("label", value, nameof(HasLabel));
    }

    public bool HasLabel       => _current["label"] != "none";
    public bool IsLabelNone    => _current["label"] == "none";
    public bool IsLabelPlain   => _current["label"] == "plain";
    public bool IsLabelOutline => _current["label"] == "outline";

    public RelayCommand SetLabelNoneCommand
    {
        get;
    }

    public RelayCommand SetLabelPlainCommand
    {
        get;
    }

    public RelayCommand SetLabelOutlineCommand
    {
        get;
    }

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

    private static Dictionary<string, string> Read(DesignNode node, InfoBar? bar = null)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["source"]       = "",
            ["autoPrefer"]   = "symbol",
            ["autoFallback"] = "otherKind",
            ["tint"]         = "none",
            ["tintColor"]    = "",
            ["opacity"]      = "100",
            ["logoSize"]     = "",
            ["label"]        = "none",
            ["labelText"]    = "",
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
                if (logo.Source is AutoLogoSource auto)
                {
                    fields["autoPrefer"] = auto.Prefer == LogoPreference.Wordmark ? "wordmark" : "symbol";
                    fields["autoFallback"] = auto.Fallback switch
                    {
                        AutoLogoFallback.Text => "text",
                        AutoLogoFallback.Hide => "hide",
                        _ => "otherKind",
                    };
                }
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
        if (CanShowBoxStyle && HasActiveBoxStyle)
        {
            _boxStyleExpanded = true;
        }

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

    private static double PercentageRatio(string text, string key, string message) =>
        DuInputPolicy.TryParsePercentage(text, out var percent, allowZero: false)
            ? Math.Round(percent / 100.0, 4)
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

    /// <summary>The node with the changed values written; untouched values stay as published.</summary>
    internal DesignNode BuildCandidate(DesignNode node)
    {
        if (!HasChanges)
        {
            return node;
        }

        switch (node)
        {
            case LogoNode logo:
                if (Changed("source", "autoPrefer", "autoFallback"))
                {
                    logo = logo with
                    {
                        Source = _current["source"] switch
                        {
                            "auto" => new AutoLogoSource
                            {
                                Prefer = _current["autoPrefer"] == "wordmark"
                                    ? LogoPreference.Wordmark
                                    : LogoPreference.Symbol,
                                Fallback = _current["autoFallback"] switch
                                {
                                    "text" => AutoLogoFallback.Text,
                                    "hide" => AutoLogoFallback.Hide,
                                    _ => AutoLogoFallback.OtherKind,
                                },
                            },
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
            case TextNode text when Changed("label", "labelText"):
                if (_current["label"] == "none")
                {
                    return text with { Label = null };
                }

                if (_current["labelText"].Any(char.IsControl))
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
