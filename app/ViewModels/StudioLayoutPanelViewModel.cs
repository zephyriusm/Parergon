using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>One edge in the whole layout's diagram: what sits there, and a click to edit it.</summary>
public sealed record StudioLayoutEdge(FrameSide Side, string Title, string Summary, bool IsSelected, bool IsInfoBar, RelayCommand SelectCommand);

/// <summary>What the whole-layout panel asks the workspace to do: edits that add, remove or move info bars.</summary>
internal sealed record StudioLayoutActions(
    Action<FrameSide, string> SetEdgeKind,
    Action AddOverlay,
    Action<string> RemoveOverlay,
    Action<string, int> MoveOverlay,
    Action<string> EditBar);

/// <summary>
/// The whole layout: every outer size in one place, so borders and info bars can be judged together. Each
/// frame edge is none, a border or an info bar; a border has a thickness and colour, an info bar its thickness
/// (fitting its content between a minimum and maximum, or fixed) and its inset. Beside them sit the canvas
/// background, the photo's corner radius and the overlays; the minimum aspect ratio and formatting are under
/// “More”. Values are typed into fields and applied live like the object panel; adding or removing an info bar
/// is a structure edit of its own.
/// </summary>
public sealed partial class StudioLayoutPanelViewModel : ViewModelBase {
    public const string InputPrefix = "studio.layout.";
    public const string None = "none", Border = "border", InfoBar = "infoBar";
    public const string Content = "content", Fixed = "fixed", Custom = "custom";
    public const string Solid = "solid", Blurred = "blurred";
    private static readonly Regex ColorPattern = new("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant);
    private static readonly FrameSide[] Sides = [FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left];

    private readonly Action<string, string, string> _setInput;
    private readonly ILocalizationService _localization;
    private readonly StudioLayoutActions _actions;
    private readonly Func<string, string> _barName;
    private TemplateDefinition _definition;
    private Dictionary<string, string> _original;
    private readonly Dictionary<string, string> _current;
    private FrameSide _side;
    private bool _sameBorders;

    internal StudioLayoutPanelViewModel(TemplateDefinition definition, Func<string, string> barName, StudioLayoutActions actions,
        Action<string, string, string> setInput, IReadOnlyDictionary<string, string>? inputs, ILocalizationService localization,
        FrameSide side, string? overlayId, bool? sameBorders) {
        _definition = definition;
        _barName = barName;
        _actions = actions;
        _setInput = setInput;
        _localization = localization;
        _original = Read(definition);
        _current = new(_original, StringComparer.Ordinal);
        if (inputs is not null) {
            foreach (var name in _original.Keys) {
                if (inputs.TryGetValue(InputPrefix + name, out var buffered)) _current[name] = buffered;
            }
        }
        _side = side;
        _selectedOverlay = definition.Overlays.Any(overlay => overlay.Id == overlayId) ? overlayId : definition.Overlays.FirstOrDefault()?.Id;
        _sameBorders = sameBorders ?? BordersMatch();
        string T(string key, string fallback) => localization.Get(key, fallback);
        BarModeOptions = [new(Content, T("Studio_BarFitContent", "Fits content")), new(Fixed, T("Studio_SizeFixed", "Fixed"))];
        CustomBarModeOptions = [.. BarModeOptions, new(Custom, T("Studio_SizeCustom", "Defined in the template file"))];
        BackgroundOptions = [new(Solid, T("Studio_BackgroundSolid", "Colour")), new(Blurred, T("Studio_BackgroundBlurred", "Blurred photo"))];
        ExpansionOptions = [new(nameof(WidthExpansionSide.Left), T("Studio_ExpandLeft", "Add width on the left")),
            new(nameof(WidthExpansionSide.Right), T("Studio_ExpandRight", "Add width on the right"))];
        LocaleOptions = [new("invariant", T("Studio_LocaleInvariant", "Neutral")), new("zh-CN", "中文"), new("en-US", "English")];
        if (LocaleOptions.All(option => option.Value != _current["locale"])) LocaleOptions = [.. LocaleOptions, new(_current["locale"], _current["locale"])];
        MissingOptions = [new("hideSegment", T("StudioType_HideSegmentPolicy", "Hide that part")), new("hideNode", T("StudioType_HideNodePolicy", "Hide the object")),
            new("fallback", T("StudioType_FallbackTextPolicy", "Show other text"))];
        InitializeOverlayOptions();
        SetNoneCommand = new RelayCommand(() => SetKind(None));
        SetBorderCommand = new RelayCommand(() => SetKind(Border));
        SetInfoBarCommand = new RelayCommand(() => SetKind(InfoBar));
        EditBarCommand = new RelayCommand(() => { if (EdgeBar is { } bar) _actions.EditBar(bar.Id); }, () => EdgeBar is not null);
        AddOverlayCommand = new RelayCommand(() => _actions.AddOverlay());
    }

    public bool HasChanges => _original.Any(item => _current[item.Key] != item.Value);
    /// <summary>The edge being edited below the diagram.</summary>
    public FrameSide SelectedSide => _side;
    public StudioLayoutEdge TopEdge => Edge(FrameSide.Top);
    public StudioLayoutEdge RightEdge => Edge(FrameSide.Right);
    public StudioLayoutEdge BottomEdge => Edge(FrameSide.Bottom);
    public StudioLayoutEdge LeftEdge => Edge(FrameSide.Left);
    public string SelectedSideTitle => string.Format(_localization.Culture, Text("Studio_EdgeTitle", "{0} edge"), SideText(_side));

    // What the selected edge is.
    public string Kind => _original[S("kind")];
    public bool IsNone => Kind == None;
    public bool IsBorder => Kind == Border;
    public bool IsInfoBar => Kind == InfoBar;
    public RelayCommand SetNoneCommand { get; }
    public RelayCommand SetBorderCommand { get; }
    public RelayCommand SetInfoBarCommand { get; }

    // A border edge.
    public string BorderThickness { get => _current[S("borderThickness")]; set => SetBorder("borderThickness", value); }
    public string BorderColor { get => _current[S("borderColor")]; set => SetBorder("borderColor", value); }
    public string BorderPickerColor { get => ColorPattern.IsMatch(BorderColor) ? BorderColor : "#FFFFFFFF"; set => BorderColor = value; }
    public bool IsBorderThicknessCustom => _original[S("borderCustom")] == "true";
    public bool CanEditBorderThickness => !IsBorderThicknessCustom;
    /// <summary>The border edges share one thickness and colour; changing one changes them all.</summary>
    public bool SameBorders {
        get => _sameBorders;
        set {
            if (!SetProperty(ref _sameBorders, value) || !value || !IsBorder) return;
            // Turning it on makes the other borders match the edge being edited.
            SetBorder("borderThickness", BorderThickness);
            SetBorder("borderColor", BorderColor);
        }
    }
    public bool HasSeveralBorders => Sides.Count(side => _original[S(side, "kind")] == Border) > 1;

    // An info bar edge.
    public IReadOnlyList<StudioPropertyOption> BarModeOptions { get; }
    public IReadOnlyList<StudioPropertyOption> CustomBarModeOptions { get; }
    public IReadOnlyList<StudioPropertyOption> BarModes => IsBarCustom ? CustomBarModeOptions : BarModeOptions;
    public StudioPropertyOption? BarMode { get => Option(BarModes, S("barMode")); set { if (value is not null && value.Value != Custom) Set(S("barMode"), value.Value); } }
    public bool IsBarContent => _current[S("barMode")] == Content;
    public bool IsBarFixed => _current[S("barMode")] == Fixed;
    public bool IsBarCustom => _original[S("barMode")] == Custom;
    public string BarMin { get => _current[S("barMin")]; set => Set(S("barMin"), value); }
    /// <summary>Empty sets no maximum.</summary>
    public string BarMax { get => _current[S("barMax")]; set => Set(S("barMax"), value); }
    public string BarValue { get => _current[S("barValue")]; set => Set(S("barValue"), value); }
    public string InsetX { get => _current[S("insetX")]; set => Set(S("insetX"), value); }
    public string InsetY { get => _current[S("insetY")]; set => Set(S("insetY"), value); }
    public bool IsInsetCustom => _original[S("insetCustom")] == "true";
    public bool CanEditInset => !IsInsetCustom;
    /// <summary>A side bar may run past the top and bottom borders to the canvas edges.</summary>
    public bool CanSpan => _side is FrameSide.Left or FrameSide.Right;
    public bool SpansCanvas { get => _current[S("span")] == nameof(PlacementSpan.Canvas); set => Set(S("span"), value ? nameof(PlacementSpan.Canvas) : nameof(PlacementSpan.Photo)); }
    public bool CollapsesWhenEmpty { get => _current[S("collapse")] == "true"; set => Set(S("collapse"), value ? "true" : "false"); }
    public RelayCommand EditBarCommand { get; }

    // The canvas.
    public IReadOnlyList<StudioPropertyOption> BackgroundOptions { get; }
    public StudioPropertyOption? Background { get => Option(BackgroundOptions, "background"); set { if (value is not null) Set("background", value.Value); } }
    public bool IsBackgroundSolid => _current["background"] == Solid;
    public string BackgroundColor { get => _current["backgroundColor"]; set => Set("backgroundColor", value); }
    public string BackgroundPickerColor { get => ColorPattern.IsMatch(BackgroundColor) ? BackgroundColor : "#FFFFFFFF"; set => BackgroundColor = value; }
    public string PhotoRadius { get => _current["photoRadius"]; set => Set("photoRadius", value); }

    // More.
    /// <summary>Width ÷ height the canvas never goes below; empty sets none.</summary>
    public string MinimumAspectRatio { get => _current["minAspect"]; set => Set("minAspect", value); }
    public IReadOnlyList<StudioPropertyOption> ExpansionOptions { get; }
    public StudioPropertyOption? Expansion { get => Option(ExpansionOptions, "expansion"); set { if (value is not null) Set("expansion", value.Value); } }
    public IReadOnlyList<StudioPropertyOption> LocaleOptions { get; }
    public StudioPropertyOption? Locale { get => Option(LocaleOptions, "locale"); set { if (value is not null) Set("locale", value.Value); } }
    public bool CameraModelSymbols { get => _current["symbols"] == "true"; set => Set("symbols", value ? "true" : "false"); }
    public IReadOnlyList<StudioPropertyOption> MissingOptions { get; }
    public StudioPropertyOption? Missing { get => Option(MissingOptions, "missing"); set { if (value is not null) Set("missing", value.Value); } }
    public bool IsMissingFallback => _current["missing"] == "fallback";
    public string MissingText { get => _current["missingText"]; set => Set("missingText", value); }

    private FrameEdge EdgeOf(FrameSide side) => _definition.Frame.Edge(side);
    private FrameInfoBar? EdgeBar => (EdgeOf(_side) as InfoBarFrameEdge)?.Bar;

    private StudioLayoutEdge Edge(FrameSide side) {
        var summary = _current[S(side, "kind")] switch {
            Border => Text("StudioType_BorderFrameEdge", "Border") + " " + (_current[S(side, "borderThickness")] is { Length: > 0 } thickness ? thickness : "…"),
            InfoBar => Text("Studio_GroupInfoBar", "Info bar") + " · " + BarSummary(side),
            _ => Text("Studio_EdgeNone", "None"),
        };
        return new(side, SideText(side), summary, side == _side, _current[S(side, "kind")] == InfoBar,
            new RelayCommand(() => SelectSide(side)));
    }

    private string BarSummary(FrameSide side) => _current[S(side, "barMode")] switch {
        Fixed => _current[S(side, "barValue")],
        Content => _current[S(side, "barMin")] + "–" + (_current[S(side, "barMax")] is { Length: > 0 } max ? max : "∞"),
        _ => Text("Studio_SizeCustom", "Defined in the template file"),
    };

    internal void SelectSide(FrameSide side) {
        if (_side == side) return;
        _side = side;
        OnPropertyChanged(string.Empty);
        NotifyCommands();
    }

    private void SetKind(string kind) {
        if (Kind == kind) return;
        _actions.SetEdgeKind(_side, kind);
    }

    /// <summary>A border value; with all borders the same, every border edge takes it.</summary>
    private void SetBorder(string field, string? value) {
        if (!IsBorder) return;
        foreach (var side in _sameBorders ? Sides.Where(side => _original[S(side, "kind")] == Border) : [_side]) {
            if (field == "borderThickness" && _original[S(side, "borderCustom")] == "true") continue;
            Set(S(side, field), value);
        }
    }

    private bool BordersMatch() {
        var borders = Sides.Where(side => _original[S(side, "kind")] == Border).ToArray();
        return borders.Length > 1 && borders.All(side => _original[S(side, "borderThickness")] == _original[S(borders[0], "borderThickness")]
            && _original[S(side, "borderColor")] == _original[S(borders[0], "borderColor")]);
    }

    private string S(string field) => S(_side, field);
    private static string S(FrameSide side, string field) => side.ToString().ToLowerInvariant() + "." + field;

    private StudioPropertyOption? Option(IReadOnlyList<StudioPropertyOption> options, string name) =>
        options.FirstOrDefault(option => option.Value == _current[name]) ?? options.FirstOrDefault();

    private void Set(string name, string? value) {
        value = value?.Trim() ?? "";
        if (_current[name] == value) return;
        _current[name] = value;
        OnPropertyChanged(string.Empty);
        _setInput(InputPrefix + name, value, _original[name]);
    }

    private void NotifyCommands() {
        foreach (var command in new[] { SetNoneCommand, SetBorderCommand, SetInfoBarCommand, EditBarCommand }) command.NotifyCanExecuteChanged();
    }

    private string SideText(FrameSide side) => Text("StudioEnum_FrameSide_" + side, side.ToString());
    private string Text(string key, string fallback) => _localization.Get(key, fallback);
    private static string Number(double value) => value.ToString("G", CultureInfo.InvariantCulture);

    private static Dictionary<string, string> Read(TemplateDefinition definition) {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var side in Sides) {
            void F(string name, string value) => fields[S(side, name)] = value;
            var edge = definition.Frame.Edge(side);
            F("kind", edge switch { BorderFrameEdge => Border, InfoBarFrameEdge => InfoBar, _ => None });
            F("borderThickness", edge is BorderFrameEdge { Thickness: AbsoluteLength thickness } ? Number(thickness.Value) : "");
            F("borderCustom", edge is BorderFrameEdge { Thickness: not AbsoluteLength } ? "true" : "false");
            F("borderColor", (edge as BorderFrameEdge)?.Color ?? "");
            var bar = (edge as InfoBarFrameEdge)?.Bar;
            var (mode, min, max, value) = ReadBarSize(bar?.Thickness);
            F("barMode", mode);
            F("barMin", min);
            F("barMax", max);
            F("barValue", value);
            ReadInset(bar?.Inset, (name, text) => F(name, text));
            F("span", (bar?.Span ?? PlacementSpan.Photo).ToString());
            F("collapse", bar?.EmptyBehavior == EmptyBehavior.Collapse ? "true" : "false");
        }
        fields["background"] = definition.Background is BlurredPhotoBackground ? Blurred : Solid;
        fields["backgroundColor"] = (definition.Background as SolidBackground)?.Color ?? "";
        fields["photoRadius"] = Number(definition.Canvas.PhotoCornerRadius);
        fields["minAspect"] = definition.Canvas.MinimumAspectRatio is { } ratio ? Number(ratio) : "";
        fields["expansion"] = definition.Canvas.WidthExpansionSide.ToString();
        fields["locale"] = definition.Formatting.Locale;
        fields["symbols"] = definition.Formatting.CameraModelSymbols ? "true" : "false";
        fields["missing"] = definition.Formatting.OnMissing switch { HideNodePolicy => "hideNode", FallbackTextPolicy => "fallback", _ => "hideSegment" };
        fields["missingText"] = (definition.Formatting.OnMissing as FallbackTextPolicy)?.Text ?? "—";
        ReadOverlays(definition, fields);
        return fields;
    }

    /// <summary>A size this panel edits: fitting content between plain minimum and maximum, or a plain fixed value.</summary>
    private static (string Mode, string Min, string Max, string Value) ReadBarSize(AxisSize? size) => size switch {
        null => (Content, "0", "", ""),
        ContentAxisSize { Min: AbsoluteLength min, Max: null or AbsoluteLength } content
            => (Content, Number(min.Value), content.Max is AbsoluteLength max ? Number(max.Value) : "", ""),
        FixedAxisSize { Value: AbsoluteLength value, Min: AbsoluteLength { Value: 0 }, Max: null } => (Fixed, "0", "", Number(value.Value)),
        _ => (Custom, "", "", ""),
    };

    /// <summary>Left and right, top and bottom; a bar whose four sides differ is changed in the template file.</summary>
    private static void ReadInset(Insets? inset, Action<string, string> write) {
        inset ??= new Insets();
        var symmetric = inset.Left == inset.Right && inset.Top == inset.Bottom;
        write("insetX", symmetric ? Number(inset.Left) : "");
        write("insetY", symmetric ? Number(inset.Top) : "");
        write("insetCustom", symmetric ? "false" : "true");
    }

    private bool Changed(params string[] names) => names.Any(name => _current[name] != _original[name]);

    private static double Du(string text, string key, string message, bool allowZero = true) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && (allowZero ? value >= 0 : value > 0)
            ? value : throw new StudioInputException(key, message);

    private static string Colour(string text) {
        if (!ColorPattern.IsMatch(text)) throw new StudioInputException("Studio_InvalidColor", "Enter a colour as #RRGGBB.");
        var color = text.ToUpperInvariant();
        return color.Length == 7 ? "#FF" + color[1..] : color;
    }

    /// <summary>The definition with the changed values written; untouched values stay as published.</summary>
    internal TemplateDefinition BuildCandidate(TemplateDefinition definition) {
        if (!HasChanges) return definition;
        var frame = definition.Frame;
        foreach (var side in Sides) {
            string C(string name) => _current[S(side, name)];
            bool Moved(params string[] names) => Changed([.. names.Select(name => S(side, name))]);
            switch (frame.Edge(side)) {
                case BorderFrameEdge border when Moved("borderThickness", "borderColor"):
                    frame = frame.WithEdge(side, border with {
                        Thickness = _original[S(side, "borderCustom")] == "true" ? border.Thickness
                            : new AbsoluteLength(Du(C("borderThickness"), "Studio_InvalidFrameThickness", "Enter a border thickness of zero or more.")),
                        Color = Colour(C("borderColor")),
                    });
                    break;
                case InfoBarFrameEdge { Bar: { } bar } when Moved("barMode", "barMin", "barMax", "barValue", "insetX", "insetY", "span", "collapse"):
                    var thickness = bar.Thickness;
                    if (Moved("barMode", "barMin", "barMax", "barValue") && C("barMode") != Custom) {
                        thickness = BarSize(C("barMode"), C("barMin"), C("barMax"), C("barValue"));
                    }
                    var inset = bar.Inset;
                    if (Moved("insetX", "insetY") && _original[S(side, "insetCustom")] != "true") {
                        var x = Du(C("insetX"), "Studio_InvalidInset", "Enter an inset of zero or more.");
                        var y = Du(C("insetY"), "Studio_InvalidInset", "Enter an inset of zero or more.");
                        inset = new Insets { Left = x, Right = x, Top = y, Bottom = y };
                    }
                    frame = frame.WithEdge(side, new InfoBarFrameEdge { Bar = bar with {
                        Thickness = thickness, Inset = inset,
                        Span = side is FrameSide.Left or FrameSide.Right ? Enum.Parse<PlacementSpan>(C("span")) : bar.Span,
                        EmptyBehavior = C("collapse") == "true" ? EmptyBehavior.Collapse : EmptyBehavior.Keep,
                    } });
                    break;
            }
        }
        definition = definition with { Frame = frame };
        if (Changed("background", "backgroundColor")) {
            definition = definition with { Background = _current["background"] == Blurred
                ? definition.Background as BlurredPhotoBackground ?? new BlurredPhotoBackground()
                : new SolidBackground { Color = Colour(_current["backgroundColor"].Length == 0 ? "#FFFFFFFF" : _current["backgroundColor"]) } };
        }
        if (Changed("photoRadius", "minAspect", "expansion")) {
            definition = definition with { Canvas = definition.Canvas with {
                PhotoCornerRadius = Du(_current["photoRadius"], "Studio_InvalidPhotoRadius", "Enter a corner radius of zero or more."),
                MinimumAspectRatio = _current["minAspect"].Length == 0 ? null
                    : Du(_current["minAspect"], "Studio_InvalidAspectRatio", "Enter a width ÷ height greater than zero, or leave it empty.", allowZero: false),
                WidthExpansionSide = Enum.Parse<WidthExpansionSide>(_current["expansion"]),
            } };
        }
        if (Changed("locale", "symbols", "missing", "missingText")) {
            definition = definition with { Formatting = definition.Formatting with {
                Locale = _current["locale"],
                CameraModelSymbols = _current["symbols"] == "true",
                OnMissing = _current["missing"] switch {
                    "hideNode" => new HideNodePolicy(),
                    "fallback" => new FallbackTextPolicy { Text = _current["missingText"] },
                    _ => new HideSegmentPolicy(),
                },
            } };
        }
        return BuildOverlays(definition);
    }

    private static AxisSize BarSize(string mode, string min, string max, string value) {
        if (mode == Fixed) return new FixedAxisSize { Value = new AbsoluteLength(Du(value, "Studio_InvalidBarSize", "Enter a thickness greater than zero.", allowZero: false)) };
        var low = Du(min.Length == 0 ? "0" : min, "Studio_InvalidBarSize", "Enter a minimum of zero or more.");
        double? high = max.Length == 0 ? null : Du(max, "Studio_InvalidBarMax", "Enter a maximum of zero or more, or leave it empty.");
        if (high < low) throw new StudioInputException("Studio_InvalidBarMax", "The maximum cannot be smaller than the minimum.");
        return new ContentAxisSize { Min = new AbsoluteLength(low), Max = high is { } top ? new AbsoluteLength(top) : null };
    }

    /// <summary>Follows the published definition, keeping this panel and its controls alive.</summary>
    internal bool TryRebase(TemplateDefinition definition) {
        var published = Read(definition);
        if (!published.Keys.ToHashSet().SetEquals(_original.Keys)) return false;
        _definition = definition;
        foreach (var (name, value) in published) {
            // A number typed as "24.0" stays as typed while it means the published value.
            var typed = _current[name];
            _current[name] = double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && a == b ? typed : value;
        }
        _original = new(_current, StringComparer.Ordinal);
        RebuildOverlayRows();
        OnPropertyChanged(string.Empty);
        NotifyCommands();
        return true;
    }
}
