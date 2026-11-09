using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

/// <summary>An edge of the canvas (or the overlay layer) in the placement diagram.</summary>
public sealed record StudioPlacementSlot(string Key, string Label, string Occupant, bool IsOccupied, RelayCommand Command) {
    public bool IsOverlay => Key == "overlay";
}

/// <summary>One lens name across the checked aspect ratios.</summary>
public sealed record StudioOverflowRow(string LensModel, IReadOnlyList<StudioOverflowCell> Cells);
public sealed record StudioOverflowCell(string Text, string Detail, bool Fits, bool Cut);

/// <summary>
/// The outline's “Canvas & frame” node: template-wide settings (canvas, background, frame edges, language and
/// missing values), a diagram of where info bars sit, and the overflow check across aspect ratios.
/// </summary>
public sealed partial class StudioWorkspaceViewModel {
    private readonly StudioOverflowCheckService? _overflowCheck;
    private bool _isCanvasSelected;
    private IReadOnlyList<StudioPropertyEditorViewModel> _canvasEditors = [];
    private IReadOnlyList<StudioPlacementSlot> _placementSlots = [];
    private IReadOnlyList<StudioOverflowRow> _overflowRows = [];
    private bool _isCheckingOverflow;
    private string _overflowSummary = "";
    private RelayCommand? _selectCanvasCommand;
    private AsyncRelayCommand? _checkOverflowCommand;

    public bool IsCanvasSelected => _isCanvasSelected && HasDraft;
    public RelayCommand SelectCanvasCommand => _selectCanvasCommand ??= new RelayCommand(SelectCanvas, () => HasDraft);
    /// <summary>Canvas, background, frame edges and formatting, from the inspector's template section.</summary>
    public IReadOnlyList<StudioPropertyEditorViewModel> CanvasEditors => _canvasEditors;
    /// <summary>Top, right, bottom, left and overlay: what sits there, and a click to select it or add a bar.</summary>
    public IReadOnlyList<StudioPlacementSlot> PlacementSlots => _placementSlots;
    public IReadOnlyList<StudioOverflowRow> OverflowRows => _overflowRows;
    public IReadOnlyList<string> OverflowRatios { get; } = [.. StudioOverflowCheckService.Ratios.Select(ratio => ratio.Label)];
    public bool HasOverflowRows => _overflowRows.Count != 0;
    public bool IsCheckingOverflow => _isCheckingOverflow;
    public string OverflowSummary => _overflowSummary;
    public bool CanCheckOverflow => _overflowCheck is not null;
    public AsyncRelayCommand CheckOverflowCommand => _checkOverflowCommand ??= new AsyncRelayCommand(CheckOverflowAsync,
        () => HasDraft && _overflowCheck is not null && !_isCheckingOverflow);

    private void SelectCanvas() {
        if (!HasDraft) return;
        _isCanvasSelected = true;
        _outlineSelection = [];
        SelectedNode = null;
        // Selecting nothing still refreshes the inspector for the canvas.
        if (_selectedNode is null) SetSelectedNode(null);
    }

    private void RefreshCanvas() {
        var template = IsCanvasSelected ? _designInspector?.FindSection("template") : null;
        _canvasEditors = template is null ? [] : [.. new[] { "Canvas", "Background", "Frame", "Formatting" }
            .Select(name => template.Find(name)).OfType<StudioPropertyEditorViewModel>()];
        _placementSlots = IsCanvasSelected ? BuildPlacementSlots() : [];
        foreach (var name in new[] { nameof(IsCanvasSelected), nameof(CanvasEditors), nameof(PlacementSlots) }) OnPropertyChanged(name);
        _checkOverflowCommand?.NotifyCanExecuteChanged();
        _selectCanvasCommand?.NotifyCanExecuteChanged();
    }

    private IReadOnlyList<StudioPlacementSlot> BuildPlacementSlots() {
        var definition = _activeDraft!.WorkingDefinition;
        var slots = new List<StudioPlacementSlot>();
        foreach (var side in new[] { FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left }) {
            var edge = Edge(definition.Frame, side);
            var placement = edge is InfoBarFrameEdge bar ? definition.Placements.FirstOrDefault(item => item.PlacementId == bar.PlacementId) : null;
            var occupant = placement is not null ? InfoBarName(definition, placement.InfoBarId)
                : edge is BorderFrameEdge ? Text("StudioType_BorderFrameEdge", "Border") : Text("Studio_SlotEmpty", "Add info bar");
            var captured = side;
            slots.Add(new(side.ToString(), SideText(side), occupant, placement is not null, new RelayCommand(() => {
                if (placement is not null) SelectBar(placement.InfoBarId, placement.PlacementId);
                else AddBarAt(captured);
            }, () => CanStructureEdit)));
        }
        var overlays = definition.Placements.OfType<OverlayPlacement>().ToArray();
        slots.Add(new("overlay", Text("StudioType_OverlayPlacement", "Overlay"),
            overlays.Length == 0 ? Text("Studio_SlotEmpty", "Add info bar")
                : string.Format(_localization.Culture, Text("Studio_SlotOverlays", "{0} overlay(s) · add another"), overlays.Length),
            overlays.Length != 0, new RelayCommand(() => AddOverlayPlacementCommand.Execute(null), () => CanStructureEdit)));
        return slots;
    }

    private void SelectBar(string infoBarId, string placementId) {
        _isCanvasSelected = false;
        if (RootNodes.FirstOrDefault(node => node.InfoBarId == infoBarId) is { } root) SelectedNode = root;
        SelectedPlacement = PlacementOptions.FirstOrDefault(option => option.PlacementId == placementId) ?? SelectedPlacement;
    }

    private void AddBarAt(FrameSide side) {
        _isCanvasSelected = false;
        TargetFrameSide = side;
        if (AddFramePlacementCommand.CanExecute(null)) AddFramePlacementCommand.Execute(null);
    }

    private async Task CheckOverflowAsync() {
        if (_overflowCheck is not { } check || !HasDraft) return;
        var definition = _activeDraft!.WorkingDefinition;
        var capabilities = _activeDraft.WorkingCapabilities;
        SetCheckingOverflow(true);
        try {
            var cases = await Task.Run(() => check.Check(definition, capabilities, _lifetime.Token), _lifetime.Token);
            if (_disposed) return;
            _overflowRows = [.. cases.GroupBy(item => item.LensModel).Select(group => new StudioOverflowRow(group.Key,
                [.. OverflowRatios.Select(ratio => Cell(group.Single(item => item.Ratio == ratio).Report))]))];
            var failing = cases.Count(item => !item.Report.Fits);
            _overflowSummary = failing == 0 ? Text("Studio_OverflowNone", "Every combination fits.")
                : string.Format(_localization.Culture, Text("Studio_OverflowSome", "{0} of {1} combinations need fitting at export."), failing, cases.Count);
        } catch (OperationCanceledException) {
            return;
        } catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
            or Models.Rendering.Containers.ContainerLayoutException or System.Text.Json.JsonException) {
            _overflowRows = [];
            _overflowSummary = string.Format(_localization.Culture, Text("Studio_OverflowFailed", "The check could not lay the template out: {0}"), exception.Message);
        } finally {
            SetCheckingOverflow(false);
        }
        OnPropertyChanged(nameof(OverflowRows));
        OnPropertyChanged(nameof(HasOverflowRows));
        OnPropertyChanged(nameof(OverflowSummary));

        StudioOverflowCell Cell(Services.Rendering.ContainerFitReport report) {
            var detail = string.Format(_localization.Culture, Text("Studio_OverflowDetail", "Overflow {0:0.#} du"), report.OverflowDu);
            if (report.Fits) return new("✓", Text("Studio_OverflowFits", "Fits"), true, false);
            if (report.Truncated) return new(Text("Studio_OverflowCut", "Cut"), detail, false, true);
            if (report.Simplified) return new(Text("Studio_OverflowTrimmed", "Name trimmed"), detail, false, false);
            return new(string.Format(_localization.Culture, Text("Studio_OverflowScaled", "{0:0}%"), report.TextScale * 100), detail, false, false);
        }
    }

    private void SetCheckingOverflow(bool value) {
        _isCheckingOverflow = value;
        OnPropertyChanged(nameof(IsCheckingOverflow));
        _checkOverflowCommand?.NotifyCanExecuteChanged();
    }
}
