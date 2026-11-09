using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// An info bar's main direction follows its long edge: top and bottom bars run horizontally,
/// left and right bars vertically. Moving a bar to the other axis offers to turn it; nothing is forced.
/// </summary>
public sealed partial class StudioWorkspaceViewModel {
    private TemplateDefinition? _directionCheckedDefinition;
    private string? _directionCheckedDraftId;
    private bool _suppressDirectionSuggestion;
    private DirectionSuggestion? _directionSuggestion;
    private RelayCommand? _applyDirectionSuggestionCommand;
    private RelayCommand? _dismissDirectionSuggestionCommand;

    private sealed record DirectionSuggestion(string InfoBarId, string RootNodeId, StackDirection Direction, FrameSide Side);

    public bool HasDirectionSuggestion => _directionSuggestion is not null;
    public string DirectionSuggestionText => _directionSuggestion is { } suggestion
        ? string.Format(_localization.Culture, Text(suggestion.Direction == StackDirection.Vertical
            ? "Studio_DirectionSuggestVertical" : "Studio_DirectionSuggestHorizontal",
            suggestion.Direction == StackDirection.Vertical ? "This info bar is now on the {0} edge. Also arrange it vertically?"
                : "This info bar is now on the {0} edge. Also arrange it horizontally?"), SideText(suggestion.Side))
        : "";
    public string DirectionSuggestionAction => _directionSuggestion?.Direction == StackDirection.Vertical
        ? Text("Studio_DirectionMakeVertical", "Arrange vertically") : Text("Studio_DirectionMakeHorizontal", "Arrange horizontally");
    public RelayCommand ApplyDirectionSuggestionCommand => _applyDirectionSuggestionCommand ??= new RelayCommand(ApplyDirectionSuggestion,
        () => _directionSuggestion is not null && CanStructureEdit);
    public RelayCommand DismissDirectionSuggestionCommand => _dismissDirectionSuggestionCommand ??= new RelayCommand(() => SetDirectionSuggestion(null));

    /// <summary>A soft note when the selected bar runs against its edge; the author may keep it that way.</summary>
    public string DirectionHint {
        get {
            if (!HasDraft || SelectedNode is not { IsRoot: true } node || node.Node is not ContainerNode { Layout: StackLayout stack }) return "";
            var definition = _activeDraft!.WorkingDefinition;
            if (EdgeDirection(definition, node.InfoBarId) is not { } expected || expected == stack.Direction) return "";
            return Text(expected == StackDirection.Vertical ? "Studio_DirectionHintVertical" : "Studio_DirectionHintHorizontal",
                expected == StackDirection.Vertical ? "Side bars usually run vertically." : "Top and bottom bars usually run horizontally.");
        }
    }
    public bool HasDirectionHint => DirectionHint.Length != 0;

    /// <summary>The direction a bar's edges imply, or null when it is not on an edge or sits on both axes.</summary>
    internal static StackDirection? EdgeDirection(TemplateDefinition definition, string infoBarId) {
        var sides = Sides(definition, infoBarId).ToArray();
        if (sides.Length == 0) return null;
        var vertical = sides.All(side => side is FrameSide.Left or FrameSide.Right);
        var horizontal = sides.All(side => side is FrameSide.Top or FrameSide.Bottom);
        return vertical ? StackDirection.Vertical : horizontal ? StackDirection.Horizontal : null;
    }

    private static IEnumerable<FrameSide> Sides(TemplateDefinition definition, string infoBarId) {
        foreach (var (side, edge) in new[] { (FrameSide.Top, definition.Frame.Top), (FrameSide.Right, definition.Frame.Right),
            (FrameSide.Bottom, definition.Frame.Bottom), (FrameSide.Left, definition.Frame.Left) }) {
            if (edge is InfoBarFrameEdge bar && definition.Placements.Any(placement => placement.PlacementId == bar.PlacementId
                && placement.InfoBarId == infoBarId)) yield return side;
        }
    }

    /// <summary>Compares the design with the one last checked and offers to turn a bar that changed axis.</summary>
    private void CheckDirectionAfterEdit() {
        var draftId = HasDraft ? _activeDraft!.DraftId : null;
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        if (ReferenceEquals(definition, _directionCheckedDefinition) && draftId == _directionCheckedDraftId) {
            OnPropertyChanged(nameof(DirectionHint));
            OnPropertyChanged(nameof(HasDirectionHint));
            return;
        }
        var previous = draftId == _directionCheckedDraftId ? _directionCheckedDefinition : null;
        _directionCheckedDefinition = definition;
        _directionCheckedDraftId = draftId;
        DirectionSuggestion? suggestion = null;
        if (definition is not null && previous is not null && !_suppressDirectionSuggestion) {
            foreach (var bar in definition.InfoBars) {
                if (bar.Root is not ContainerNode { Layout: StackLayout stack } root) continue;
                var before = previous.InfoBars.Any(item => item.InfoBarId == bar.InfoBarId) ? Sides(previous, bar.InfoBarId).ToHashSet() : [];
                var after = Sides(definition, bar.InfoBarId).ToArray();
                if (after.Length == 0 || before.SetEquals(after)) continue;
                if (EdgeDirection(definition, bar.InfoBarId) is { } expected && expected != stack.Direction) {
                    suggestion = new(bar.InfoBarId, root.NodeId, expected, after.First(side => !before.Contains(side)));
                    break;
                }
            }
        }
        // A suggestion stays until it is answered or the design moves on without it.
        if (suggestion is not null || _directionSuggestion is { } current && !StillApplies(current, definition)) SetDirectionSuggestion(suggestion);
        OnPropertyChanged(nameof(DirectionHint));
        OnPropertyChanged(nameof(HasDirectionHint));
    }

    private static bool StillApplies(DirectionSuggestion suggestion, TemplateDefinition? definition) => definition is not null
        && definition.InfoBars.FirstOrDefault(bar => bar.InfoBarId == suggestion.InfoBarId)?.Root is ContainerNode { Layout: StackLayout stack } root
        && root.NodeId == suggestion.RootNodeId && stack.Direction != suggestion.Direction
        && EdgeDirection(definition, suggestion.InfoBarId) == suggestion.Direction;

    private void SetDirectionSuggestion(DirectionSuggestion? suggestion) {
        _directionSuggestion = suggestion;
        OnPropertyChanged(nameof(HasDirectionSuggestion));
        OnPropertyChanged(nameof(DirectionSuggestionText));
        OnPropertyChanged(nameof(DirectionSuggestionAction));
        ApplyDirectionSuggestionCommand.NotifyCanExecuteChanged();
    }

    private void ApplyDirectionSuggestion() {
        if (_directionSuggestion is not { } suggestion) return;
        SetDirectionSuggestion(null);
        RunStructureEdit(capture => {
            var bar = capture.Definition.InfoBars.First(item => item.InfoBarId == suggestion.InfoBarId);
            var root = (ContainerNode)bar.Root;
            var stack = (StackLayout)root.Layout;
            return _structureEditor.UpdateNode(capture.Definition, capture.Capabilities,
                root with { Layout = stack with { Direction = suggestion.Direction } });
        });
    }

    /// <summary>An info bar named by where it sits: “Bottom info bar”, “Overlay info bar”.</summary>
    private string InfoBarName(TemplateDefinition definition, string infoBarId) {
        var sides = Sides(definition, infoBarId).ToArray();
        if (sides.Length == 1) return Text("Studio_InfoBar" + sides[0], sides[0] + " info bar");
        if (sides.Length > 1) return string.Format(_localization.Culture, Text("Studio_InfoBarSides", "Info bar · {0}"),
            string.Join(" · ", sides.Select(SideText)));
        return definition.Placements.Any(placement => placement.InfoBarId == infoBarId)
            ? Text("Studio_InfoBarOverlay", "Overlay info bar") : Text("Studio_InfoBarUnplaced", "Unplaced info bar");
    }

    private string SideText(FrameSide side) => Text("StudioEnum_FrameSide_" + side, side.ToString().ToLowerInvariant());
}
