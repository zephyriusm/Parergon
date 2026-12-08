using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// An info bar's main direction follows its long edge: top and bottom bars run horizontally,
/// left and right bars vertically. Moving a bar to the other axis offers to turn it; nothing is forced.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private TemplateDefinition?  _directionCheckedDefinition;
    private string?              _directionCheckedDraftId;
    private bool                 _suppressDirectionSuggestion;
    private DirectionSuggestion? _directionSuggestion;
    private RelayCommand?        _applyDirectionSuggestionCommand;
    private RelayCommand?        _dismissDirectionSuggestionCommand;

    private sealed record DirectionSuggestion(
        string InfoBarId,
        string RootNodeId,
        StackDirection Direction,
        FrameSide Side);

    public bool HasDirectionSuggestion => _directionSuggestion is not null;

    public string DirectionSuggestionText => _directionSuggestion is { } suggestion
        ? string.Format(_localization.Culture, Text(suggestion.Direction == StackDirection.Vertical
                ? "Studio_DirectionSuggestVertical"
                : "Studio_DirectionSuggestHorizontal",
            suggestion.Direction == StackDirection.Vertical
                ? "This info bar is now on the {0} edge. Also arrange it vertically?"
                : "This info bar is now on the {0} edge. Also arrange it horizontally?"), SideText(suggestion.Side))
        : "";

    public string DirectionSuggestionAction => _directionSuggestion?.Direction == StackDirection.Vertical
        ? Text("Studio_DirectionMakeVertical", "Arrange vertically")
        : Text("Studio_DirectionMakeHorizontal", "Arrange horizontally");

    public RelayCommand ApplyDirectionSuggestionCommand => _applyDirectionSuggestionCommand ??= new RelayCommand(
        ApplyDirectionSuggestion,
        () => _directionSuggestion is not null && CanStructureEdit);

    public RelayCommand DismissDirectionSuggestionCommand => _dismissDirectionSuggestionCommand ??=
        new RelayCommand(() => SetDirectionSuggestion(null));

    /// <summary>A soft note when the selected bar runs against its edge; the author may keep it that way.</summary>
    public string DirectionHint
    {
        get
        {
            if (!HasDraft || SelectedNode is not { IsRoot: true } node ||
                node.Node is not ContainerNode { Layout: StackLayout stack })
            {
                return "";
            }

            var definition = _activeDraft!.WorkingDefinition;
            if (EdgeDirection(definition, node.InfoBarId) is not { } expected || expected == stack.Direction)
            {
                return "";
            }

            return Text(
                expected == StackDirection.Vertical ? "Studio_DirectionHintVertical" : "Studio_DirectionHintHorizontal",
                expected == StackDirection.Vertical
                    ? "Side bars usually run vertically."
                    : "Top and bottom bars usually run horizontally.");
        }
    }

    public bool HasDirectionHint => DirectionHint.Length != 0;

    /// <summary>The direction a bar's edges imply, or null when it is not on an edge or sits on both axes.</summary>
    internal static StackDirection? EdgeDirection(TemplateDefinition definition, string infoBarId) =>
        definition.SideOf(infoBarId) switch
        {
            FrameSide.Left or FrameSide.Right => StackDirection.Vertical,
            FrameSide.Top or FrameSide.Bottom => StackDirection.Horizontal,
            _ => null,
        };

    /// <summary>Compares the design with the one last checked and offers to turn a bar that changed axis.</summary>
    private void CheckDirectionAfterEdit()
    {
        var draftId    = HasDraft ? _activeDraft!.DraftId : null;
        var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
        if (ReferenceEquals(definition, _directionCheckedDefinition) && draftId == _directionCheckedDraftId)
        {
            OnPropertyChanged(nameof(DirectionHint));
            OnPropertyChanged(nameof(HasDirectionHint));
            return;
        }

        var previous = draftId == _directionCheckedDraftId ? _directionCheckedDefinition : null;
        _directionCheckedDefinition = definition;
        _directionCheckedDraftId    = draftId;
        DirectionSuggestion? suggestion = null;
        if (definition is not null && previous is not null && !_suppressDirectionSuggestion)
        {
            foreach (var (side, bar) in definition.FrameBars())
            {
                if (bar.Root is not ContainerNode { Layout: StackLayout stack } root)
                {
                    continue;
                }

                // Only a bar that moved to another side is asked about; a new bar is created along its edge.
                if (previous.SideOf(bar.Id) is not { } before || before == side)
                {
                    continue;
                }

                if (EdgeDirection(definition, bar.Id) is { } expected && expected != stack.Direction)
                {
                    suggestion = new(bar.Id, root.NodeId, expected, side);
                    break;
                }
            }
        }

        // A suggestion stays until it is answered or the design moves on without it.
        if (suggestion is not null || _directionSuggestion is { } current && !StillApplies(current, definition))
        {
            SetDirectionSuggestion(suggestion);
        }

        OnPropertyChanged(nameof(DirectionHint));
        OnPropertyChanged(nameof(HasDirectionHint));
    }

    private static bool StillApplies(DirectionSuggestion suggestion, TemplateDefinition? definition) =>
        definition is not null
        && definition.FindBar(suggestion.InfoBarId)?.Root is ContainerNode { Layout: StackLayout stack } root
        && root.NodeId == suggestion.RootNodeId && stack.Direction != suggestion.Direction
        && EdgeDirection(definition, suggestion.InfoBarId) == suggestion.Direction;

    private void SetDirectionSuggestion(DirectionSuggestion? suggestion)
    {
        _directionSuggestion = suggestion;
        OnPropertyChanged(nameof(HasDirectionSuggestion));
        OnPropertyChanged(nameof(DirectionSuggestionText));
        OnPropertyChanged(nameof(DirectionSuggestionAction));
        ApplyDirectionSuggestionCommand.NotifyCanExecuteChanged();
    }

    private void ApplyDirectionSuggestion()
    {
        if (_directionSuggestion is not { } suggestion)
        {
            return;
        }

        SetDirectionSuggestion(null);
        RunStructureEdit(capture =>
        {
            var bar   = capture.Definition.FindBar(suggestion.InfoBarId)!;
            var root  = (ContainerNode)bar.Root;
            var stack = (StackLayout)root.Layout;
            return _structureEditor.UpdateNode(capture.Definition,
                root with { Layout = stack with { Direction = suggestion.Direction } });
        });
    }

    /// <summary>An info bar named by where it sits: “Bottom info bar”, “Overlay info bar”.</summary>
    private string InfoBarName(TemplateDefinition definition, string infoBarId) =>
        definition.SideOf(infoBarId) is { } side
            ? Text("Studio_InfoBar" + side, side + " info bar")
            : Text("Studio_InfoBarOverlay", "Overlay info bar");

    private string SideText(FrameSide side) => Text("StudioEnum_FrameSide_" + side, side.ToString().ToLowerInvariant());
}
