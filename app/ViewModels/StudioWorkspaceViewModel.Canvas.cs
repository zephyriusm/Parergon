using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

/// <summary>One lens name across the checked aspect ratios.</summary>
public sealed record StudioOverflowRow(string LensModel, IReadOnlyList<StudioOverflowCell> Cells);

public sealed record StudioOverflowCell(string Text, string Detail, bool Fits, bool Cut);

public enum StudioLayoutGuideKind
{
    Band,
    Content,
    Guide,
    AlignedGuide
}

/// <summary>
/// What the preview draws over the finished picture while the whole layout is selected, in canvas du: each
/// edge's thickness, each frame bar's content box, and lines along the photo's edges that light up where a
/// bar's content lines up with them.
/// </summary>
public sealed record StudioLayoutGuide(
    StudioLayoutGuideKind Kind,
    DuRect Rect,
    string Label = "",
    FrameSide? Side = null);

/// <summary>
/// The outline's “Whole layout” node: every outer size in one panel (frame edges, info bar thickness and inset,
/// canvas background, photo corner radius, overlays, minimum aspect ratio and formatting), guides drawn on the
/// finished picture, and the overflow check across aspect ratios.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private const    double                           GuideTolerance = 0.5;
    private readonly StudioOverflowCheckService?      _overflowCheck;
    private          bool                             _isCanvasSelected;
    private          StudioLayoutPanelViewModel?      _layoutPanel;
    private          FrameSide                        _layoutSide = FrameSide.Bottom;
    private          string?                          _layoutOverlay;
    private          bool?                            _layoutSameBorders;
    private          double?                          _layoutBackgroundBlur;
    private          string?                          _layoutDraftId;
    private          IReadOnlyList<StudioOverflowRow> _overflowRows = [];
    private          bool                             _isCheckingOverflow;
    private          string                           _overflowSummary = "";
    private          RelayCommand?                    _selectCanvasCommand;
    private          AsyncRelayCommand?               _checkOverflowCommand;

    public bool         IsCanvasSelected    => _isCanvasSelected && HasDraft;
    public RelayCommand SelectCanvasCommand => _selectCanvasCommand ??= new RelayCommand(SelectCanvas, () => HasDraft);

    /// <summary>The whole layout's panel while “Whole layout” is selected.</summary>
    public StudioLayoutPanelViewModel? LayoutPanel => _layoutPanel;

    public IReadOnlyList<StudioOverflowRow> OverflowRows => _overflowRows;

    public IReadOnlyList<string> OverflowRatios
    {
        get;
    } = [.. StudioOverflowCheckService.Ratios.Select(ratio => ratio.Label)];

    public bool   HasOverflowRows    => _overflowRows.Count != 0;
    public bool   IsCheckingOverflow => _isCheckingOverflow;
    public string OverflowSummary    => _overflowSummary;
    public bool   CanCheckOverflow   => _overflowCheck is not null;

    public AsyncRelayCommand CheckOverflowCommand => _checkOverflowCommand ??= new AsyncRelayCommand(CheckOverflowAsync,
        () => HasDraft && _overflowCheck is not null && !_isCheckingOverflow);

    /// <summary>Opens the whole layout at the selected info bar: its edge, or its row in the overlays.</summary>
    public RelayCommand EditInWholeLayoutCommand => _editInWholeLayoutCommand ??= new RelayCommand(() =>
    {
        if (!HasDraft || SelectedNode is not { IsRoot: true } root)
        {
            return;
        }

        var definition = _activeDraft!.WorkingDefinition;
        _layoutPanel = null;
        if (definition.SideOf(root.InfoBarId) is { } side)
        {
            _layoutSide = side;
        }
        else
        {
            _layoutOverlay = root.InfoBarId;
        }

        SelectCanvas();
    });

    private RelayCommand? _editInWholeLayoutCommand;

    private void SelectCanvas()
    {
        if (!HasDraft)
        {
            return;
        }

        // 先落盘旧节点的待提交输入，避免后续 RebuildTree 用旧节点覆盖 _isCanvasSelected。
        SettleInputs();
        _isCanvasSelected = true;
        _outlineSelection = [];
        SetSelectedNode(null);
    }

    private void RefreshCanvas()
    {
        RefreshLayoutPanel();
        OnPropertyChanged(nameof(IsCanvasSelected));
        _checkOverflowCommand?.NotifyCanExecuteChanged();
        _selectCanvasCommand?.NotifyCanExecuteChanged();
    }

    /// <summary>Builds the panel for the whole layout, or follows the published definition with the same panel.</summary>
    private void RefreshLayoutPanel(bool rebuild = false)
    {
        var previous = _layoutPanel;
        if (previous is not null)
        {
            _layoutSide           = previous.SelectedSide;
            _layoutOverlay        = previous.SelectedOverlayId;
            _layoutSameBorders    = previous.SameBorders;
            _layoutBackgroundBlur = previous.RememberedBackgroundBlur;
        }

        if (HasDraft && _layoutDraftId != _activeDraft!.DraftId)
        {
            _layoutDraftId        = _activeDraft.DraftId;
            _layoutSameBorders    = null;
            _layoutBackgroundBlur = null;
            _layoutOverlay        = null;
            _layoutSide           = FrameSide.Bottom;
            rebuild               = true;
        }

        if (!IsCanvasSelected)
        {
            _layoutPanel = null;
        }
        else
        {
            var definition = _activeDraft!.WorkingDefinition;
            var buffered = _activeDraft.InputBuffers.Keys.Any(key =>
                key.StartsWith(StudioLayoutPanelViewModel.InputPrefix, StringComparison.Ordinal));
            if (rebuild || buffered || previous is null || !previous.TryRebase(definition))
            {
                _layoutPanel = new StudioLayoutPanelViewModel(definition,
                    id => LayoutBarName(_activeDraft!.WorkingDefinition, id), LayoutActions,
                    SetInput, _activeDraft.InputBuffers, _localization, _layoutSide, _layoutOverlay,
                    _layoutSameBorders, MeasureEdgeBarThickness, MeasurePlacementSize, _layoutBackgroundBlur);
            }
        }

        if (!ReferenceEquals(previous, _layoutPanel))
        {
            OnPropertyChanged(nameof(LayoutPanel));
        }
    }

    private StudioLayoutActions LayoutActions =>
        new(SetEdgeKind, AddLayoutOverlay, RemoveLayoutOverlay, MoveLayoutOverlay);

    /// <summary>A frame bar by its edge; an overlay by its own name, or its place in the list.</summary>
    private string LayoutBarName(TemplateDefinition definition, string infoBarId)
    {
        if (definition.SideOf(infoBarId) is not null)
        {
            return InfoBarName(definition, infoBarId);
        }

        var index = definition.Overlays.ToList().FindIndex(overlay => overlay.Id == infoBarId);
        return index >= 0 && definition.Overlays[index].Root.DisplayName is { Length: > 0 } name
            ? name
            : string.Format(_localization.Culture, Text("Studio_OverlayNumbered", "Overlay {0}"), index + 1);
    }

    /// <summary>
    /// Makes an edge empty, a border or an info bar. A new border matches the other borders; a new info bar
    /// starts empty and fits its content. Removing an info bar removes its content as well (undo brings it back).
    /// </summary>
    private void SetEdgeKind(FrameSide side, string kind)
    {
        if (!CanStructureEdit)
        {
            return;
        }

        _layoutSide = side;
        if (kind == StudioLayoutPanelViewModel.InfoBar)
        {
            RunCompositionEdit(() => _compositionEditor.AddInfoBar(_activeDraft!.WorkingDefinition, side));
        }
        else
        {
            RunCompositionEdit(() =>
            {
                var definition = _activeDraft!.WorkingDefinition;
                if (definition.Frame.Edge(side) is InfoBarFrameEdge { Bar: { } bar })
                {
                    definition = _compositionEditor.RemoveInfoBar(definition, bar.Id).Definition;
                }

                var match = new[] { FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left }
                    .Select(item => definition.Frame.Edge(item)).OfType<BorderFrameEdge>().FirstOrDefault();
                FrameEdge edge = kind == StudioLayoutPanelViewModel.Border
                    ? match ?? new BorderFrameEdge
                    {
                        Thickness = new AbsoluteLength(24),
                        Color     = (definition.Background as SolidBackground)?.Color ?? "#FFFFFFFF"
                    }
                    : new NoFrameEdge();
                definition = definition with { Frame = definition.Frame.WithEdge(side, edge) };
                return new StudioCompositionEditResult(definition, null, null,
                    System.Collections.Immutable.ImmutableDictionary<string, string>.Empty);
            });
        }

        SelectCanvas();
    }

    private void AddLayoutOverlay()
    {
        if (!CanStructureEdit)
        {
            return;
        }

        var before = _activeDraft!.WorkingDefinition.Overlays.Select(overlay => overlay.Id)
            .ToHashSet(StringComparer.Ordinal);
        RunCompositionEdit(() => _compositionEditor.AddInfoBar(_activeDraft!.WorkingDefinition));
        _layoutOverlay =
            _activeDraft!.WorkingDefinition.Overlays.FirstOrDefault(overlay => !before.Contains(overlay.Id))?.Id ??
            _layoutOverlay;
        if (_layoutPanel is not null && _layoutOverlay is { } added)
        {
            _layoutPanel.SelectOverlay(added);
        }

        SelectCanvas();
    }

    private void RemoveLayoutOverlay(string infoBarId)
    {
        if (!CanStructureEdit)
        {
            return;
        }

        RunCompositionEdit(() => _compositionEditor.RemoveInfoBar(_activeDraft!.WorkingDefinition, infoBarId));
        SelectCanvas();
    }

    /// <summary>Moves an overlay in paint order; later overlays are drawn on top.</summary>
    private void MoveLayoutOverlay(string infoBarId, int index)
    {
        if (!CanStructureEdit)
        {
            return;
        }

        RunCompositionEdit(() =>
        {
            var definition = _activeDraft!.WorkingDefinition;
            var overlays   = definition.Overlays.ToList();
            var from       = overlays.FindIndex(overlay => overlay.Id == infoBarId);
            if (from < 0 || index < 0 || index >= overlays.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            var moving = overlays[from];
            overlays.RemoveAt(from);
            overlays.Insert(index, moving);
            return new StudioCompositionEditResult(definition with { Overlays = [.. overlays] }, null, null,
                System.Collections.Immutable.ImmutableDictionary<string, string>.Empty);
        });
        SelectCanvas();
    }

    /// <summary>
    /// The guides drawn on the finished picture for the whole layout: the thickness of every edge that has one,
    /// each frame bar's content box, and a line along each end of that content. The line lights up where the bar's
    /// inset at that end equals the border beside it, so the content keeps the same margin as the frame.
    /// </summary>
    public IReadOnlyList<StudioLayoutGuide> LayoutGuides()
    {
        if (!IsCanvasSelected || PreviewPlan is not { } plan || !HasDraft)
        {
            return [];
        }

        var layout = plan.Layout;
        var (canvas, photo) = (layout.Canvas, layout.Photo);
        var definition = _activeDraft!.WorkingDefinition;
        var guides     = new List<StudioLayoutGuide>();
        string Du(double value) => Math.Round(value, 1).ToString("0.#", _localization.Culture);
        var frameBars = layout.Placements.Where(placement => !placement.IsOverlay)
            .Select(placement => (Placement: placement, Side: definition.SideOf(placement.Id))).ToList();
        var bands = new Dictionary<FrameSide, double>();
        foreach (var side in new[] { FrameSide.Top, FrameSide.Right, FrameSide.Bottom, FrameSide.Left })
        {
            var band = frameBars.FirstOrDefault(item => item.Side == side).Placement?.Bounds ?? side switch
            {
                FrameSide.Top => new DuRect(canvas.X, canvas.Y, canvas.Width, photo.Y - canvas.Y),
                FrameSide.Bottom => new DuRect(canvas.X, photo.Bottom, canvas.Width, canvas.Bottom - photo.Bottom),
                FrameSide.Left => new DuRect(canvas.X, canvas.Y, photo.X - canvas.X, canvas.Height),
                _ => new DuRect(photo.Right, canvas.Y, canvas.Right - photo.Right, canvas.Height),
            };
            var thickness = side is FrameSide.Top or FrameSide.Bottom ? band.Height : band.Width;
            bands[side] = definition.Frame.Edge(side) is BorderFrameEdge ? thickness : double.NaN;
            if (definition.Frame.Edge(side) is NoFrameEdge || !band.HasArea)
            {
                continue;
            }

            guides.Add(new(StudioLayoutGuideKind.Band, band, Du(thickness), side));
        }

        foreach (var (placement, side) in frameBars)
        {
            if (!placement.Root.Participates || side is null)
            {
                continue;
            }

            var (bar, content) = (placement.Bounds, placement.Root.Bounds);
            guides.Add(new(StudioLayoutGuideKind.Content, content));
            bool Equal(double inset, FrameSide beside) => Math.Abs(inset - bands[beside]) <= GuideTolerance;
            if (side is FrameSide.Top or FrameSide.Bottom)
            {
                guides.Add(new(
                    Equal(content.X - bar.X, FrameSide.Left)
                        ? StudioLayoutGuideKind.AlignedGuide
                        : StudioLayoutGuideKind.Guide,
                    new DuRect(content.X, canvas.Y, 0, canvas.Height)));
                guides.Add(new(
                    Equal(bar.Right - content.Right, FrameSide.Right)
                        ? StudioLayoutGuideKind.AlignedGuide
                        : StudioLayoutGuideKind.Guide,
                    new DuRect(content.Right, canvas.Y, 0, canvas.Height)));
            }
            else
            {
                guides.Add(new(
                    Equal(content.Y - bar.Y, FrameSide.Top)
                        ? StudioLayoutGuideKind.AlignedGuide
                        : StudioLayoutGuideKind.Guide,
                    new DuRect(canvas.X, content.Y, canvas.Width, 0)));
                guides.Add(new(
                    Equal(bar.Bottom - content.Bottom, FrameSide.Bottom)
                        ? StudioLayoutGuideKind.AlignedGuide
                        : StudioLayoutGuideKind.Guide,
                    new DuRect(canvas.X, content.Bottom, canvas.Width, 0)));
            }
        }

        return guides;
    }

    private async Task CheckOverflowAsync()
    {
        if (_overflowCheck is not { } check || !HasDraft)
        {
            return;
        }

        var definition   = _activeDraft!.WorkingDefinition;
        var capabilities = _activeDraft.WorkingCapabilities;
        SetCheckingOverflow(true);
        try
        {
            var cases = await Task.Run(() => check.Check(definition, _lifetime.Token), _lifetime.Token);
            if (_disposed)
            {
                return;
            }

            _overflowRows =
            [
                .. cases.GroupBy(item => item.LensModel).Select(group => new StudioOverflowRow(group.Key,
                    [.. OverflowRatios.Select(ratio => Cell(group.Single(item => item.Ratio == ratio).Report))]))
            ];
            var failing = cases.Count(item => !item.Report.Fits);
            _overflowSummary = failing == 0
                ? Text("Studio_OverflowNone", "Every combination fits.")
                : string.Format(_localization.Culture,
                    Text("Studio_OverflowSome", "{0} of {1} combinations need fitting at export."), failing,
                    cases.Count);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                              or Models.Rendering.Containers.ContainerLayoutException
                                              or System.Text.Json.JsonException)
        {
            _overflowRows = [];
            _overflowSummary = string.Format(_localization.Culture,
                Text("Studio_OverflowFailed", "The check could not lay the template out: {0}"), exception.Message);
        }
        finally
        {
            SetCheckingOverflow(false);
        }

        OnPropertyChanged(nameof(OverflowRows));
        OnPropertyChanged(nameof(HasOverflowRows));
        OnPropertyChanged(nameof(OverflowSummary));

        StudioOverflowCell Cell(Services.Rendering.ContainerFitReport report)
        {
            var detail = string.Format(_localization.Culture, Text("Studio_OverflowDetail", "Overflow {0:0.#} du"),
                report.OverflowDu);
            if (report.Fits)
            {
                return new("✓", Text("Studio_OverflowFits", "Fits"), true, false);
            }

            if (report.Truncated)
            {
                return new(Text("Studio_OverflowCut", "Cut"), detail, false, true);
            }

            if (report.Simplified)
            {
                return new(Text("Studio_OverflowTrimmed", "Name trimmed"), detail, false, false);
            }

            return new(
                string.Format(_localization.Culture, Text("Studio_OverflowScaled", "{0:0}%"), report.TextScale * 100),
                detail, false, false);
        }
    }

    private void SetCheckingOverflow(bool value)
    {
        _isCheckingOverflow = value;
        OnPropertyChanged(nameof(IsCheckingOverflow));
        _checkOverflowCommand?.NotifyCanExecuteChanged();
    }
}
