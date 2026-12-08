using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>Input intent for one stable node; changes are applied as a complete candidate.</summary>
public sealed class StudioNodeEditorViewModel : ViewModelBase
{
    private          DesignNode                     _source;
    private readonly Action<string, string, string> _setInput;
    private          string                         _displayName;
    private          bool                           _enabled;
    private          StackDirection                 _stackDirection;
    private          MainAlignment                  _mainAlign;
    private          CrossAlignment                 _crossAlign;
    private          string                         _stackGap;
    private          bool                           _mainRoom  = true;
    private          bool                           _crossRoom = true;

    internal StudioNodeEditorViewModel(DesignNode source, Action<string, string, string> setInput,
        IReadOnlyDictionary<string, string>? inputs = null)
    {
        _source      = source;
        _setInput    = setInput;
        _displayName = source.DisplayName ?? "";
        _enabled     = source.Enabled;
        var stack = (source as ContainerNode)?.Layout as StackLayout;
        _stackDirection = stack?.Direction ?? StackDirection.Horizontal;
        _stackGap       = (stack?.Gap ?? 0).ToString("G", CultureInfo.InvariantCulture);
        _mainAlign      = stack?.MainAlign ?? MainAlignment.Start;
        _crossAlign     = stack?.CrossAlign ?? CrossAlignment.Center;

        string Read(string field, string original) =>
            inputs is not null && inputs.TryGetValue("studio.node." + source.NodeId + "." + field, out var value)
                ? value
                : original;

        _displayName = Read("displayName", _displayName);
        _enabled     = bool.TryParse(Read("enabled", _enabled.ToString()), out var enabled) ? enabled : _enabled;
        _stackDirection =
            Enum.TryParse<StackDirection>(Read("direction", _stackDirection.ToString()), out var direction)
                ? direction
                : _stackDirection;
        _stackGap = Read("gap", _stackGap);
        _mainAlign = Enum.TryParse<MainAlignment>(Read("mainAlign", _mainAlign.ToString()), out var main)
            ? main
            : _mainAlign;
        _crossAlign = Enum.TryParse<CrossAlignment>(Read("crossAlign", _crossAlign.ToString()), out var cross)
            ? cross
            : _crossAlign;
        SetHorizontalCommand   = new RelayCommand(() => StackDirection = StackDirection.Horizontal);
        SetVerticalCommand     = new RelayCommand(() => StackDirection = StackDirection.Vertical);
        AlignHorizontalCommand = new RelayCommand<string>(name => AlignAxis(true, name));
        AlignVerticalCommand   = new RelayCommand<string>(name => AlignAxis(false, name));
    }

    /// <summary>Follows the published version of the same node without replacing this editor or its bound controls.</summary>
    internal bool TryRebase(DesignNode node)
    {
        if (node.NodeId != _source.NodeId || node.GetType() != _source.GetType()
                                          || (node as ContainerNode)?.Layout.GetType() !=
                                          (_source as ContainerNode)?.Layout.GetType())
        {
            return false;
        }

        _source      = node;
        _displayName = node.DisplayName ?? "";
        _enabled     = node.Enabled;
        if (node is ContainerNode { Layout: StackLayout stack })
        {
            _stackDirection = stack.Direction;
            _mainAlign      = stack.MainAlign;
            _crossAlign     = stack.CrossAlign;
            // Keep "24.0" as typed while it equals the published 24.
            if (!double.TryParse(_stackGap, NumberStyles.Float, CultureInfo.InvariantCulture, out var typed) ||
                typed != stack.Gap)
            {
                _stackGap = stack.Gap.ToString("G", CultureInfo.InvariantCulture);
            }
        }

        foreach (var name in new[]
                 {
                     nameof(DisplayName), nameof(Enabled), nameof(StackDirection), nameof(StackGap),
                     nameof(MainAlign), nameof(CrossAlign), nameof(IsHorizontalStack), nameof(IsVerticalStack),
                     nameof(IsCard), nameof(IsNotCard)
                 })
        {
            OnPropertyChanged(name);
        }

        NotifyAlignment();
        return true;
    }

    public bool IsText => _source is TextNode;

    /// <summary>A card's name is the title of its Gallery card.</summary>
    public bool IsCard => _source is ContainerNode { AsCard: true };

    public bool IsNotCard         => !IsCard;
    public bool IsStack           => _source is ContainerNode { Layout: StackLayout };
    public bool IsHorizontalStack => StackDirection == StackDirection.Horizontal;
    public bool IsVerticalStack   => StackDirection == StackDirection.Vertical;

    public RelayCommand SetHorizontalCommand
    {
        get;
    }

    public RelayCommand SetVerticalCommand
    {
        get;
    }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (SetProperty(ref _displayName, value))
            {
                Input("displayName", value, _source.DisplayName ?? "");
            }
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                Input("enabled", value.ToString(), _source.Enabled.ToString());
            }
        }
    }

    public StackDirection StackDirection
    {
        get => _stackDirection;
        set
        {
            if (_stackDirection == value)
            {
                return;
            }

            // Turning a stack keeps its objects where they are on screen: the alignment along the old
            // direction becomes the alignment across the new one. Stretch has no counterpart along a direction,
            // and SpaceBetween has no counterpart across it.
            var (main, cross) = (_mainAlign, _crossAlign);
            _stackDirection   = value;
            _mainAlign        = cross == CrossAlignment.Stretch ? MainAlignment.Start : (MainAlignment)(int)cross;
            _crossAlign       = main == MainAlignment.SpaceBetween ? CrossAlignment.Start : (CrossAlignment)(int)main;
            Input("direction", value.ToString(), SourceStack?.Direction.ToString() ?? "");
            if (_mainAlign != main)
            {
                InputMainAlign();
            }

            if (_crossAlign != cross)
            {
                InputCrossAlign();
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(IsHorizontalStack));
            OnPropertyChanged(nameof(IsVerticalStack));
            NotifyAlignment();
        }
    }

    private StackLayout? SourceStack => (_source as ContainerNode)?.Layout as StackLayout;

    /// <summary>Where the objects sit along the direction (start, centre, end), as choices for the design tab.</summary>
    public IReadOnlyList<StudioPropertyOption> MainAlignOptions
    {
        get;
        private set;
    } = [];

    public IReadOnlyList<StudioPropertyOption> CrossAlignOptions
    {
        get;
        private set;
    } = [];

    internal void LocalizeOptions(Services.Localization.ILocalizationService localization)
    {
        MainAlignOptions =
        [
            .. Enum.GetNames<MainAlignment>().Select(value =>
                new StudioPropertyOption(value, localization.Get("StudioEnum_MainAlignment_" + value, value)))
        ];
        CrossAlignOptions =
        [
            .. Enum.GetNames<CrossAlignment>().Select(value =>
                new StudioPropertyOption(value, localization.Get("StudioEnum_CrossAlignment_" + value, value)))
        ];
        OnPropertyChanged(nameof(MainAlignOptions));
        OnPropertyChanged(nameof(CrossAlignOptions));
        OnPropertyChanged(nameof(MainAlign));
        OnPropertyChanged(nameof(CrossAlign));
    }

    public StudioPropertyOption? MainAlign
    {
        get => MainAlignOptions.FirstOrDefault(option => option.Value == _mainAlign.ToString());
        set
        {
            if (value is not null && Enum.TryParse<MainAlignment>(value.Value, out var align))
            {
                SetMainAlign(align);
            }
        }
    }

    public StudioPropertyOption? CrossAlign
    {
        get => CrossAlignOptions.FirstOrDefault(option => option.Value == _crossAlign.ToString());
        set
        {
            if (value is not null && Enum.TryParse<CrossAlignment>(value.Value, out var align))
            {
                SetCrossAlign(align);
            }
        }
    }

    private void SetMainAlign(MainAlignment align)
    {
        if (align == _mainAlign)
        {
            return;
        }

        _mainAlign = align;
        InputMainAlign();
        NotifyAlignment();
    }

    private void SetCrossAlign(CrossAlignment align)
    {
        if (align == _crossAlign)
        {
            return;
        }

        _crossAlign = align;
        InputCrossAlign();
        NotifyAlignment();
    }

    private void InputMainAlign() => Input("mainAlign", _mainAlign.ToString(),
        (SourceStack?.MainAlign ?? MainAlignment.Start).ToString());

    private void InputCrossAlign() => Input("crossAlign", _crossAlign.ToString(),
        (SourceStack?.CrossAlign ?? CrossAlignment.Center).ToString());

    // The panel asks "left or right" and "up or down" instead of "along or across the direction":
    // which of the two stored alignments each row sets follows the direction.
    public bool IsAlignLeft => IsHorizontalStack
        ? _mainAlign == MainAlignment.Start
        : _crossAlign == CrossAlignment.Start;

    public bool IsAlignCenter => IsHorizontalStack
        ? _mainAlign == MainAlignment.Center
        : _crossAlign == CrossAlignment.Center;

    public bool IsAlignRight => IsHorizontalStack
        ? _mainAlign == MainAlignment.End
        : _crossAlign == CrossAlignment.End;

    public bool IsStretchWidth           => !IsHorizontalStack && _crossAlign == CrossAlignment.Stretch;
    public bool IsHorizontalSpaceBetween => IsHorizontalStack && _mainAlign == MainAlignment.SpaceBetween;

    public bool IsAlignTop => IsHorizontalStack
        ? _crossAlign == CrossAlignment.Start
        : _mainAlign == MainAlignment.Start;

    public bool IsAlignMiddle => IsHorizontalStack
        ? _crossAlign == CrossAlignment.Center
        : _mainAlign == MainAlignment.Center;

    public bool IsAlignBottom => IsHorizontalStack
        ? _crossAlign == CrossAlignment.End
        : _mainAlign == MainAlignment.End;

    public bool IsStretchHeight        => IsHorizontalStack && _crossAlign == CrossAlignment.Stretch;
    public bool IsVerticalSpaceBetween => IsVerticalStack && _mainAlign == MainAlignment.SpaceBetween;

    /// <summary>Objects can only be stretched across the direction, and space-between runs along it.</summary>
    public bool CanStretchWidth => IsVerticalStack;

    public bool CanStretchHeight          => IsHorizontalStack;
    public bool CanSpaceBetweenHorizontal => IsHorizontalStack;
    public bool CanSpaceBetweenVertical   => IsVerticalStack;

    /// <summary>False while the objects already fill that way, so moving them would change nothing.</summary>
    public bool CanAlignHorizontal =>
        IsHorizontalStack ? (_mainRoom || _mainAlign == MainAlignment.SpaceBetween) : _crossRoom;

    public bool CanAlignVertical =>
        IsHorizontalStack ? _crossRoom : (_mainRoom || _mainAlign == MainAlignment.SpaceBetween);

    /// <summary>Start, Center, End, Stretch or SpaceBetween.</summary>
    public RelayCommand<string> AlignHorizontalCommand
    {
        get;
    }

    public RelayCommand<string> AlignVerticalCommand
    {
        get;
    }

    private void AlignAxis(bool horizontalAxis, string? name)
    {
        if (horizontalAxis != IsHorizontalStack)
        {
            if (Enum.TryParse<CrossAlignment>(name, out var cross))
            {
                SetCrossAlign(cross);
            }

            return;
        }

        if (Enum.TryParse<MainAlignment>(name, out var main))
        {
            SetMainAlign(main);
        }
    }

    /// <summary>Whether the last drawn preview left room along and across the direction.</summary>
    internal void SetAlignRoom(bool main, bool cross)
    {
        if (main == _mainRoom && cross == _crossRoom)
        {
            return;
        }

        (_mainRoom, _crossRoom) = (main, cross);
        OnPropertyChanged(nameof(CanAlignHorizontal));
        OnPropertyChanged(nameof(CanAlignVertical));
    }

    private void NotifyAlignment()
    {
        foreach (var name in AlignmentNames)
        {
            OnPropertyChanged(name);
        }
    }

    private static readonly string[] AlignmentNames =
    [
        nameof(MainAlign), nameof(CrossAlign), nameof(IsAlignLeft), nameof(IsAlignCenter),
        nameof(IsAlignRight), nameof(IsStretchWidth), nameof(IsHorizontalSpaceBetween),
        nameof(IsAlignTop), nameof(IsAlignMiddle), nameof(IsAlignBottom), nameof(IsStretchHeight),
        nameof(IsVerticalSpaceBetween), nameof(CanStretchWidth), nameof(CanStretchHeight),
        nameof(CanSpaceBetweenHorizontal), nameof(CanSpaceBetweenVertical),
        nameof(CanAlignHorizontal), nameof(CanAlignVertical)
    ];

    public string StackGap
    {
        get => _stackGap;
        set
        {
            if (SetProperty(ref _stackGap, value))
            {
                Input("gap", value,
                    ((_source as ContainerNode)?.Layout as StackLayout)?.Gap.ToString("G",
                        CultureInfo.InvariantCulture) ?? "0");
            }
        }
    }

    private void Input(string field, string value, string original) =>
        _setInput("studio.node." + _source.NodeId + "." + field, value, original);

    internal DesignNode BuildCandidate()
    {
        if (DisplayName.Any(char.IsControl))
        {
            throw new StudioInputException("Studio_InvalidNodeName",
                "The object name cannot contain control characters.");
        }

        DesignNode candidate = _source with
        {
            Enabled = Enabled, DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? null : DisplayName.Trim()
        };
        if (candidate is ContainerNode { Layout: StackLayout stack } container)
        {
            if (!DuInputPolicy.TryParseWhole(StackGap, out var gap, allowZero: true))
            {
                throw new StudioInputException("Studio_InvalidGap", "Enter a finite nonnegative spacing value.");
            }

            var separator = stack.Separator is LineSeparator
                {
                    Length: RelativeLength
                    {
                        Reference: LengthReference.ParentHeight or LengthReference.ParentWidth
                    } length
                } line
                ? line with
                {
                    Length = length with
                    {
                        Reference = StackDirection == StackDirection.Horizontal
                            ? LengthReference.ParentHeight
                            : LengthReference.ParentWidth
                    }
                }
                : stack.Separator;

            candidate = container with
            {
                Layout = stack with
                {
                    Direction = StackDirection,
                    Gap       = gap,
                    MainAlign = _mainAlign,
                    CrossAlign = _crossAlign,
                    Separator = separator
                }
            };
        }

        return candidate;
    }
}

internal sealed class StudioInputException(string key, string fallback) : InvalidOperationException(fallback)
{
    public string ResourceKey
    {
        get;
    } = key;
}
