using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

public sealed record StudioPlacementOption(string PlacementId, string InfoBarId, string DisplayName);
public sealed record StudioContainerOption(string NodeId, string DisplayName);

public sealed partial class StudioWorkspaceViewModel {
    private readonly StudioCompositionEditor _compositionEditor;
    private StudioPlacementOption? _selectedPlacement;
    private StudioContainerOption? _moveDestination;
    private FrameSide _targetFrameSide = FrameSide.Right;
    private string _destinationIndex = "0";
    private string _destinationRow = "0";
    private string _destinationColumn = "0";
    private string _gridColumnCount = "2";
    private IAsyncRelayCommand? _applyToGalleryCommand;
    private bool _isRefreshingComposition;

    public ObservableCollection<StudioPlacementOption> PlacementOptions { get; } = [];
    public ObservableCollection<StudioContainerOption> ContainerOptions { get; } = [];
    public IReadOnlyList<FrameSide> FrameSides { get; } = Enum.GetValues<FrameSide>();
    public FrameSide TargetFrameSide {
        get => _targetFrameSide;
        set { if (SetProperty(ref _targetFrameSide, value)) RefreshCompositionCommands(); }
    }
    public StudioPlacementOption? SelectedPlacement {
        get => _selectedPlacement;
        set {
            if (_isRebuildingTree || _isRefreshingComposition) return;
            if (_selectedPlacement?.PlacementId == value?.PlacementId) return;
            if (!CanEdit || HasPendingInputs) {
                if (HasPendingInputs) SetError(Text("Studio_InputsPending", "Apply or discard pending input before changing selection."));
                OnPropertyChanged();
                return;
            }
            _selectedPlacement = value;
            var root = RootNodes.FirstOrDefault(node => node.InfoBarId == value?.InfoBarId);
            SetSelectedNode(root);
        }
    }
    public StudioContainerOption? MoveDestination {
        get => _moveDestination;
        set {
            if (_isRebuildingTree || _isRefreshingComposition) return;
            if (SetProperty(ref _moveDestination, value)) {
                var target = Flatten(RootNodes).FirstOrDefault(node => node.NodeId == value?.NodeId)?.Node as ContainerNode;
                DestinationIndex = (target?.Children.Length ?? 0).ToString(CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(IsDestinationGrid));
                RefreshCompositionCommands();
            }
        }
    }
    public bool IsDestinationGrid => Flatten(RootNodes).Any(node => node.NodeId == MoveDestination?.NodeId
        && node.Node is ContainerNode { Layout: GridLayout });
    public string DestinationIndex { get => _destinationIndex; set => SetProperty(ref _destinationIndex, value); }
    public string DestinationRow { get => _destinationRow; set => SetProperty(ref _destinationRow, value); }
    public string DestinationColumn { get => _destinationColumn; set => SetProperty(ref _destinationColumn, value); }
    public string GridColumnCount { get => _gridColumnCount; set => SetProperty(ref _gridColumnCount, value); }
    public string SharedInfoBarNotice {
        get {
            var count = PlacementOptions.Count(option => option.InfoBarId == SelectedNode?.InfoBarId);
            return count > 1 ? string.Format(_localization.Culture,
                Text("Studio_SharedInfoBar", "This content is shared by {0} placements. Detach a placement to edit it independently."), count) : "";
        }
    }
    public bool HasSharedInfoBar => SharedInfoBarNotice.Length != 0;
    public IAsyncRelayCommand? ApplyToGalleryCommand {
        get => _applyToGalleryCommand;
        internal set => SetProperty(ref _applyToGalleryCommand, value);
    }

    public RelayCommand AddFramePlacementCommand { get; }
    public RelayCommand AddOverlayPlacementCommand { get; }
    public RelayCommand AddInfoBarCommand { get; }
    public RelayCommand PlaceInfoBarAsFrameCommand { get; }
    public RelayCommand PlaceInfoBarAsOverlayCommand { get; }
    public RelayCommand DuplicatePlacementCommand { get; }
    public RelayCommand LinkPlacementCommand { get; }
    public RelayCommand DetachPlacementCommand { get; }
    public RelayCommand RemovePlacementCommand { get; }
    public RelayCommand RemovePlacementWithDependentsCommand { get; }
    public RelayCommand RemoveInfoBarCommand { get; }
    public RelayCommand DuplicateNodeCommand { get; }
    public RelayCommand MoveToContainerCommand { get; }
    public RelayCommand ConvertToStackCommand { get; }
    public RelayCommand ConvertToGridCommand { get; }

    private void RefreshCompositionSelection(StudioNodeViewModel? node) {
        _isRefreshingComposition = true;
        try {
            var definition = HasDraft ? _activeDraft!.WorkingDefinition : null;
            var previousPlacement = _selectedPlacement?.PlacementId;
            var placements = definition is null ? [] : definition.Placements.Select(placement => {
                var side = FrameSides.FirstOrDefault(side => FrameEdgeAt(definition.Frame, side) is InfoBarFrameEdge edge
                    && edge.PlacementId == placement.PlacementId);
                var kind = placement is FramePlacement ? side.ToString() : Text("Studio_Overlay", "Overlay");
                return new StudioPlacementOption(placement.PlacementId, placement.InfoBarId,
                    kind + " · " + placement.PlacementId[..Math.Min(8, placement.PlacementId.Length)]);
            }).ToArray();
            SynchronizeOptions(PlacementOptions, placements, option => option.PlacementId);
            _selectedPlacement = PlacementOptions.FirstOrDefault(option => option.PlacementId == previousPlacement
                && option.InfoBarId == node?.InfoBarId) ?? PlacementOptions.FirstOrDefault(option => option.InfoBarId == node?.InfoBarId);
            var containers = Flatten(RootNodes).Where(item => item.Node is ContainerNode)
                .Select(item => new StudioContainerOption(item.NodeId,
                    item.DisplayName + " · " + item.NodeId[..Math.Min(8, item.NodeId.Length)])).ToArray();
            SynchronizeOptions(ContainerOptions, containers, option => option.NodeId);
            _moveDestination = ContainerOptions.FirstOrDefault(option => option.NodeId == node?.ParentNodeId)
                ?? ContainerOptions.FirstOrDefault(option => option.NodeId != node?.NodeId);
            _destinationIndex = Math.Max(0, node?.Index ?? 0).ToString(CultureInfo.InvariantCulture);
            foreach (var property in new[] { nameof(PlacementOptions), nameof(SelectedPlacement), nameof(ContainerOptions),
                nameof(MoveDestination), nameof(DestinationIndex), nameof(IsDestinationGrid), nameof(SharedInfoBarNotice),
                nameof(HasSharedInfoBar) }) OnPropertyChanged(property);
        } finally {
            _isRefreshingComposition = false;
        }
    }

    private static void SynchronizeOptions<T>(ObservableCollection<T> current, IReadOnlyList<T> desired, Func<T, string> identity) {
        for (var index = 0; index < desired.Count; index++) {
            var existing = current.Select((value, position) => (value, position))
                .FirstOrDefault(item => identity(item.value) == identity(desired[index]), (default!, -1));
            if (existing.position < 0) current.Insert(index, desired[index]);
            else {
                if (existing.position != index) current.Move(existing.position, index);
                if (!EqualityComparer<T>.Default.Equals(current[index], desired[index])) current[index] = desired[index];
            }
        }
        while (current.Count > desired.Count) current.RemoveAt(current.Count - 1);
    }

    private void RunCompositionEdit(Func<StudioCompositionEditResult> edit) {
        if (!CanStructureEdit) return;
        var draft = _activeDraft!;
        var capture = draft.CaptureEdit(SelectedNode?.NodeId, SelectedPlacement?.PlacementId);
        try {
            var result = edit();
            draft.CommitEdit(capture, result.Definition, result.Capabilities, capture.Metadata,
                result.SelectedNodeId, result.SelectedPlacementId);
            RestoreCompositionSelection(result.SelectedPlacementId);
            SetError("");
            SetNotification("");
            ValidationErrors.Clear();
            RebuildTree(result.SelectedNodeId);
            RefreshDraftState();
        } catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) {
            ReportFailure(exception);
        }
    }

    private void RestoreCompositionSelection(string? placementId) {
        var placement = _activeDraft?.WorkingDefinition.Placements.FirstOrDefault(item => item.PlacementId == placementId);
        _selectedPlacement = placement is null ? null : new(placement.PlacementId, placement.InfoBarId, "");
    }

    private bool IsFrameSideAvailable => HasDraft && FrameEdgeAt(_activeDraft!.WorkingDefinition.Frame, TargetFrameSide) is not InfoBarFrameEdge;
    private bool CanCopyPlacement => CanStructureEdit && SelectedPlacement is not null
        && (_activeDraft!.WorkingDefinition.Placements.First(item => item.PlacementId == SelectedPlacement.PlacementId) is OverlayPlacement
            || IsFrameSideAvailable);

    private void AddPlacement(bool overlay) => RunCompositionEdit(() => _compositionEditor.AddPlacement(
        _activeDraft!.WorkingDefinition, _activeDraft.WorkingCapabilities, overlay ? null : TargetFrameSide));

    private void PlaceSelectedInfoBar(bool overlay) => RunCompositionEdit(() => _compositionEditor.AddPlacement(
        _activeDraft!.WorkingDefinition, _activeDraft.WorkingCapabilities, overlay ? null : TargetFrameSide, SelectedNode!.InfoBarId));

    private void CopyPlacement(bool linked) => RunCompositionEdit(() => {
        var draft = _activeDraft!;
        var placement = draft.WorkingDefinition.Placements.First(item => item.PlacementId == SelectedPlacement!.PlacementId);
        return _compositionEditor.DuplicatePlacement(draft.WorkingDefinition, draft.WorkingCapabilities,
            placement.PlacementId, placement is FramePlacement ? TargetFrameSide : null, linked);
    });

    private void DetachPlacement() => RunCompositionEdit(() => _compositionEditor.DetachPlacement(
        _activeDraft!.WorkingDefinition, _activeDraft.WorkingCapabilities, SelectedPlacement!.PlacementId));

    private void RemovePlacement(bool cascade) => RunCompositionEdit(() => _compositionEditor.RemovePlacement(
        _activeDraft!.WorkingDefinition, _activeDraft.WorkingCapabilities, SelectedPlacement!.PlacementId, cascade));

    private void RemoveInfoBar() => RunCompositionEdit(() => _compositionEditor.RemoveInfoBar(
        _activeDraft!.WorkingDefinition, _activeDraft.WorkingCapabilities, SelectedNode!.InfoBarId));

    private void TransferNode(bool duplicate) {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false } node || MoveDestination is null) return;
        RunCompositionEdit(() => {
            var draft = _activeDraft!;
            var index = ParseIndex(DestinationIndex);
            var layout = IsDestinationGrid
                ? new ChildLayout { Row = ParseIndex(DestinationRow), Column = ParseIndex(DestinationColumn) }
                : new ChildLayout();
            if (duplicate) {
                var copied = _compositionEditor.DuplicateNode(draft.WorkingDefinition, draft.WorkingCapabilities,
                    node.NodeId, MoveDestination.NodeId, index, layout);
                var copiedBar = copied.Definition.InfoBars.First(item => ContainsNode(item.Root, copied.SelectedNodeId!));
                return SelectedPlacement?.InfoBarId == copiedBar.InfoBarId
                    ? copied with { SelectedPlacementId = SelectedPlacement.PlacementId } : copied;
            }
            var result = _structureEditor.MoveNode(draft.WorkingDefinition, draft.WorkingCapabilities,
                node.NodeId, MoveDestination.NodeId, index, layout);
            var bar = result.Definition.InfoBars.First(item => ContainsNode(item.Root, node.NodeId));
            var placement = result.Definition.Placements.FirstOrDefault(item => item.PlacementId == SelectedPlacement?.PlacementId
                && item.InfoBarId == bar.InfoBarId) ?? result.Definition.Placements.FirstOrDefault(item => item.InfoBarId == bar.InfoBarId);
            return new StudioCompositionEditResult(result.Definition, result.Capabilities, node.NodeId,
                placement?.PlacementId, ImmutableDictionary<string, string>.Empty);
        });
    }

    private void ConvertLayout(bool grid) {
        if (!CanStructureEdit || SelectedNode?.Node is not ContainerNode container) return;
        RunStructureEdit(capture => {
            var columns = grid ? ParseIndex(GridColumnCount) : 1;
            if (columns < 1 || columns > 64) throw new StudioInputException("Studio_InvalidGridColumns", "Choose between 1 and 64 Grid columns.");
            ContainerLayoutSpec layout = grid ? new GridLayout {
                Columns = Enumerable.Range(0, columns).Select(_ => (AxisSize)new FillAxisSize()).ToImmutableArray(),
                Rows = Enumerable.Range(0, Math.Max(1, (container.Children.Length + columns - 1) / columns))
                    .Select(_ => (AxisSize)new ContentAxisSize()).ToImmutableArray(),
            } : new StackLayout { Direction = StackDirection.Horizontal };
            var slots = container.Children.Select((child, index) => (child.Node.NodeId,
                Layout: grid ? new ChildLayout { Row = index / columns, Column = index % columns } : new ChildLayout()))
                .ToDictionary(item => item.NodeId, item => item.Layout, StringComparer.Ordinal);
            return _structureEditor.ConvertLayout(capture.Definition, capture.Capabilities, container.NodeId, layout, slots);
        });
    }

    private static int ParseIndex(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0
        ? value : throw new StudioInputException("Studio_InvalidIndex", "Enter a nonnegative whole number for the index or cell.");

    private static bool ContainsNode(DesignNode node, string id) => node.NodeId == id
        || node is ContainerNode container && container.Children.Any(child => ContainsNode(child.Node, id));

    private static FrameEdge FrameEdgeAt(DesignFrame frame, FrameSide side) => side switch {
        FrameSide.Top => frame.Top, FrameSide.Right => frame.Right, FrameSide.Bottom => frame.Bottom, FrameSide.Left => frame.Left,
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    private void RefreshCompositionCommands() {
        foreach (var command in new[] { AddFramePlacementCommand, AddOverlayPlacementCommand, AddInfoBarCommand,
            PlaceInfoBarAsFrameCommand, PlaceInfoBarAsOverlayCommand, DuplicatePlacementCommand,
            LinkPlacementCommand, DetachPlacementCommand, RemovePlacementCommand, RemovePlacementWithDependentsCommand,
            RemoveInfoBarCommand, DuplicateNodeCommand, MoveToContainerCommand, ConvertToStackCommand, ConvertToGridCommand }) {
            command.NotifyCanExecuteChanged();
        }
    }
}
