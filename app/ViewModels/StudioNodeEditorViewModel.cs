using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>Input intent for one stable node; changes are applied as a complete candidate.</summary>
public sealed class StudioNodeEditorViewModel : ViewModelBase {
    private DesignNode _source;
    private readonly Action<string, string, string> _setInput;
    private string _displayName;
    private bool _enabled;
    private StackDirection _stackDirection;
    private string _stackGap;
    private string _literalText;
    private string _metadataField;
    private string _textMode;
    private string _originalMode;

    internal StudioNodeEditorViewModel(DesignNode source, Action<string, string, string> setInput,
        IReadOnlyDictionary<string, string>? inputs = null) {
        _source = source;
        _setInput = setInput;
        _displayName = source.DisplayName ?? "";
        _enabled = source.Enabled;
        var stack = (source as ContainerNode)?.Layout as StackLayout;
        _stackDirection = stack?.Direction ?? StackDirection.Horizontal;
        _stackGap = (stack?.Gap ?? 0).ToString("G", CultureInfo.InvariantCulture);
        var segments = (source as TextNode)?.Content.Segments ?? [];
        _originalMode = Mode(segments);
        _textMode = _originalMode;
        _literalText = segments.Length == 1 && segments[0] is LiteralSegment literal ? literal.Value : "";
        _metadataField = segments.Length == 1 && segments[0] is MetadataBinding binding ? binding.Field : MetadataFieldNames.CameraModel;
        string Read(string field, string original) => inputs is not null && inputs.TryGetValue("studio.node." + source.NodeId + "." + field, out var value) ? value : original;
        _displayName = Read("displayName", _displayName);
        _enabled = bool.TryParse(Read("enabled", _enabled.ToString()), out var enabled) ? enabled : _enabled;
        _stackDirection = Enum.TryParse<StackDirection>(Read("direction", _stackDirection.ToString()), out var direction) ? direction : _stackDirection;
        _stackGap = Read("gap", _stackGap);
        _literalText = Read("literal", _literalText);
        _metadataField = Read("metadata", _metadataField);
        _textMode = Read("mode", _textMode);
        UseLiteralCommand = new RelayCommand(() => SetTextMode("literal"));
        UseMetadataCommand = new RelayCommand(() => SetTextMode("metadata"));
        SetHorizontalCommand = new RelayCommand(() => StackDirection = StackDirection.Horizontal);
        SetVerticalCommand = new RelayCommand(() => StackDirection = StackDirection.Vertical);
    }

    private static string Mode(System.Collections.Immutable.ImmutableArray<DesignTextSegment> segments) =>
        segments.Length == 1 && segments[0] is LiteralSegment ? "literal"
            : segments.Length == 1 && segments[0] is MetadataBinding { Formatter: null } ? "metadata" : "original";

    /// <summary>Follows the published version of the same node without replacing this editor or its bound controls.</summary>
    internal bool TryRebase(DesignNode node) {
        if (node.NodeId != _source.NodeId || node.GetType() != _source.GetType()
            || (node as ContainerNode)?.Layout.GetType() != (_source as ContainerNode)?.Layout.GetType()) return false;
        _source = node;
        _displayName = node.DisplayName ?? "";
        _enabled = node.Enabled;
        if (node is ContainerNode { Layout: StackLayout stack }) {
            _stackDirection = stack.Direction;
            // Keep "24.0" as typed while it equals the published 24.
            if (!double.TryParse(_stackGap, NumberStyles.Float, CultureInfo.InvariantCulture, out var typed) || typed != stack.Gap) {
                _stackGap = stack.Gap.ToString("G", CultureInfo.InvariantCulture);
            }
        }
        if (node is TextNode text) {
            var segments = text.Content.Segments;
            _originalMode = Mode(segments);
            _textMode = _originalMode;
            if (segments.Length == 1 && segments[0] is LiteralSegment literal) _literalText = literal.Value;
            if (segments.Length == 1 && segments[0] is MetadataBinding binding) _metadataField = binding.Field;
        }
        foreach (var name in new[] { nameof(DisplayName), nameof(Enabled), nameof(StackDirection), nameof(StackGap), nameof(LiteralText),
            nameof(MetadataField), nameof(IsHorizontalStack), nameof(IsVerticalStack), nameof(IsComplexText), nameof(CanEditLiteral),
            nameof(CanEditMetadata), nameof(ContentSummary), nameof(IsCard), nameof(IsNotCard) }) OnPropertyChanged(name);
        return true;
    }

    public bool IsText => _source is TextNode;
    /// <summary>A card's name is the title of its Gallery card.</summary>
    public bool IsCard => _source is ContainerNode { AsCard: true };
    public bool IsNotCard => !IsCard;
    public bool IsStack => _source is ContainerNode { Layout: StackLayout };
    public bool IsComplexText => IsText && _textMode == "original";
    public bool CanEditLiteral => IsText && _textMode == "literal";
    public bool CanEditMetadata => IsText && _textMode == "metadata";
    public bool IsHorizontalStack => StackDirection == StackDirection.Horizontal;
    public bool IsVerticalStack => StackDirection == StackDirection.Vertical;
    public IReadOnlyList<string> MetadataFields => MetadataFieldNames.All;
    public string ContentSummary => _source is TextNode text ? string.Join(text.Content.Separator,
        text.Content.Segments.Select(segment => segment is LiteralSegment literal ? literal.Value
            : segment is MetadataBinding metadata ? "{" + metadata.Field + "}" : "")) : "";
    public RelayCommand UseLiteralCommand { get; }
    public RelayCommand UseMetadataCommand { get; }
    public RelayCommand SetHorizontalCommand { get; }
    public RelayCommand SetVerticalCommand { get; }

    public string DisplayName {
        get => _displayName;
        set {
            if (SetProperty(ref _displayName, value)) Input("displayName", value, _source.DisplayName ?? "");
        }
    }

    public bool Enabled {
        get => _enabled;
        set {
            if (SetProperty(ref _enabled, value)) Input("enabled", value.ToString(), _source.Enabled.ToString());
        }
    }

    public StackDirection StackDirection {
        get => _stackDirection;
        set {
            if (!SetProperty(ref _stackDirection, value)) return;
            Input("direction", value.ToString(), ((_source as ContainerNode)?.Layout as StackLayout)?.Direction.ToString() ?? "");
            OnPropertyChanged(nameof(IsHorizontalStack));
            OnPropertyChanged(nameof(IsVerticalStack));
        }
    }

    public string StackGap {
        get => _stackGap;
        set {
            if (SetProperty(ref _stackGap, value)) Input("gap", value, ((_source as ContainerNode)?.Layout as StackLayout)?.Gap.ToString("G", CultureInfo.InvariantCulture) ?? "0");
        }
    }

    public string LiteralText {
        get => _literalText;
        set {
            if (SetProperty(ref _literalText, value)) Input("literal", value,
                _source is TextNode { Content.Segments.Length: 1 } text && text.Content.Segments[0] is LiteralSegment literal ? literal.Value : "");
        }
    }

    public string MetadataField {
        get => _metadataField;
        set {
            if (SetProperty(ref _metadataField, value)) Input("metadata", value,
                _source is TextNode { Content.Segments.Length: 1 } text && text.Content.Segments[0] is MetadataBinding metadata ? metadata.Field : MetadataFieldNames.CameraModel);
        }
    }

    private void SetTextMode(string mode) {
        if (!IsText || _textMode == mode) return;
        _textMode = mode;
        Input("mode", mode, _originalMode);
        OnPropertyChanged(nameof(CanEditLiteral));
        OnPropertyChanged(nameof(CanEditMetadata));
        OnPropertyChanged(nameof(IsComplexText));
    }

    private void Input(string field, string value, string original) => _setInput("studio.node." + _source.NodeId + "." + field, value, original);

    internal DesignNode BuildCandidate() {
        if (DisplayName.Any(char.IsControl)) {
            throw new StudioInputException("Studio_InvalidNodeName", "The object name cannot contain control characters.");
        }
        DesignNode candidate = _source with { Enabled = Enabled, DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? null : DisplayName.Trim() };
        if (candidate is ContainerNode { Layout: StackLayout stack } container) {
            if (!double.TryParse(StackGap, NumberStyles.Float, CultureInfo.InvariantCulture, out var gap)
                || !double.IsFinite(gap) || gap < 0) throw new StudioInputException("Studio_InvalidGap", "Enter a finite nonnegative spacing value.");
            candidate = container with { Layout = stack with { Direction = StackDirection, Gap = gap } };
        }
        if (candidate is TextNode text) {
            if (_textMode == "literal") {
                candidate = text with { Content = text.Content with { Segments = [new LiteralSegment { Value = LiteralText }] } };
            } else if (_textMode == "metadata") {
                if (!MetadataFieldNames.IsSupported(MetadataField)) throw new StudioInputException("Studio_InvalidMetadata", "Select a supported metadata field.");
                var original = _originalMode == "metadata" ? (MetadataBinding)text.Content.Segments[0] : null;
                candidate = text with { Content = text.Content with {
                    Segments = [original is null ? new MetadataBinding { Field = MetadataField } : original with { Field = MetadataField }],
                } };
            }
        }
        return candidate;
    }
}

internal sealed class StudioInputException(string key, string fallback) : InvalidOperationException(fallback) {
    public string ResourceKey { get; } = key;
}
