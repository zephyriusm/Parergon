using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates.Studio;

public enum StudioSaveOperation
{
    Save, SaveAs, SaveCopy
}

public sealed record StudioSaveResult(string DraftId, StudioSaveOperation Operation,
    TemplateLibraryDocument Document, bool BaselineAccepted);

/// <summary>Serializes writes for each draft and accepts only the exact successfully committed candidate.</summary>
public sealed class StudioSaveService
{
    private readonly ITemplateLibraryRepository _repository;

    public StudioSaveService(ITemplateLibraryRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public Task<StudioSaveResult> SaveAsync(StudioDraft draft, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(draft, StudioSaveOperation.Save, null, cancellationToken);

    public Task<StudioSaveResult> SaveAsAsync(StudioDraft draft, string name, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(draft, StudioSaveOperation.SaveAs, name, cancellationToken);

    public Task<StudioSaveResult> SaveCopyAsync(StudioDraft draft, string name, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(draft, StudioSaveOperation.SaveCopy, name, cancellationToken);

    private async Task<StudioSaveResult> SaveCoreAsync(StudioDraft draft, StudioSaveOperation operation, string? name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        cancellationToken.ThrowIfCancellationRequested();
        if (operation != StudioSaveOperation.Save)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
        }
        // Capture synchronously before waiting for another save. A queued command
        // must never silently switch to a target selected by a preceding SaveAs.
        var capture = draft.CaptureSave();
        if (operation == StudioSaveOperation.Save && capture.RequiresSaveAs)
        {
            throw new InvalidOperationException("Built-in templates are read-only. Save this draft with SaveAs.");
        }
        var creating = operation != StudioSaveOperation.Save || capture.Target is null;
        if (creating && operation != StudioSaveOperation.SaveCopy)
        {
            _ = checked(capture.BindingGeneration + 1);
        }

        var metadata = creating
            ? capture.Metadata with
            {
                Name = name?.Trim() ?? capture.Metadata.Name,
                Origin = capture.NewEntryOrigin
            }
            : capture.Metadata;
        await draft.SaveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            draft.EnsureCaptureIsCurrent(capture);
            var written = creating
                ? await _repository.CreateAsync(metadata, capture.Snapshot, cancellationToken).ConfigureAwait(false)
                : await _repository.SaveAsync(capture.Target!.TemplateId, capture.Target.ExpectedEntryVersion,
                    metadata, capture.Snapshot, cancellationToken).ConfigureAwait(false);
            // After the repository commits, later cancellation or a closed draft
            // cannot turn that successful write into a reported failure.
            var accepted = operation != StudioSaveOperation.SaveCopy && draft.AcceptSaved(capture, written);
            return new(capture.DraftId, operation, written, accepted);
        }
        finally
        {
            draft.SaveGate.Release();
        }
    }
}
