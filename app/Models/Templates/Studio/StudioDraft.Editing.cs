using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Models.Templates.Studio;

/// <summary>A command's immutable source, including its draft, save binding and input generation.</summary>
public sealed class StudioEditCapture
{
    internal StudioEditCapture(StudioDraft owner, long bindingGeneration, long editRevision, long inputRevision,
        TemplateDefinition definition, TemplateEntryMetadata metadata,
        string? selectedNodeId, string? selectedInfoBarId)
    {
        Owner             = owner;
        BindingGeneration = bindingGeneration;
        EditRevision      = editRevision;
        InputRevision     = inputRevision;
        Definition        = definition;
        Metadata          = metadata;
        SelectedNodeId    = selectedNodeId;
        SelectedInfoBarId = selectedInfoBarId;
    }

    internal StudioDraft Owner
    {
        get;
    }

    internal long BindingGeneration
    {
        get;
    }

    internal long InputRevision
    {
        get;
    }

    internal string? SelectedNodeId
    {
        get;
    }

    internal string? SelectedInfoBarId
    {
        get;
    }

    public long EditRevision
    {
        get;
    }

    public TemplateDefinition Definition
    {
        get;
    }

    public TemplateEntryMetadata Metadata
    {
        get;
    }
}

public sealed record StudioHistoryResult(string? SelectedNodeId, string? SelectedInfoBarId = null);

public sealed partial class StudioDraft
{
    private const    int                      HistoryLimit = 100;
    private readonly List<StudioHistoryEntry> _undo        = [];
    private readonly List<StudioHistoryEntry> _redo        = [];
    private          long                     _inputRevision;
    private          string?                  _lastMergeKey;

    public bool CanUndo
    {
        get
        {
            lock (_sync)
            {
                return !_isClosed && _inputBuffers.Count == 0 && _undo.Count != 0;
            }
        }
    }

    public bool CanRedo
    {
        get
        {
            lock (_sync)
            {
                return !_isClosed && _inputBuffers.Count == 0 && _redo.Count != 0;
            }
        }
    }

    public StudioEditCapture CaptureEdit(string? selectedNodeId = null, string? selectedInfoBarId = null)
    {
        lock (_sync)
        {
            EnsureOpen();
            return new(this, _bindingGeneration, _editRevision, _inputRevision,
                _definition, _metadata, selectedNodeId, selectedInfoBarId);
        }
    }

    /// <summary>Validates and publishes a whole command. Failure preserves content, inputs and history.</summary>
    /// <param name="mergeKey">
    /// Consecutive live edits with the same key fold into one undo step, so typing a value
    /// is undone as a whole. Any other command, undo or redo ends the run.
    /// </param>
    public bool CommitEdit(StudioEditCapture capture, TemplateDefinition definition, TemplateEntryMetadata metadata,
        string? selectedNodeId = null,
        string? selectedInfoBarId = null, string? mergeKey = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        var snapshot = _serializer.CreateSnapshot(definition);
        var capturedMetadata = Capture(metadata) with
        {
            Category = TemplateCategoryClassifier.Classify(snapshot.Definition)
        };
        ValidateEditMetadata(snapshot, capturedMetadata);
        if (selectedNodeId is not null && !ContainsNode(snapshot.Definition, selectedNodeId))
        {
            throw new InvalidOperationException("The command selection is not in the resulting design.");
        }

        if (selectedInfoBarId is not null)
        {
            var bar = snapshot.Definition.FindBar(selectedInfoBarId)
                      ?? throw new InvalidOperationException("The command InfoBar is not in the resulting design.");
            if (selectedNodeId is not null && !ContainsNode(bar.Root, selectedNodeId))
            {
                throw new InvalidOperationException("The selected node does not belong to the command InfoBar.");
            }
        }

        lock (_sync)
        {
            EnsureOpen();
            if (!ReferenceEquals(capture.Owner, this) || capture.BindingGeneration != _bindingGeneration
                                                      || capture.EditRevision != _editRevision ||
                                                      capture.InputRevision != _inputRevision
                                                      || !ReferenceEquals(capture.Definition, _definition)
                                                      || !ReferenceEquals(capture.Metadata, _metadata))
            {
                throw new InvalidOperationException(
                    "The Studio draft or pending input changed after this command was captured.");
            }

            var contentChanged =
                !string.Equals(_contentSignature, snapshot.ContentHash, StringComparison.OrdinalIgnoreCase);
            var changed           = contentChanged || !_metadata.HasSameValues(capturedMetadata);
            var nextRevision      = changed ? checked(_editRevision + 1) : _editRevision;
            var nextInputRevision = _inputBuffers.Count == 0 ? _inputRevision : checked(_inputRevision + 1);
            if (changed)
            {
                var before = CurrentEditState();
                var after = new StudioEditState(contentChanged ? snapshot.Definition : _definition,
                    capturedMetadata, snapshot.ContentHash);
                // _lastMergeKey is set only while the run's own entry is the newest undo step.
                if (mergeKey is not null && mergeKey == _lastMergeKey && _undo.Count != 0 && _redo.Count == 0)
                {
                    var previous = _undo[^1];
                    if (string.Equals(previous.Before.Signature, after.Signature, StringComparison.OrdinalIgnoreCase)
                        && previous.Before.Metadata.HasSameValues(after.Metadata))
                    {
                        // The run returned to where it started: nothing is left to undo.
                        _undo.RemoveAt(_undo.Count - 1);
                        mergeKey = null;
                    }
                    else
                    {
                        _undo[^1] = previous with
                        {
                            After = after,
                            AfterSelectedNodeId = selectedNodeId,
                            AfterSelectedInfoBarId = selectedInfoBarId
                        };
                    }
                }
                else
                {
                    _undo.Add(new(before, after, capture.SelectedNodeId, selectedNodeId,
                        capture.SelectedInfoBarId, selectedInfoBarId));
                    if (_undo.Count > HistoryLimit)
                    {
                        _undo.RemoveAt(0);
                    }
                }

                _redo.Clear();
                PublishEditState(after, nextRevision);
                _lastMergeKey = mergeKey;
            }
            else if (mergeKey is null || mergeKey != _lastMergeKey)
            {
                _lastMergeKey = null;
            }

            _inputBuffers  = ImmutableDictionary<string, string>.Empty;
            _inputRevision = nextInputRevision;
            return changed;
        }
    }

    public StudioHistoryResult? Undo() => RestoreHistory(_undo, _redo, undo: true);
    public StudioHistoryResult? Redo() => RestoreHistory(_redo, _undo, undo: false);

    private StudioHistoryResult? RestoreHistory(List<StudioHistoryEntry> source, List<StudioHistoryEntry> destination,
        bool undo)
    {
        lock (_sync)
        {
            EnsureOpen();
            if (_inputBuffers.Count != 0)
            {
                throw new InvalidOperationException("Apply or discard pending input before undo or redo.");
            }

            if (source.Count == 0)
            {
                return null;
            }

            var nextRevision = checked(_editRevision + 1);
            _lastMergeKey = null;
            var entry    = source[^1];
            var from     = undo ? entry.After : entry.Before;
            var to       = undo ? entry.Before : entry.After;
            // A save may adopt a new name/origin. History changes only metadata fields edited by this command.
            var metadata = MergeHistoryMetadata(_metadata, from.Metadata, to.Metadata);
            var current  = CurrentEditState();
            var restored = to with { Metadata = metadata };
            PublishEditState(restored, nextRevision);
            source.RemoveAt(source.Count - 1);
            // Record the actual boundary, including metadata adopted by a save between history operations.
            destination.Add(undo
                ? entry with { Before = restored, After = current }
                : entry with { Before = current, After = restored });
            return new(undo ? entry.BeforeSelectedNodeId : entry.AfterSelectedNodeId,
                undo ? entry.BeforeSelectedInfoBarId : entry.AfterSelectedInfoBarId);
        }
    }

    private StudioEditState CurrentEditState() => new(_definition, _metadata, _contentSignature);

    private void PublishEditState(StudioEditState state, long revision)
    {
        var metadata = state.Metadata with { Category = TemplateCategoryClassifier.Classify(state.Definition) };
        TrackMetadataChanges(metadata, revision);
        _definition       = state.Definition;
        _metadata         = metadata;
        _contentSignature = state.Signature;
        _editRevision     = revision;
    }

    private void TrackMetadataChanges(TemplateEntryMetadata metadata, long revision)
    {
        _metadataRevisions = _metadataRevisions with
        {
            Name = _metadata.Name != metadata.Name ? revision : _metadataRevisions.Name,
            Description = _metadata.Description != metadata.Description ? revision : _metadataRevisions.Description,
            Tags =
            !_metadata.Tags.SequenceEqual(metadata.Tags, StringComparer.Ordinal) ? revision : _metadataRevisions.Tags,
            Category = _metadata.Category != metadata.Category ? revision : _metadataRevisions.Category,
            PreviewSample = _metadata.PreviewSample != metadata.PreviewSample ? revision : _metadataRevisions.PreviewSample,
            Origin = _metadata.Origin != metadata.Origin ? revision : _metadataRevisions.Origin,
        };
    }

    private static TemplateEntryMetadata MergeHistoryMetadata(TemplateEntryMetadata current,
        TemplateEntryMetadata from, TemplateEntryMetadata to) => current with
    {
        Name = from.Name != to.Name ? to.Name : current.Name,
        Description = from.Description != to.Description ? to.Description : current.Description,
        Tags = !from.Tags.SequenceEqual(to.Tags, StringComparer.Ordinal) ? to.Tags : current.Tags,
        Category = from.Category != to.Category ? to.Category : current.Category,
        PreviewSample = from.PreviewSample != to.PreviewSample ? to.PreviewSample : current.PreviewSample,
        Origin = from.Origin != to.Origin ? to.Origin : current.Origin,
    };

    private void ClearHistory()
    {
        _lastMergeKey = null;
        _undo.Clear();
        _redo.Clear();
    }

    private void ValidateEditMetadata(TemplateSnapshot snapshot, TemplateEntryMetadata metadata)
    {
        const string id  = "567ef1520c5c4ec4bc728a2a90a3a020";
        var          now = DateTimeOffset.UnixEpoch.AddDays(1);
        _serializer.Serialize(new TemplateLibraryDocument
        {
            SchemaVersion   = TemplateDocumentSerializer.LibrarySchemaVersion,
            TemplateId      = id,
            Name            = metadata.Name,
            Description     = metadata.Description,
            Tags            = metadata.Tags,
            Category        = metadata.Category,
            PreviewSample   = metadata.PreviewSample,
            Origin          = metadata.Origin,
            Source          = TemplateSourceKind.User,
            EntryVersion    = 1,
            CurrentRevision = new TemplateRevision { TemplateId = id, ContentRevision = 1, Snapshot = snapshot },
            CreatedAt       = now,
            UpdatedAt       = now,
        });
    }

    private static bool ContainsNode(TemplateDefinition definition, string id) =>
        definition.InfoBars.Any(bar => ContainsNode(bar.Root, id));

    private static bool ContainsNode(DesignNode node, string id) => node.NodeId == id
                                                                    || node is ContainerNode container &&
                                                                    container.Children.Any(child =>
                                                                        ContainsNode(child.Node, id));

    private sealed record StudioEditState(
        TemplateDefinition Definition,
        TemplateEntryMetadata Metadata,
        string Signature);

    private sealed record StudioHistoryEntry(
        StudioEditState Before,
        StudioEditState After,
        string? BeforeSelectedNodeId,
        string? AfterSelectedNodeId,
        string? BeforeSelectedInfoBarId,
        string? AfterSelectedInfoBarId);
}
