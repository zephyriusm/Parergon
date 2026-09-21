using Watermark.App.Models.Templates;
using Watermark.App.Models.WatermarkEditing;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Coordinates versioned snapshots and disk persistence without owning UI state.
/// An applied Content draft is required; the Inspector coordinates its validation.
/// </summary>
public sealed class UserTemplateService {
    private readonly UserTemplateSerializer _serializer;
    private readonly IUserTemplateRepository _repository;
    private readonly TimeProvider _timeProvider;

    public UserTemplateService(
        UserTemplateSerializer serializer,
        IUserTemplateRepository repository,
        TimeProvider? timeProvider = null) {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) {
        return _repository.LoadAllAsync(cancellationToken);
    }

    public async Task<UserTemplateDocument> RenameAsync(
        UserTemplateDocument document,
        string name,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = _serializer.Deserialize(_serializer.Serialize(document));
        var now = _timeProvider.GetUtcNow();
        var renamed = snapshot with {
            Name = name.Trim(),
            UpdatedAt = now > snapshot.UpdatedAt ? now : snapshot.UpdatedAt.AddTicks(1),
        };
        // Use the version displayed by the browser so a rename cannot silently
        // overwrite an update that happened after the catalog was loaded.
        await _repository.UpdateAsync(renamed, cancellationToken, snapshot.UpdatedAt).ConfigureAwait(false);
        return renamed;
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default) {
        return _repository.DeleteAsync(id, cancellationToken);
    }

    public async Task<TemplateEditSession> LoadSessionAsync(string id, CancellationToken cancellationToken = default) {
        var document = await _repository.LoadAsync(id, cancellationToken).ConfigureAwait(false);
        return OpenSession(document);
    }

    public TemplateEditSession OpenSession(UserTemplateDocument document) {
        ArgumentNullException.ThrowIfNull(document);
        // Cross the protocol boundary to validate and detach all nested snapshots.
        var snapshot = _serializer.Deserialize(_serializer.Serialize(document));
        return new TemplateEditSession(
            snapshot.Id,
            snapshot.PresetId,
            snapshot.Name,
            snapshot.BaseTemplateSnapshot,
            _serializer.ResolveCapabilities(snapshot),
            snapshot.SavedOverrides,
            snapshot.DefaultsSnapshot,
            snapshot.UpdatedAt);
    }

    public async Task<UserTemplateDocument> SaveAsAsync(
        TemplateEditSession source,
        string name,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        EnsureContentApplied(source);
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();
        var document = _serializer.Create(
            Guid.NewGuid().ToString("N"),
            name.Trim(),
            source.PresetId,
            source.BaseTemplate,
            source.Capabilities,
            source.DefaultsSnapshot,
            source.WorkingOverrides,
            now,
            now);

        await _repository.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        // Saving a sibling never overwrites or marks the source session saved.
        return document;
    }

    public async Task<UserTemplateDocument> SaveAsync(
        TemplateEditSession session,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(session);
        if (session.SavedAt is not { } expectedUpdatedAt) {
            throw new InvalidOperationException("A preset must be saved as a new user template.");
        }
        EnsureContentApplied(session);
        cancellationToken.ThrowIfCancellationRequested();

        // Capture before the first await. Later UI edits must not change what
        // this operation writes or be incorrectly marked as saved.
        var capturedAt = _timeProvider.GetUtcNow();
        var snapshot = _serializer.Create(
            session.EntryId,
            session.Name,
            session.PresetId,
            session.BaseTemplate,
            session.Capabilities,
            session.DefaultsSnapshot,
            session.WorkingOverrides,
            capturedAt,
            capturedAt);
        var previous = await _repository.LoadAsync(session.EntryId, cancellationToken).ConfigureAwait(false);
        if (previous.UpdatedAt != expectedUpdatedAt
            || !string.Equals(previous.PresetRevision, snapshot.PresetRevision, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException(
                "The saved template has changed since it was opened. Reload it or save a new version.");
        }

        var document = snapshot with {
            CreatedAt = previous.CreatedAt,
            UpdatedAt = capturedAt > previous.UpdatedAt ? capturedAt : previous.UpdatedAt.AddTicks(1),
        };
        await _repository.UpdateAsync(document, cancellationToken, expectedUpdatedAt).ConfigureAwait(false);
        return document;
    }

    private static void EnsureContentApplied(TemplateEditSession session) {
        if (session.ContentDraft is not null) {
            throw new InvalidOperationException("Apply or correct the Content draft before saving a template.");
        }
    }
}
