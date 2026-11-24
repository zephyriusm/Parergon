using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel
{
    private string ReadInput(string key, string original) =>
        HasDraft && _activeDraft!.InputBuffers.TryGetValue(key, out var value) ? value : original;

    /// <summary>Delay between the last keystroke and the live commit; tests may shorten it.</summary>
    internal TimeSpan LiveApplyDelay
    {
        get;
        set;
    } = TimeSpan.FromMilliseconds(250);

    /// <summary>The pending live commit, for callers that must observe its result.</summary>
    public Task LiveApplyWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    private void SetInput(string key, string value, string original)
    {
        if (!CanEdit)
        {
            return;
        }

        ClearErrorLocation();
        if (value == original && !IsSaving)
        {
            _activeDraft!.RemoveInputBuffer(key);
        }
        else
        {
            _activeDraft!.SetInputBuffer(key, value);
        }

        OnPropertyChanged(nameof(HasPendingInputs));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        SetNotification("");
        if (!HasPendingInputs)
        {
            ValidationErrors.Clear();
            SetError("");
        }

        RefreshCommands();
        RefreshFeedback();
        ScheduleLiveApply();
    }

    /// <summary>Ends the current typing run: the next live edit starts a new undo step.</summary>
    public void SealLiveEdit() => _liveSession++;

    /// <summary>A field was left or confirmed: publish it now and close its undo step.</summary>
    public void CompleteTyping()
    {
        CancelLiveApply();
        if (HasPendingInputs && CanEdit && !IsSaving)
        {
            ApplyInputs(live: true);
        }

        SealLiveEdit();
    }

    private void ScheduleLiveApply()
    {
        CancelLiveApply();
        if (!HasPendingInputs || IsSaving || _disposed)
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _liveApplyCancellation = cancellation;
        LiveApplyWork          = RunLiveApplyAsync(cancellation);
    }

    private async Task RunLiveApplyAsync(CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(LiveApplyDelay, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_liveApplyCancellation, cancellation))
            {
                _liveApplyCancellation = null;
            }

            cancellation.Dispose();
        }

        if (!_disposed && HasDraft && !IsSaving)
        {
            ApplyInputs(live: true);
        }
    }

    private void CancelLiveApply()
    {
        var cancellation = _liveApplyCancellation;
        _liveApplyCancellation = null;
        cancellation?.Cancel();
    }

    /// <summary>
    /// Publishes pending input before a command that needs the current design (selection,
    /// structure, history). Input that does not validate is dropped: the design keeps its last valid state.
    /// </summary>
    private void SettleInputs()
    {
        CancelLiveApply();
        SealLiveEdit();
        if (!HasPendingInputs || !CanEdit || IsSaving)
        {
            return;
        }

        if (!ApplyInputs(live: true))
        {
            DiscardInputs();
        }
    }

    /// <summary>Publishes pending input now; a failure is reported at its field.</summary>
    public bool TryApplyInputs()
    {
        CancelLiveApply();
        return ApplyInputs(live: false);
    }

    private bool ApplyInputs(bool live)
    {
        if (!HasDraft || IsBusy || IsSaving || IsModalOpen || _disposed)
        {
            return false;
        }

        if (!HasPendingInputs)
        {
            return true;
        }

        var draft = _activeDraft!;
        try
        {
            var capture = draft.CaptureEdit(_selectedNode?.NodeId, SelectedPlacement?.InfoBarId);
            var prefix  = _selectedNode is null ? null : "studio.node." + _selectedNode.NodeId + ".";
            var fields = new HashSet<string>(StringComparer.Ordinal)
            {
                "displayName",
                "enabled",
                "direction",
                "gap",
                "content",
                "mainAlign",
                "crossAlign"
            };
            var styleKey = _selectedNode is null
                ? null
                : StudioTextStyleEditorViewModel.InputPrefix + _selectedNode.NodeId;
            var panelPrefix = _selectedNode is null
                ? null
                : StudioObjectPanelViewModel.InputPrefix + _selectedNode.NodeId + ".";
            if (draft.InputBuffers.Keys.Any(key =>
                    !key.StartsWith(StudioLayoutPanelViewModel.InputPrefix, StringComparison.Ordinal)
                    && key is not ("studio.name" or "studio.description" or "studio.tags") && key != styleKey
                    && (panelPrefix is null || !key.StartsWith(panelPrefix, StringComparison.Ordinal))
                    && (prefix is null || !key.StartsWith(prefix, StringComparison.Ordinal) ||
                        !fields.Contains(key[prefix.Length..]))))
            {
                throw new StudioInputException("Studio_UnsupportedBuffer",
                    "Some pending input belongs to an unsupported editor. Apply or discard it first.");
            }

            var metadata = capture.Metadata with
            {
                Name = MetadataName,
                Description = MetadataDescription,
                Tags =
                [
                    .. MetadataTags
                        .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Distinct(StringComparer.Ordinal)
                ]
            };
            if (string.IsNullOrWhiteSpace(metadata.Name) || metadata.Name.Any(char.IsControl))
            {
                throw new StudioInputException("Studio_InvalidName",
                    "Enter a nonempty template name without control characters.");
            }

            var definition = capture.Definition;
            if (_nodeEditor is not null)
            {
                var result = _structureEditor.UpdateNode(definition, _nodeEditor.BuildCandidate());
                definition = result.Definition;
            }

            if (_selectedNode is not null && draft.InputBuffers.TryGetValue(ContentKey(_selectedNode.NodeId),
                                              out var contentJson)
                                          && FindNode(definition, _selectedNode.NodeId) is TextNode written)
            {
                var content = System.Text.Json.JsonSerializer.Deserialize<DesignTextContent>(contentJson,
                    Services.Templates.Documents.TemplateDocumentSerializer.Options)!;
                if (content.Segments.Length == 0)
                {
                    throw new StudioInputException("Studio_InvalidContent", "Add at least one field or piece of text.");
                }

                definition = _structureEditor.UpdateNode(definition, written with { Content = content }).Definition;
            }

            if (_textStyleEditor is { HasChanges: true } style && _selectedNode is not null
                                                               && FindNode(definition, _selectedNode.NodeId) is
                                                                   { } styled)
            {
                var result = _structureEditor.UpdateNodeStyle(definition, style.BuildCandidate(styled));
                definition = result.Definition;
            }

            if (_objectPanel is { HasChanges: true } panel && _selectedNode is not null
                                                           && FindNode(definition, _selectedNode.NodeId) is { } shaped)
            {
                definition = _structureEditor.UpdateNode(definition, panel.BuildCandidate(shaped)).Definition;
                if (panel.IsInfoBarRoot && definition.FindBar(_selectedNode.InfoBarId) is { } bar &&
                    panel.BuildBarCandidate(bar) is { } changedBar)
                {
                    definition = definition with { InfoBars = [changedBar] };
                }
            }

            if (_layoutPanel is { HasChanges: true } layout)
            {
                definition = layout.BuildCandidate(definition);
            }

            var mergeKey = _liveSession.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|"
                + string.Join(",", draft.InputBuffers.Keys.Order(StringComparer.Ordinal));
            draft.CommitEdit(capture, definition, metadata, _selectedNode?.NodeId, SelectedPlacement?.InfoBarId,
                mergeKey);
            ValidationErrors.Clear();
            SetError("");
            _displayedDefinition = null;
            RefreshDraftState();
            return true;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            // While typing, the error is shown beside the field without moving focus or the inspector.
            ReportFailure(exception, reveal: !live);
            return false;
        }
    }

    private void DiscardInputs()
    {
        CancelLiveApply();
        if (!CanEdit)
        {
            return;
        }

        foreach (var key in _activeDraft!.InputBuffers.Keys)
        {
            _activeDraft.RemoveInputBuffer(key);
        }

        ValidationErrors.Clear();
        SetError("");
        SetSelectedNode(_selectedNode);
        RefreshLayoutPanel(rebuild: true);
        RefreshDraftState();
    }

    private RelayCommand AddCommand(StudioNewNodeKind kind) => new(() => AddNode(kind), () => CanAddNode);

    /// <summary>
    /// A new object goes right after the selected one, along its parent's direction. An info bar root or an
    /// empty container takes it inside; to add into a filled container, select one of its objects or drag.
    /// </summary>
    private bool CanAddNode => CanStructureEdit && SelectedNode is { } node
                                                && (AddsInside(node) || Parent(node)?.Node is ContainerNode
                                                {
                                                    Layout: StackLayout
                                                });

    private static bool AddsInside(StudioNodeViewModel node) =>
        node.IsRoot || node.Node is ContainerNode { Children.Length: 0 };

    private void AddNode(StudioNewNodeKind kind)
    {
        if (!CanAddNode)
        {
            return;
        }

        var node = SelectedNode!;
        if (AddsInside(node))
        {
            RunStructureEdit(capture => _structureEditor.AddNode(capture.Definition, node.NodeId, kind));
        }
        else
        {
            var parentId = node.ParentNodeId!;
            var index    = node.Index + 1;
            RunStructureEdit(capture =>
            {
                var added = _structureEditor.AddNode(capture.Definition, parentId, kind);
                return _structureEditor.MoveNode(added.Definition, added.SelectedNodeId!, parentId, index,
                    new ChildLayout());
            });
        }

        // The new object is selected; its name can be typed straight away.
        if (SelectedNode is { } added && added.NodeId != node.NodeId)
        {
            RequestNameFocus();
        }
    }

    private bool CanMoveNode(int offset)
    {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false } node)
        {
            return false;
        }

        var parent = Flatten(RootNodes).FirstOrDefault(item => item.NodeId == node.ParentNodeId);
        return parent?.Node is ContainerNode { Layout: StackLayout } && node.Index + offset >= 0 &&
               node.Index + offset < parent.Children.Count;
    }

    private void MoveNode(int offset)
    {
        if (!CanMoveNode(offset))
        {
            return;
        }

        RunStructureEdit(capture => _structureEditor.MoveNode(capture.Definition, SelectedNode!.NodeId, offset));
    }

    private void RunStructureEdit(Func<StudioEditCapture, StudioStructureEditResult> edit)
    {
        SettleInputs();
        if (!CanStructureEdit)
        {
            return;
        }

        try
        {
            var draft   = _activeDraft!;
            var capture = draft.CaptureEdit(_selectedNode?.NodeId, SelectedPlacement?.InfoBarId);
            var result  = edit(capture);
            // The selection scope follows the selected node, which a structure command may move to another InfoBar.
            var owner = result.SelectedNodeId is { } selectedId
                ? result.Definition.InfoBars.FirstOrDefault(bar => ContainsNode(bar.Root, selectedId))
                : result.Definition.FindBar(SelectedPlacement?.InfoBarId);
            draft.CommitEdit(capture, result.Definition, capture.Metadata, result.SelectedNodeId, owner?.Id);
            SetError("");
            SetNotification("");
            ValidationErrors.Clear();
            RebuildTree(result.SelectedNodeId);
            RefreshDraftState();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            ReportFailure(exception);
        }
    }
}
