using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Models.Templates.Studio;

public sealed record StudioSaveTarget(string TemplateId, long ExpectedEntryVersion);

public sealed record StudioSaveBaseline(
    TemplateSnapshot Snapshot,
    TemplateEntryMetadata Metadata,
    TemplateLibraryDocument? PublishedDocument);

/// <summary>An isolated editing session. Saving captures a candidate rather than sharing working state.</summary>
public sealed partial class StudioDraft
{
    private readonly object                              _sync = new();
    private readonly TemplateDocumentSerializer          _serializer;
    private readonly bool                                _openedBuiltIn;
    private          TemplateDefinition                  _definition;
    private          TemplateEntryMetadata               _metadata;
    private          string                              _contentSignature;
    private          StudioSaveBaseline?                 _baseline;
    private          StudioSaveTarget?                   _saveTarget;
    private          ImmutableDictionary<string, string> _inputBuffers = ImmutableDictionary<string, string>.Empty;
    private          long                                _bindingGeneration;
    private          long                                _editRevision;
    private          StudioMetadataRevisions             _metadataRevisions = new();
    private          bool                                _isClosed;

    private StudioDraft(TemplateSnapshot snapshot, TemplateEntryMetadata metadata, TemplateOrigin? source,
        TemplateLibraryDocument? published, TemplateDocumentSerializer serializer, bool copy = false,
        bool derivedFromBuiltIn = false, bool snapshotValidated = false)
    {
        _serializer = serializer;
        var captured = snapshotValidated ? snapshot : serializer.ValidateSnapshot(snapshot);
        DraftId = Guid.NewGuid().ToString("N");
        Source = source ?? new TemplateOrigin { DraftId = DraftId };
        _definition = captured.Definition;
        _metadata = CloneMetadata(metadata) with { Category = TemplateCategoryClassifier.Classify(_definition) };
        _contentSignature = captured.ContentHash.ToLowerInvariant();
        if (published is not null)
        {
            _baseline      = new(captured, _metadata, published);
            _openedBuiltIn = published.Source == TemplateSourceKind.BuiltIn;
            if (!_openedBuiltIn)
            {
                _saveTarget = new(published.TemplateId, published.EntryVersion);
            }
        }

        IsFromBuiltIn = _openedBuiltIn || derivedFromBuiltIn;
        if (copy)
        {
            // An untouched copy is clean: closing it leaves nothing behind in the library.
            _baseline = new(captured, _metadata, null);
            IsCopy    = true;
        }

        if (published is null)
        {
            InitialGeneratedName = _metadata.Name.Trim();
        }
    }

    /// <summary>
    /// Opens a library design as a new template of the user's, named <paramref name="copyName"/> and based on the
    /// source. Nothing is written until the first save, which creates the entry; later changes to the source are not followed.
    /// </summary>
    public static StudioDraft CopyFromLibrary(TemplateLibraryDocument document, string copyName,
        TemplateDocumentSerializer? serializer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copyName);
        serializer ??= new TemplateDocumentSerializer();
        var captured = serializer.ValidateDocument(document);
        var origin = new TemplateOrigin
        {
            TemplateId      = captured.TemplateId,
            TemplateName    = captured.Name,
            ContentRevision = captured.CurrentRevision.ContentRevision,
        };
        var metadata = TemplateEntryMetadata.FromDocument(captured) with { Name = copyName.Trim(), Origin = origin };
        return new(captured.CurrentRevision.Snapshot, metadata, origin, null, serializer, copy: true,
            derivedFromBuiltIn: captured.Source == TemplateSourceKind.BuiltIn, snapshotValidated: true);
    }

    /// <summary>An unsaved copy of a library template; its first save creates a new user entry.</summary>
    public bool IsCopy
    {
        get;
    }

    /// <summary>草稿最初是否来自内置模板（用于尚未保存入库前识别只读内置来源）。</summary>
    public bool IsFromBuiltIn
    {
        get;
    }

    public static StudioDraft FromLibrary(TemplateLibraryDocument document,
        TemplateDocumentSerializer? serializer = null)
    {
        serializer ??= new TemplateDocumentSerializer();
        var captured = serializer.ValidateDocument(document);
        return new(captured.CurrentRevision.Snapshot, TemplateEntryMetadata.FromDocument(captured),
            new TemplateOrigin
            {
                TemplateId      = captured.TemplateId,
                TemplateName    = captured.Name,
                ContentRevision = captured.CurrentRevision.ContentRevision,
            }, captured, serializer, snapshotValidated: true);
    }

    public static StudioDraft Create(TemplateSnapshot snapshot, TemplateEntryMetadata metadata,
        TemplateOrigin? source = null, TemplateDocumentSerializer? serializer = null) =>
        new(snapshot, metadata, source, null, serializer ?? new TemplateDocumentSerializer());

    public string DraftId
    {
        get;
    }

    public TemplateOrigin Source
    {
        get;
    }

    /// <summary>创建未入库草稿时自动生成的初始名称，用于判断保存前是否仍保留了自动命名。</summary>
    public string? InitialGeneratedName
    {
        get;
    }

    public bool UsesInitialGeneratedName
    {
        get
        {
            lock (_sync)
            {
                return _saveTarget is null && InitialGeneratedName is { Length: > 0 } initial
                                           && string.Equals(_metadata.Name.Trim(), initial, StringComparison.Ordinal);
            }
        }
    }

    public TemplateDefinition WorkingDefinition
    {
        get
        {
            lock (_sync)
            {
                return _definition;
            }
        }
    }

    /// <summary>The fields Gallery would offer for the working design; derived, never edited.</summary>
    public TemplateCapabilities WorkingCapabilities => TemplateCapabilityCatalog.Derive(WorkingDefinition);

    public TemplateEntryMetadata Metadata
    {
        get
        {
            lock (_sync)
            {
                return _metadata;
            }
        }
    }

    public StudioSaveBaseline? Baseline
    {
        get
        {
            lock (_sync)
            {
                return _baseline;
            }
        }
    }

    public StudioSaveTarget? SaveTarget
    {
        get
        {
            lock (_sync)
            {
                return _saveTarget;
            }
        }
    }

    public long BindingGeneration
    {
        get
        {
            lock (_sync)
            {
                return _bindingGeneration;
            }
        }
    }

    public long EditRevision
    {
        get
        {
            lock (_sync)
            {
                return _editRevision;
            }
        }
    }

    public bool IsClosed
    {
        get
        {
            lock (_sync)
            {
                return _isClosed;
            }
        }
    }

    public ImmutableDictionary<string, string> InputBuffers
    {
        get
        {
            lock (_sync)
            {
                return _inputBuffers;
            }
        }
    }

    public bool HasUnsavedChanges
    {
        get
        {
            lock (_sync)
            {
                return _inputBuffers.Count != 0 || _baseline is null
                                                || !string.Equals(_contentSignature, _baseline.Snapshot.ContentHash,
                                                    StringComparison.OrdinalIgnoreCase)
                                                || !_metadata.HasSameValues(_baseline.Metadata);
            }
        }
    }

    internal SemaphoreSlim SaveGate
    {
        get;
    } = new(1, 1);

    public void UpdateContent(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var capturedDefinition = definition with { };
        var signature          = ContentSignature(capturedDefinition);
        lock (_sync)
        {
            EnsureOpen();
            if (_contentSignature == signature)
            {
                return;
            }

            var nextRevision = checked(_editRevision + 1);
            _definition = capturedDefinition;
            var metadata = _metadata with { Category = TemplateCategoryClassifier.Classify(capturedDefinition) };
            TrackMetadataChanges(metadata, nextRevision);
            _metadata         = metadata;
            _contentSignature = signature;
            _editRevision     = nextRevision;
            ClearHistory();
        }
    }

    public void UpdateMetadata(TemplateEntryMetadata metadata)
    {
        var captured = CloneMetadata(metadata);
        lock (_sync)
        {
            EnsureOpen();
            captured = captured with { Category = TemplateCategoryClassifier.Classify(_definition) };
            if (_metadata.HasSameValues(captured))
            {
                return;
            }

            var nextRevision = checked(_editRevision + 1);
            TrackMetadataChanges(captured, nextRevision);
            _metadata     = captured;
            _editRevision = nextRevision;
            ClearHistory();
        }
    }

    public void SetInputBuffer(string key, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            EnsureOpen();
            if (_inputBuffers.TryGetValue(key, out var current) && current == text)
            {
                return;
            }

            var nextInputRevision = checked(_inputRevision + 1);
            _inputBuffers  = _inputBuffers.SetItem(key, text);
            _inputRevision = nextInputRevision;
        }
    }

    public void RemoveInputBuffer(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_sync)
        {
            EnsureOpen();
            if (!_inputBuffers.ContainsKey(key))
            {
                return;
            }

            var nextInputRevision = checked(_inputRevision + 1);
            _inputBuffers  = _inputBuffers.Remove(key);
            _inputRevision = nextInputRevision;
        }
    }

    /// <summary>Explicit target changes invalidate callbacks and queued commands without replacing the working draft.</summary>
    public void RebindSaveTarget(StudioSaveTarget? target)
    {
        if (target is not null && (target.ExpectedEntryVersion < 1
                                   || !Guid.TryParseExact(target.TemplateId, "N", out var id) || id == Guid.Empty
                                   || id.ToString("N") != target.TemplateId))
        {
            throw new ArgumentException("A save target requires a user template identity and a positive entry version.",
                nameof(target));
        }

        lock (_sync)
        {
            EnsureOpen();
            _bindingGeneration = checked(_bindingGeneration + 1);
            _saveTarget        = target;
        }
    }

    public void Close()
    {
        lock (_sync)
        {
            if (_isClosed)
            {
                return;
            }

            _bindingGeneration = checked(_bindingGeneration + 1);
            _isClosed          = true;
            ClearHistory();
        }
    }

    internal StudioSaveCapture CaptureSave()
    {
        lock (_sync)
        {
            EnsureOpen();
            if (_inputBuffers.Count != 0)
            {
                throw new InvalidOperationException("Apply or discard input buffers before saving.");
            }

            var snapshot = _serializer.CreateSnapshot(_definition);
            var origin = _saveTarget is { } target
                ? new TemplateOrigin
                {
                    TemplateId = target.TemplateId,
                    TemplateName =
                        _baseline?.PublishedDocument?.TemplateId == target.TemplateId
                            ? _baseline.PublishedDocument.Name
                            : null,
                    ContentRevision = _baseline?.PublishedDocument?.TemplateId == target.TemplateId
                        ? _baseline.PublishedDocument.CurrentRevision.ContentRevision
                        : null,
                }
                : Source;
            return new(DraftId, _bindingGeneration, _saveTarget, snapshot, CloneMetadata(_metadata), origin,
                _openedBuiltIn && _saveTarget is null, _metadataRevisions);
        }
    }

    internal void EnsureCaptureIsCurrent(StudioSaveCapture capture)
    {
        lock (_sync)
        {
            EnsureOpen();
            if (!MatchesBinding(capture))
            {
                throw new InvalidOperationException(
                    "The captured save binding is stale. Save again from the current draft.");
            }
        }
    }

    internal bool AcceptSaved(StudioSaveCapture capture, TemplateLibraryDocument document)
    {
        lock (_sync)
        {
            if (_isClosed || !MatchesBinding(capture))
            {
                return false;
            }

            var writtenMetadata = TemplateEntryMetadata.FromDocument(document);
            var nextGeneration = _saveTarget?.TemplateId == document.TemplateId
                ? _bindingGeneration
                : checked(_bindingGeneration + 1);
            _metadata = MergeMetadata(_metadata, writtenMetadata, _metadataRevisions, capture.MetadataRevisions) with
            {
                Category = TemplateCategoryClassifier.Classify(_definition),
            };
            _baseline          = new(document.CurrentRevision.Snapshot, writtenMetadata, document);
            _saveTarget        = new(document.TemplateId, document.EntryVersion);
            _bindingGeneration = nextGeneration;
            return true;
        }
    }

    private bool MatchesBinding(StudioSaveCapture capture) => capture.DraftId == DraftId
                                                              && capture.BindingGeneration == _bindingGeneration &&
                                                              capture.Target == _saveTarget;

    private void EnsureOpen()
    {
        if (_isClosed)
        {
            throw new ObjectDisposedException(nameof(StudioDraft));
        }
    }

    private string ContentSignature(TemplateDefinition definition)
    {
        try
        {
            return _serializer.ComputeContentHash(definition);
        }
        catch (JsonException)
        {
            // A structurally incomplete design is a valid editor working state.
            // It remains dirty and cannot become a published snapshot until repaired.
            return "invalid:" + JsonSerializer.Serialize(definition, TemplateDocumentSerializer.Options);
        }
    }

    private static TemplateEntryMetadata CloneMetadata(TemplateEntryMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return metadata with { Origin = metadata.Origin is { } origin ? origin with { } : null };
    }

    private static TemplateEntryMetadata MergeMetadata(TemplateEntryMetadata current, TemplateEntryMetadata written,
        StudioMetadataRevisions currentRevisions, StudioMetadataRevisions capturedRevisions) => current with
    {
        Name = currentRevisions.Name == capturedRevisions.Name ? written.Name : current.Name,
        Description =
        currentRevisions.Description == capturedRevisions.Description ? written.Description : current.Description,
        Tags = currentRevisions.Tags == capturedRevisions.Tags ? written.Tags : current.Tags,
        Category = currentRevisions.Category == capturedRevisions.Category ? written.Category : current.Category,
        PreviewSample =
        currentRevisions.PreviewSample == capturedRevisions.PreviewSample
            ? written.PreviewSample
            : current.PreviewSample,
        Origin = currentRevisions.Origin == capturedRevisions.Origin ? written.Origin : current.Origin,
    };
}

internal sealed record StudioSaveCapture(
    string DraftId,
    long BindingGeneration,
    StudioSaveTarget? Target,
    TemplateSnapshot Snapshot,
    TemplateEntryMetadata Metadata,
    TemplateOrigin NewEntryOrigin,
    bool RequiresSaveAs,
    StudioMetadataRevisions MetadataRevisions);

internal sealed record StudioMetadataRevisions
{
    public long Name
    {
        get;
        init;
    }

    public long Description
    {
        get;
        init;
    }

    public long Tags
    {
        get;
        init;
    }

    public long Category
    {
        get;
        init;
    }

    public long PreviewSample
    {
        get;
        init;
    }

    public long Origin
    {
        get;
        init;
    }
}
