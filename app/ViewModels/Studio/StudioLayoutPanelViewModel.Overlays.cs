using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// One overlay in the whole layout's list, in paint order (later ones on top). A row is kept while the list keeps
/// its order, so the popup with its details stays open while values are typed and applied.
/// </summary>
public sealed class StudioLayoutOverlay : ViewModelBase
{
    private string _name;
    private string _summary;
    private bool   _isSelected;
    private int    _index;
    private int    _count;

    internal StudioLayoutOverlay(StudioLayoutPanelViewModel panel, string id, string name, string summary,
        bool selected, int index, int count,
        Action<string, int> move, Action<string> remove)
    {
        Panel           = panel;
        Id              = id;
        _name           = name;
        _summary        = summary;
        _isSelected     = selected;
        _index          = index;
        _count          = count;
        SelectCommand   = new RelayCommand(() => panel.SelectOverlay(id));
        MoveUpCommand   = new RelayCommand(() => move(id, _index - 1), () => _index > 0);
        MoveDownCommand = new RelayCommand(() => move(id, _index + 1), () => _index < _count - 1);
        RemoveCommand   = new RelayCommand(() => remove(id));
    }

    /// <summary>The panel, for the popup that edits the selected overlay.</summary>
    public StudioLayoutPanelViewModel Panel
    {
        get;
    }

    public string Id
    {
        get;
    }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    public RelayCommand SelectCommand
    {
        get;
    }

    public RelayCommand MoveUpCommand
    {
        get;
    }

    public RelayCommand MoveDownCommand
    {
        get;
    }

    public RelayCommand RemoveCommand
    {
        get;
    }

    internal void Update(string name, string summary, bool selected, int index, int count)
    {
        Name             = name;
        Summary          = summary;
        IsSelected       = selected;
        (_index, _count) = (index, count);
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>
/// The overlays: info bars drawn over the photo, the canvas or a frame bar. The list adds, removes and reorders
/// them; the selected one is placed by what it is measured against, its anchor and an offset, and sized to its
/// content or fixed.
/// </summary>
public sealed partial class StudioLayoutPanelViewModel
{
    private string?                            _selectedOverlay;
    private IReadOnlyList<StudioLayoutOverlay> _overlayRows = [];

    public IReadOnlyList<StudioLayoutOverlay> Overlays => _overlayRows;
    public bool HasOverlays => _overlayRows.Count != 0;
    public bool HasSelectedOverlay => _selectedOverlay is not null && _current.ContainsKey(O("reference"));

    public RelayCommand AddOverlayCommand
    {
        get;
    }

    public string SelectedOverlayName => _selectedOverlay is { } id ? _barName(id) : "";

    public IReadOnlyList<StudioPropertyOption> ReferenceOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> AnchorOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> SizeModeOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> CustomSizeModeOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> ClipOptions
    {
        get;
        private set;
    } = [];

    public StudioPropertyOption? OverlayReference
    {
        get => OverlayOption(ReferenceOptions, "reference");
        set => SetOverlay("reference", value?.Value);
    }

    public StudioPropertyOption? OverlayAnchor
    {
        get => OverlayOption(AnchorOptions, "anchor");
        set => SetOverlay("anchor", value?.Value);
    }

    public string OverlayOffsetX
    {
        get => OverlayField("offsetX");
        set => SetOverlay("offsetX", value);
    }

    public string OverlayOffsetY
    {
        get => OverlayField("offsetY");
        set => SetOverlay("offsetY", value);
    }

    public bool CanEditOverlayOffset => HasSelectedOverlay && _original[O("offsetCustom")] != "true";

    public IReadOnlyList<StudioPropertyOption> OverlayWidthModes =>
        OverlayOriginal("widthMode") == Custom ? CustomSizeModeOptions : SizeModeOptions;

    public IReadOnlyList<StudioPropertyOption> OverlayHeightModes =>
        OverlayOriginal("heightMode") == Custom ? CustomSizeModeOptions : SizeModeOptions;

    public StudioPropertyOption? OverlayWidthMode
    {
        get => OverlayOption(OverlayWidthModes, "widthMode");
        set => ChooseOverlayAxisMode("widthMode", "width", value, SuggestedOverlayWidth);
    }

    public StudioPropertyOption? OverlayHeightMode
    {
        get => OverlayOption(OverlayHeightModes, "heightMode");
        set => ChooseOverlayAxisMode("heightMode", "height", value, SuggestedOverlayHeight);
    }

    public bool IsOverlayWidthFixed  => OverlayField("widthMode") == Fixed;
    public bool IsOverlayHeightFixed => OverlayField("heightMode") == Fixed;

    public string? SuggestedOverlayWidth => _selectedOverlay is { } id
        ? DuInputPolicy.TryFormatMeasuredWhole(_measureOverlaySize?.Invoke(id)?.Width, allowZero: false)
        : null;

    public string? SuggestedOverlayHeight => _selectedOverlay is { } id
        ? DuInputPolicy.TryFormatMeasuredWhole(_measureOverlaySize?.Invoke(id)?.Height, allowZero: false)
        : null;

    internal void NotifyMeasuredSizeChanged()
    {
        OnPropertyChanged(nameof(SuggestedBarValue));
        OnPropertyChanged(nameof(SuggestedOverlayWidth));
        OnPropertyChanged(nameof(SuggestedOverlayHeight));
    }

    private void ChooseOverlayAxisMode(
        string modeField,
        string valueField,
        StudioPropertyOption? value,
        string? suggestedValue)
    {
        if (!HasSelectedOverlay || value is null || value.Value == Custom
            || string.Equals(_current[O(modeField)], value.Value, StringComparison.Ordinal))
        {
            return;
        }

        if (value.Value == Fixed && _current[O(valueField)].Length == 0 && suggestedValue is not null)
        {
            SetOverlay(valueField, suggestedValue);
        }
        else if (value.Value != Fixed && _current[O(valueField)].Length != 0)
        {
            SetOverlay(valueField, "");
        }

        SetOverlay(modeField, value.Value);
    }

    public string OverlayWidth
    {
        get => OverlayField("width");
        set => SetOverlay("width", value);
    }

    public string OverlayHeight
    {
        get => OverlayField("height");
        set => SetOverlay("height", value);
    }

    public string OverlayInsetX
    {
        get => OverlayField("insetX");
        set => SetOverlay("insetX", value);
    }

    public string OverlayInsetY
    {
        get => OverlayField("insetY");
        set => SetOverlay("insetY", value);
    }

    public bool CanEditOverlayInset => HasSelectedOverlay && _original[O("insetCustom")] != "true";

    public StudioPropertyOption? OverlayClip
    {
        get => OverlayOption(ClipOptions, "clip");
        set => SetOverlay("clip", value?.Value);
    }

    private void InitializeOverlayOptions()
    {
        string T(string key, string fallback) => _localization.Get(key, fallback);
        AnchorOptions =
        [
            .. Enum.GetNames<OverlayAnchor>().Select(name =>
                new StudioPropertyOption(name, T("StudioEnum_OverlayAnchor_" + name, name)))
        ];
        SizeModeOptions =
            [new(Content, T("Studio_SizeContent", "Fit content")), new(Fixed, T("Studio_SizeFixed", "Fixed"))];
        CustomSizeModeOptions =
            [.. SizeModeOptions, new(Custom, T("Studio_SizeCustom", "Defined in the template file"))];
        ClipOptions =
        [
            new("Canvas", T("Studio_ClipCanvas", "Cut off at the canvas edge")),
            new("Reference", T("Studio_ClipReference", "Cut off at what it is placed on"))
        ];
        RebuildOverlayRows();
    }

    /// <summary>What an overlay can be placed on: the photo, the canvas, or the info bar on a frame edge.</summary>
    private void RebuildReferenceOptions()
    {
        string T(string key, string fallback) => _localization.Get(key, fallback);
        ReferenceOptions =
        [
            new("photo", T("StudioType_PhotoOverlayReference", "Photo")),
            new("canvas", T("StudioType_CanvasOverlayReference", "Canvas")),
            .. Sides.Where(side => _definition.Frame.Edge(side) is InfoBarFrameEdge)
                .Select(side => new StudioPropertyOption(side.ToString(),
                    SideText(side) + " · " + T("Studio_GroupInfoBar", "Info bar")))
        ];
    }

    private void RebuildOverlayRows()
    {
        RebuildReferenceOptions();
        if (_selectedOverlay is not null && _definition.Overlays.All(overlay => overlay.Id != _selectedOverlay))
        {
            _selectedOverlay = _definition.Overlays.FirstOrDefault()?.Id;
        }

        var count = _definition.Overlays.Length;

        string Summary(string id) =>
            (ReferenceOptions.FirstOrDefault(option => option.Value == _original["overlay." + id + ".reference"])
                ?.Label ?? "")
            + " · " + (AnchorOptions.FirstOrDefault(option => option.Value == _original["overlay." + id + ".anchor"])
                ?.Label ?? "");

        var ids = _definition.Overlays.Select(overlay => overlay.Id).ToArray();
        if (ids.SequenceEqual(_overlayRows.Select(row => row.Id)))
        {
            // Same overlays in the same order: update the rows in place, so an open popup stays open.
            for (var index = 0; index < ids.Length; index++)
            {
                _overlayRows[index].Update(_barName(ids[index]), Summary(ids[index]), ids[index] == _selectedOverlay,
                    index, count);
            }

            return;
        }

        _overlayRows =
        [
            .. ids.Select((id, index) => new StudioLayoutOverlay(this, id, _barName(id), Summary(id),
                id == _selectedOverlay, index, count,
                _actions.MoveOverlay, _actions.RemoveOverlay))
        ];
    }

    internal string? SelectedOverlayId => _selectedOverlay;

    internal void SelectOverlay(string id)
    {
        if (_selectedOverlay == id)
        {
            return;
        }

        _selectedOverlay = id;
        foreach (var row in _overlayRows)
        {
            row.IsSelected = row.Id == id;
        }

        OnPropertyChanged(string.Empty);
    }

    private string O(string field) => "overlay." + _selectedOverlay + "." + field;
    private string OverlayField(string field) => HasSelectedOverlay ? _current[O(field)] : "";
    private string OverlayOriginal(string field) => HasSelectedOverlay ? _original[O(field)] : "";

    private StudioPropertyOption? OverlayOption(IReadOnlyList<StudioPropertyOption> options, string field) =>
        HasSelectedOverlay
            ? options.FirstOrDefault(option => option.Value == _current[O(field)]) ?? options.FirstOrDefault()
            : null;

    private void SetOverlay(string field, string? value)
    {
        if (HasSelectedOverlay && value is not null)
        {
            Set(O(field), value);
        }
    }

    private static void ReadOverlays(TemplateDefinition definition, Dictionary<string, string> fields)
    {
        foreach (var overlay in definition.Overlays)
        {
            void F(string name, string value) => fields["overlay." + overlay.Id + "." + name] = value;
            F("reference", overlay.Reference switch
            {
                CanvasOverlayReference => "canvas",
                FrameSideOverlayReference frame => frame.Side.ToString(),
                _ => "photo",
            });
            F("anchor", overlay.Anchor.ToString());
            var plain = overlay.Offset.X is AbsoluteLength && overlay.Offset.Y is AbsoluteLength;
            F("offsetX", overlay.Offset.X is AbsoluteLength x ? Number(x.Value) : "");
            F("offsetY", overlay.Offset.Y is AbsoluteLength y ? Number(y.Value) : "");
            F("offsetCustom", plain ? "false" : "true");
            var (widthMode, width)   = ReadOverlaySize(overlay.Width);
            var (heightMode, height) = ReadOverlaySize(overlay.Height);
            F("widthMode", widthMode);
            F("width", width);
            F("heightMode", heightMode);
            F("height", height);
            ReadInset(overlay.Inset, F);
            F("clip", overlay.Clip.ToString());
        }
    }

    private static (string Mode, string Value) ReadOverlaySize(AxisSize size) => size switch
    {
        ContentAxisSize { Min: AbsoluteLength { Value: 0 }, Max: null } => (Content, ""),
        FixedAxisSize { Value: AbsoluteLength value, Min: AbsoluteLength { Value: 0 }, Max: null } => (Fixed,
            Number(value.Value)),
        _ => (Custom, ""),
    };

    private TemplateDefinition BuildOverlays(TemplateDefinition definition)
    {
        var overlays = definition.Overlays;
        for (var index = 0; index < overlays.Length; index++)
        {
            var overlay = overlays[index];
            var prefix  = "overlay." + overlay.Id + ".";
            if (!_current.ContainsKey(prefix + "reference"))
            {
                continue;
            }

            string C(string name) => _current[prefix + name];
            bool Moved(params string[] names) => Changed([.. names.Select(name => prefix + name)]);
            if (!Moved("reference", "anchor", "offsetX", "offsetY", "widthMode", "width", "heightMode", "height",
                    "insetX", "insetY", "clip"))
            {
                continue;
            }

            var next = overlay with
            {
                Reference = C("reference") switch
                {
                    "photo" => new PhotoOverlayReference(),
                    "canvas" => new CanvasOverlayReference(),
                    var side => new FrameSideOverlayReference { Side = Enum.Parse<FrameSide>(side) },
                },
                Anchor = Enum.Parse<OverlayAnchor>(C("anchor")),
                Clip = Enum.Parse<OverlayClip>(C("clip")),
            };
            if (Moved("offsetX", "offsetY") && _original[prefix + "offsetCustom"] != "true")
            {
                next = next with
                {
                    Offset = new DesignOffset
                    {
                        X = new AbsoluteLength(Offset(C("offsetX"))),
                        Y = new AbsoluteLength(Offset(C("offsetY"))),
                    }
                };
            }

            if (Moved("widthMode", "width") && C("widthMode") != Custom)
            {
                next = next with { Width = OverlaySize(C("widthMode"), C("width")) };
            }

            if (Moved("heightMode", "height") && C("heightMode") != Custom)
            {
                next = next with { Height = OverlaySize(C("heightMode"), C("height")) };
            }

            if (Moved("insetX", "insetY") && _original[prefix + "insetCustom"] != "true")
            {
                var x = Du(C("insetX"), "Studio_InvalidOverlayInset", "Enter an inset of zero or more.");
                var y = Du(C("insetY"), "Studio_InvalidOverlayInset", "Enter an inset of zero or more.");
                next = next with { Inset = new Insets { Left = x, Right = x, Top = y, Bottom = y } };
            }

            overlays = overlays.SetItem(index, next);
        }

        return definition with { Overlays = overlays };

        static double Offset(string text) => DuInputPolicy.TryParseWhole(text, out var value, allowZero: true,
                                                 allowNegative: true)
            ? value
            : throw new StudioInputException("Studio_InvalidOffset", "Enter an offset in du; it may be negative.");
    }

    private static AxisSize OverlaySize(string mode, string value) => mode == Fixed
        ? new FixedAxisSize
        {
            Value = new AbsoluteLength(Du(value, "Studio_InvalidOverlaySize", "Enter a size greater than zero.",
                allowZero: false))
        }
        : new ContentAxisSize();
}
