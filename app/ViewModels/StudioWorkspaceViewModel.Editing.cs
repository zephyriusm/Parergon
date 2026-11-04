using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private string ReadInput(string key, string original) => HasDraft && _activeDraft!.InputBuffers.TryGetValue(key, out var value) ? value : original;

    private void SetInput(string key, string value, string original) {
        if (!CanEdit) return;
        ClearErrorLocation();
        if (value == original && !IsSaving) _activeDraft!.RemoveInputBuffer(key);
        else _activeDraft!.SetInputBuffer(key, value);
        OnPropertyChanged(nameof(HasPendingInputs));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        SetNotification("");
        RefreshCommands();
        RefreshFeedback();
    }

    public bool TryApplyInputs() {
        if (!HasDraft || IsBusy || IsSaving || IsModalOpen || _disposed) return false;
        if (!HasPendingInputs) return true;
        var draft = _activeDraft!;
        try {
            var capture = draft.CaptureEdit(_selectedNode?.NodeId, SelectedPlacement?.PlacementId);
            var prefix = _selectedNode is null ? null : "studio.node." + _selectedNode.NodeId + ".";
            var fields = new HashSet<string>(StringComparer.Ordinal) { "displayName", "enabled", "direction", "gap", "literal", "metadata", "mode" };
            if (draft.InputBuffers.Keys.Any(key => !key.StartsWith(StudioDesignInspectorViewModel.InputPrefix, StringComparison.Ordinal)
                && key != "studio.name" && key != "studio.description"
                && (prefix is null || !key.StartsWith(prefix, StringComparison.Ordinal) || !fields.Contains(key[prefix.Length..])))) {
                throw new StudioInputException("Studio_UnsupportedBuffer", "Some pending input belongs to an unsupported editor. Apply or discard it first.");
            }
            var metadata = capture.Metadata with { Name = MetadataName, Description = MetadataDescription };
            if (string.IsNullOrWhiteSpace(metadata.Name) || metadata.Name.Any(char.IsControl)) {
                throw new StudioInputException("Studio_InvalidName", "Enter a nonempty template name without control characters.");
            }
            var definition = capture.Definition;
            var capabilities = capture.Capabilities;
            if (_nodeEditor is not null) {
                var result = _structureEditor.UpdateNode(definition, capabilities, _nodeEditor.BuildCandidate());
                definition = result.Definition;
                capabilities = result.Capabilities;
            }
            if (_designInspector is not null) {
                var candidate = _designInspector.BuildCandidate(definition, capabilities, metadata);
                definition = candidate.Definition;
                capabilities = candidate.Capabilities;
                metadata = candidate.Metadata;
            }
            draft.CommitEdit(capture, definition, capabilities, metadata, _selectedNode?.NodeId, SelectedPlacement?.PlacementId);
            ValidationErrors.Clear();
            SetError("");
            _displayedDefinition = null;
            RefreshDraftState();
            return true;
        } catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) {
            ReportFailure(exception);
            return false;
        }
    }

    private void DiscardInputs() {
        if (!CanEdit) return;
        foreach (var key in _activeDraft!.InputBuffers.Keys) _activeDraft.RemoveInputBuffer(key);
        ValidationErrors.Clear();
        SetError("");
        SetSelectedNode(_selectedNode);
        ResetDesignInspector();
        RefreshDraftState();
    }

    private RelayCommand AddCommand(StudioNewNodeKind kind) => new(() => AddNode(kind),
        () => CanStructureEdit && SelectedNode?.Node is ContainerNode);

    private void AddNode(StudioNewNodeKind kind) {
        if (!CanStructureEdit || SelectedNode?.Node is not ContainerNode) return;
        RunStructureEdit(capture => _structureEditor.AddNode(capture.Definition,
            capture.Capabilities, SelectedNode.NodeId, kind));
    }

    private void RemoveNode() {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false }) return;
        RunStructureEdit(capture => _structureEditor.RemoveNode(capture.Definition,
            capture.Capabilities, SelectedNode.NodeId));
    }

    private bool CanMoveNode(int offset) {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false } node) return false;
        var parent = Flatten(RootNodes).FirstOrDefault(item => item.NodeId == node.ParentNodeId);
        return parent?.Node is ContainerNode { Layout: StackLayout } && node.Index + offset >= 0 && node.Index + offset < parent.Children.Count;
    }

    private void MoveNode(int offset) {
        if (!CanMoveNode(offset)) return;
        RunStructureEdit(capture => _structureEditor.MoveNode(capture.Definition,
            capture.Capabilities, SelectedNode!.NodeId, offset));
    }

    private void RunStructureEdit(Func<StudioEditCapture, StudioStructureEditResult> edit) {
        try {
            var draft = _activeDraft!;
            var capture = draft.CaptureEdit(_selectedNode?.NodeId, SelectedPlacement?.PlacementId);
            var result = edit(capture);
            var placement = result.Definition.Placements.FirstOrDefault(item => item.PlacementId == SelectedPlacement?.PlacementId);
            draft.CommitEdit(capture, result.Definition, result.Capabilities, capture.Metadata, result.SelectedNodeId, placement?.PlacementId);
            SetError("");
            SetNotification("");
            ValidationErrors.Clear();
            RebuildTree(result.SelectedNodeId);
            RefreshDraftState();
        } catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) {
            ReportFailure(exception);
        }
    }
}
