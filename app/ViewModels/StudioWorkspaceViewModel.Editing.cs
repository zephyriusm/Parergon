using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private string ReadInput(string key, string original) => HasDraft && _activeDraft!.InputBuffers.TryGetValue(key, out var value) ? value : original;

    private void SetInput(string key, string value, string original) {
        if (!CanEdit) return;
        if (value == original && !IsSaving) _activeDraft!.RemoveInputBuffer(key);
        else _activeDraft!.SetInputBuffer(key, value);
        OnPropertyChanged(nameof(HasPendingInputs));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        SetNotification("");
        RefreshCommands();
    }

    public bool TryApplyInputs() {
        if (!HasDraft || IsBusy || IsSaving || IsModalOpen || _disposed) return false;
        if (!HasPendingInputs) return true;
        var draft = _activeDraft!;
        try {
            var prefix = _selectedNode is null ? null : "studio.node." + _selectedNode.NodeId + ".";
            var fields = new HashSet<string>(StringComparer.Ordinal) { "enabled", "direction", "gap", "literal", "metadata", "mode" };
            if (draft.InputBuffers.Keys.Any(key => key != "studio.name" && key != "studio.description"
                && (prefix is null || !key.StartsWith(prefix, StringComparison.Ordinal) || !fields.Contains(key[prefix.Length..])))) {
                throw new StudioInputException("Studio_UnsupportedBuffer", "Some pending input belongs to an unsupported editor. Apply or discard it first.");
            }
            var metadata = draft.Metadata with { Name = MetadataName, Description = MetadataDescription };
            if (string.IsNullOrWhiteSpace(metadata.Name) || metadata.Name.Any(char.IsControl)) {
                throw new StudioInputException("Studio_InvalidName", "Enter a nonempty template name without control characters.");
            }
            var definition = draft.WorkingDefinition;
            var capabilities = draft.WorkingCapabilities;
            if (_nodeEditor is not null) {
                var result = _structureEditor.UpdateNode(definition, capabilities, _nodeEditor.BuildCandidate());
                definition = result.Definition;
                capabilities = result.Capabilities;
            }
            // Validate metadata and content together before touching either part of the working draft.
            var snapshot = _serializer.CreateSnapshot(definition, capabilities);
            ValidateCandidate(metadata, snapshot);
            draft.UpdateContent(snapshot.Definition, snapshot.Capabilities);
            draft.UpdateMetadata(metadata);
            foreach (var key in draft.InputBuffers.Keys) draft.RemoveInputBuffer(key);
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

    private void ValidateCandidate(TemplateEntryMetadata metadata, TemplateSnapshot snapshot) {
        var id = "567ef1520c5c4ec4bc728a2a90a3a020";
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        _serializer.Serialize(new TemplateLibraryDocument {
            SchemaVersion = TemplateDocumentSerializer.LibrarySchemaVersion,
            TemplateId = id,
            Name = metadata.Name,
            Description = metadata.Description,
            Tags = metadata.Tags,
            Category = metadata.Category,
            ThumbnailId = metadata.ThumbnailId,
            Origin = metadata.Origin,
            Source = TemplateSourceKind.User,
            EntryVersion = 1,
            CurrentRevision = new TemplateRevision { TemplateId = id, ContentRevision = 1, Snapshot = snapshot },
            CreatedAt = now,
            UpdatedAt = now,
        });
    }

    private void DiscardInputs() {
        if (!CanEdit) return;
        foreach (var key in _activeDraft!.InputBuffers.Keys) _activeDraft.RemoveInputBuffer(key);
        ValidationErrors.Clear();
        SetError("");
        SetSelectedNode(_selectedNode);
        RefreshDraftState();
    }

    private RelayCommand AddCommand(StudioNewNodeKind kind) => new(() => AddNode(kind),
        () => CanStructureEdit && SelectedNode?.Node is ContainerNode);

    private void AddNode(StudioNewNodeKind kind) {
        if (!CanStructureEdit || SelectedNode?.Node is not ContainerNode) return;
        RunStructureEdit(() => _structureEditor.AddNode(_activeDraft!.WorkingDefinition,
            _activeDraft.WorkingCapabilities, SelectedNode.NodeId, kind));
    }

    private void RemoveNode() {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false }) return;
        RunStructureEdit(() => _structureEditor.RemoveNode(_activeDraft!.WorkingDefinition,
            _activeDraft.WorkingCapabilities, SelectedNode.NodeId));
    }

    private bool CanMoveNode(int offset) {
        if (!CanStructureEdit || SelectedNode is not { IsRoot: false } node) return false;
        var parent = Flatten(RootNodes).FirstOrDefault(item => item.NodeId == node.ParentNodeId);
        return parent?.Node is ContainerNode { Layout: StackLayout } && node.Index + offset >= 0 && node.Index + offset < parent.Children.Count;
    }

    private void MoveNode(int offset) {
        if (!CanMoveNode(offset)) return;
        RunStructureEdit(() => _structureEditor.MoveNode(_activeDraft!.WorkingDefinition,
            _activeDraft.WorkingCapabilities, SelectedNode!.NodeId, offset));
    }

    private void RunStructureEdit(Func<StudioStructureEditResult> edit) {
        try {
            var result = edit();
            _activeDraft!.UpdateContent(result.Definition, result.Capabilities);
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
