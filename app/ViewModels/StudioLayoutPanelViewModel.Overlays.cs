using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>One overlay in the whole layout's list, in paint order (later ones on top).</summary>
public sealed record StudioLayoutOverlay(string Id, string Name, string Summary, bool IsSelected,
    RelayCommand SelectCommand, RelayCommand MoveUpCommand, RelayCommand MoveDownCommand, RelayCommand RemoveCommand);

/// <summary>
/// The overlays: info bars drawn over the photo, the canvas or a frame bar. The list adds, removes and reorders
/// them; the selected one is placed by what it is measured against, its anchor and an offset, and sized to its
/// content or fixed.
/// </summary>
public sealed partial class StudioLayoutPanelViewModel {
    private string? _selectedOverlay;
    private IReadOnlyList<StudioLayoutOverlay> _overlayRows = [];

    public IReadOnlyList<StudioLayoutOverlay> Overlays => _overlayRows;
    public bool HasOverlays => _overlayRows.Count != 0;
    public bool HasSelectedOverlay => _selectedOverlay is not null && _current.ContainsKey(O("reference"));
    public RelayCommand AddOverlayCommand { get; }
    public RelayCommand EditOverlayCommand { get; private set; } = null!;
    public string SelectedOverlayName => _selectedOverlay is { } id ? _barName(id) : "";

    public IReadOnlyList<StudioPropertyOption> ReferenceOptions { get; private set; } = [];
    public IReadOnlyList<StudioPropertyOption> AnchorOptions { get; private set; } = [];
    public IReadOnlyList<StudioPropertyOption> SizeModeOptions { get; private set; } = [];
    public IReadOnlyList<StudioPropertyOption> CustomSizeModeOptions { get; private set; } = [];
    public IReadOnlyList<StudioPropertyOption> ClipOptions { get; private set; } = [];

    public StudioPropertyOption? OverlayReference { get => OverlayOption(ReferenceOptions, "reference"); set => SetOverlay("reference", value?.Value); }
    public StudioPropertyOption? OverlayAnchor { get => OverlayOption(AnchorOptions, "anchor"); set => SetOverlay("anchor", value?.Value); }
    public string OverlayOffsetX { get => OverlayField("offsetX"); set => SetOverlay("offsetX", value); }
    public string OverlayOffsetY { get => OverlayField("offsetY"); set => SetOverlay("offsetY", value); }
    public bool CanEditOverlayOffset => HasSelectedOverlay && _original[O("offsetCustom")] != "true";
    public IReadOnlyList<StudioPropertyOption> OverlayWidthModes => OverlayOriginal("widthMode") == Custom ? CustomSizeModeOptions : SizeModeOptions;
    public IReadOnlyList<StudioPropertyOption> OverlayHeightModes => OverlayOriginal("heightMode") == Custom ? CustomSizeModeOptions : SizeModeOptions;
    public StudioPropertyOption? OverlayWidthMode { get => OverlayOption(OverlayWidthModes, "widthMode"); set { if (value?.Value != Custom) SetOverlay("widthMode", value?.Value); } }
    public StudioPropertyOption? OverlayHeightMode { get => OverlayOption(OverlayHeightModes, "heightMode"); set { if (value?.Value != Custom) SetOverlay("heightMode", value?.Value); } }
    public bool IsOverlayWidthFixed => OverlayField("widthMode") == Fixed;
    public bool IsOverlayHeightFixed => OverlayField("heightMode") == Fixed;
    public string OverlayWidth { get => OverlayField("width"); set => SetOverlay("width", value); }
    public string OverlayHeight { get => OverlayField("height"); set => SetOverlay("height", value); }
    public string OverlayInsetX { get => OverlayField("insetX"); set => SetOverlay("insetX", value); }
    public string OverlayInsetY { get => OverlayField("insetY"); set => SetOverlay("insetY", value); }
    public bool CanEditOverlayInset => HasSelectedOverlay && _original[O("insetCustom")] != "true";
    public StudioPropertyOption? OverlayClip { get => OverlayOption(ClipOptions, "clip"); set => SetOverlay("clip", value?.Value); }
    public bool OverlayCollapsesWhenEmpty { get => OverlayField("collapse") == "true"; set => SetOverlay("collapse", value ? "true" : "false"); }

    private void InitializeOverlayOptions() {
        string T(string key, string fallback) => _localization.Get(key, fallback);
        AnchorOptions = [.. Enum.GetNames<OverlayAnchor>().Select(name => new StudioPropertyOption(name, T("StudioEnum_OverlayAnchor_" + name, name)))];
        SizeModeOptions = [new(Content, T("Studio_SizeContent", "Fit content")), new(Fixed, T("Studio_SizeFixed", "Fixed"))];
        CustomSizeModeOptions = [.. SizeModeOptions, new(Custom, T("Studio_SizeCustom", "Defined in the template file"))];
        ClipOptions = [new("Canvas", T("Studio_ClipCanvas", "Cut off at the canvas edge")),
            new("Reference", T("Studio_ClipReference", "Cut off at what it is placed on"))];
        EditOverlayCommand = new RelayCommand(() => { if (_selectedOverlay is { } id) _actions.EditBar(id); }, () => _selectedOverlay is not null);
        RebuildOverlayRows();
    }

    /// <summary>What an overlay can be placed on: the photo, the canvas, or the info bar on a frame edge.</summary>
    private void RebuildReferenceOptions() {
        string T(string key, string fallback) => _localization.Get(key, fallback);
        ReferenceOptions = [new("photo", T("StudioType_PhotoOverlayReference", "Photo")), new("canvas", T("StudioType_CanvasOverlayReference", "Canvas")),
            .. Sides.Where(side => _definition.Frame.Edge(side) is InfoBarFrameEdge)
                .Select(side => new StudioPropertyOption(side.ToString(), SideText(side) + " · " + T("Studio_GroupInfoBar", "Info bar")))];
    }

    private void RebuildOverlayRows() {
        RebuildReferenceOptions();
        if (_selectedOverlay is not null && _definition.Overlays.All(overlay => overlay.Id != _selectedOverlay)) _selectedOverlay = _definition.Overlays.FirstOrDefault()?.Id;
        var count = _definition.Overlays.Length;
        _overlayRows = [.. _definition.Overlays.Select((overlay, index) => {
            var id = overlay.Id;
            var reference = ReferenceOptions.FirstOrDefault(option => option.Value == _original["overlay." + id + ".reference"])?.Label ?? "";
            var anchor = AnchorOptions.FirstOrDefault(option => option.Value == _original["overlay." + id + ".anchor"])?.Label ?? "";
            return new StudioLayoutOverlay(id, _barName(id), reference + " · " + anchor, id == _selectedOverlay,
                new RelayCommand(() => SelectOverlay(id)),
                new RelayCommand(() => _actions.MoveOverlay(id, index - 1), () => index > 0),
                new RelayCommand(() => _actions.MoveOverlay(id, index + 1), () => index < count - 1),
                new RelayCommand(() => _actions.RemoveOverlay(id)));
        })];
        EditOverlayCommand?.NotifyCanExecuteChanged();
    }

    internal string? SelectedOverlayId => _selectedOverlay;

    internal void SelectOverlay(string id) {
        if (_selectedOverlay == id) return;
        _selectedOverlay = id;
        RebuildOverlayRows();
        OnPropertyChanged(string.Empty);
    }

    private string O(string field) => "overlay." + _selectedOverlay + "." + field;
    private string OverlayField(string field) => HasSelectedOverlay ? _current[O(field)] : "";
    private string OverlayOriginal(string field) => HasSelectedOverlay ? _original[O(field)] : "";
    private StudioPropertyOption? OverlayOption(IReadOnlyList<StudioPropertyOption> options, string field) =>
        HasSelectedOverlay ? options.FirstOrDefault(option => option.Value == _current[O(field)]) ?? options.FirstOrDefault() : null;
    private void SetOverlay(string field, string? value) {
        if (HasSelectedOverlay && value is not null) Set(O(field), value);
    }

    private static void ReadOverlays(TemplateDefinition definition, Dictionary<string, string> fields) {
        foreach (var overlay in definition.Overlays) {
            void F(string name, string value) => fields["overlay." + overlay.Id + "." + name] = value;
            F("reference", overlay.Reference switch {
                CanvasOverlayReference => "canvas",
                FrameSideOverlayReference frame => frame.Side.ToString(),
                _ => "photo",
            });
            F("anchor", overlay.Anchor.ToString());
            var plain = overlay.Offset.X is AbsoluteLength && overlay.Offset.Y is AbsoluteLength;
            F("offsetX", overlay.Offset.X is AbsoluteLength x ? Number(x.Value) : "");
            F("offsetY", overlay.Offset.Y is AbsoluteLength y ? Number(y.Value) : "");
            F("offsetCustom", plain ? "false" : "true");
            var (widthMode, width) = ReadOverlaySize(overlay.Width);
            var (heightMode, height) = ReadOverlaySize(overlay.Height);
            F("widthMode", widthMode);
            F("width", width);
            F("heightMode", heightMode);
            F("height", height);
            ReadInset(overlay.Inset, F);
            F("clip", overlay.Clip.ToString());
            F("collapse", overlay.EmptyBehavior == EmptyBehavior.Collapse ? "true" : "false");
        }
    }

    private static (string Mode, string Value) ReadOverlaySize(AxisSize size) => size switch {
        ContentAxisSize { Min: AbsoluteLength { Value: 0 }, Max: null } => (Content, ""),
        FixedAxisSize { Value: AbsoluteLength value, Min: AbsoluteLength { Value: 0 }, Max: null } => (Fixed, Number(value.Value)),
        _ => (Custom, ""),
    };

    private TemplateDefinition BuildOverlays(TemplateDefinition definition) {
        var overlays = definition.Overlays;
        for (var index = 0; index < overlays.Length; index++) {
            var overlay = overlays[index];
            var prefix = "overlay." + overlay.Id + ".";
            if (!_current.ContainsKey(prefix + "reference")) continue;
            string C(string name) => _current[prefix + name];
            bool Moved(params string[] names) => Changed([.. names.Select(name => prefix + name)]);
            if (!Moved("reference", "anchor", "offsetX", "offsetY", "widthMode", "width", "heightMode", "height", "insetX", "insetY", "clip", "collapse")) continue;
            var next = overlay with {
                Reference = C("reference") switch {
                    "photo" => new PhotoOverlayReference(),
                    "canvas" => new CanvasOverlayReference(),
                    var side => new FrameSideOverlayReference { Side = Enum.Parse<FrameSide>(side) },
                },
                Anchor = Enum.Parse<OverlayAnchor>(C("anchor")),
                Clip = Enum.Parse<OverlayClip>(C("clip")),
                EmptyBehavior = C("collapse") == "true" ? EmptyBehavior.Collapse : EmptyBehavior.Keep,
            };
            if (Moved("offsetX", "offsetY") && _original[prefix + "offsetCustom"] != "true") {
                next = next with { Offset = new DesignOffset {
                    X = new AbsoluteLength(Offset(C("offsetX"))), Y = new AbsoluteLength(Offset(C("offsetY"))),
                } };
            }
            if (Moved("widthMode", "width") && C("widthMode") != Custom) next = next with { Width = OverlaySize(C("widthMode"), C("width")) };
            if (Moved("heightMode", "height") && C("heightMode") != Custom) next = next with { Height = OverlaySize(C("heightMode"), C("height")) };
            if (Moved("insetX", "insetY") && _original[prefix + "insetCustom"] != "true") {
                var x = Du(C("insetX"), "Studio_InvalidOverlayInset", "Enter an inset of zero or more.");
                var y = Du(C("insetY"), "Studio_InvalidOverlayInset", "Enter an inset of zero or more.");
                next = next with { Inset = new Insets { Left = x, Right = x, Top = y, Bottom = y } };
            }
            overlays = overlays.SetItem(index, next);
        }
        return definition with { Overlays = overlays };

        static double Offset(string text) => double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) ? value : throw new StudioInputException("Studio_InvalidOffset", "Enter an offset in du; it may be negative.");
    }

    private static AxisSize OverlaySize(string mode, string value) => mode == Fixed
        ? new FixedAxisSize { Value = new AbsoluteLength(Du(value, "Studio_InvalidOverlaySize", "Enter a size greater than zero.", allowZero: false)) }
        : new ContentAxisSize();
}
