using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private Func<TemplateLibraryDocument, CancellationToken, Task>? _afterSaveCallback;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized || IsBusy || IsSaving || IsDisposed)
        {
            return;
        }

        await RefreshLibraryAsync(cancellationToken);
    }

    private async Task RefreshLibraryAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || IsSaving || IsModalOpen || IsDisposed)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        SetBusy(true);
        try
        {
            var selectedId = SelectedLibraryEntry?.TemplateId;
            var results    = await _repository.LoadAllAsync(linked.Token);
            if (IsDisposed)
            {
                return;
            }

            var entries = results.Where(result => result.IsSuccess).Select(result => result.Document!)
                .OrderBy(document => document.Name, StringComparer.Ordinal)
                .ThenBy(document => document.TemplateId, StringComparer.Ordinal).ToArray();
            LibraryEntries.Clear();
            foreach (var entry in entries)
            {
                LibraryEntries.Add(new StudioLibraryEntryViewModel(entry, _thumbnailService, _localization));
            }

            SelectedLibraryEntry =
                LibraryBrowser.VisibleEntries.FirstOrDefault(entry => entry.TemplateId == selectedId) ??
                LibraryBrowser.VisibleEntries.FirstOrDefault();
            var failedResults = results.Where(result => !result.IsSuccess).ToArray();
            if (failedResults.Length == 0)
            {
                SetError("");
            }
            else
            {
                var failures = failedResults
                    .Select(result => Path.GetFileName(result.Path) + ": " + result.Error?.Message)
                    .ToArray();
                SetExecutionError(
                    "Studio.Library",
                    FailureText(string.Join(Environment.NewLine, failures)),
                    exception: failedResults.FirstOrDefault(result => result.Error is not null)?.Error,
                    details: failures);
            }

            _initialized = true;
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            ReportFailure(exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task OpenSelectedAsync(CancellationToken cancellationToken)
    {
        if (!CanChangeDraft || SelectedLibraryEntry is not { } selected)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        SetBusy(true);
        try
        {
            var document = await _repository.LoadAsync(selected.TemplateId, linked.Token);
            if (IsDisposed)
            {
                return;
            }

            var draft = CreateLibraryDraft(document);
            RequestDraftChange(() => ReplaceDraft(draft));
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            ReportFailure(exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private Task SaveAsync(CancellationToken cancellationToken)
    {
        _afterSaveCallback = null;
        if (!CanSave || !TryApplyInputs())
        {
            return Task.CompletedTask;
        }

        var draft = _activeDraft!;
        if (draft.Baseline?.PublishedDocument?.Source == TemplateSourceKind.BuiltIn && draft.SaveTarget is null)
        {
            BeginNaming(StudioSaveOperation.SaveAs);
            return Task.CompletedTask;
        }

        if (draft.SaveTarget is null &&
            (draft.UsesInitialGeneratedName || IsDefaultNewTemplateName(draft.Metadata.Name)))
        {
            BeginNaming(StudioSaveOperation.Save);
            return Task.CompletedTask;
        }

        return SaveCoreAsync(StudioSaveOperation.Save, null, cancellationToken);
    }

    /// <summary>
    /// 在应用到 Gallery 之前确保模板已保存为正式库条目：已有库条目且无未保存改动时直接回调；
    /// 新建或内置模板未命名时弹出命名弹窗并在确认保存后自动延续执行回调。
    /// </summary>
    internal async Task<bool> SaveBeforeApplyAsync(
        Func<TemplateLibraryDocument, CancellationToken, Task> onSaved,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onSaved);
        if (!CanSave || !TryApplyInputs())
        {
            return false;
        }

        var draft = _activeDraft!;
        if (!draft.HasUnsavedChanges && draft.SaveTarget is not null
                                     && draft.Baseline?.PublishedDocument is { } existing)
        {
            _afterSaveCallback = null;
            await onSaved(existing, cancellationToken);
            return true;
        }

        if (draft.Baseline?.PublishedDocument?.Source == TemplateSourceKind.BuiltIn && draft.SaveTarget is null)
        {
            BeginNaming(StudioSaveOperation.SaveAs, onSaved);
            return true;
        }

        if (draft.SaveTarget is null &&
            (draft.UsesInitialGeneratedName || IsDefaultNewTemplateName(draft.Metadata.Name)))
        {
            BeginNaming(StudioSaveOperation.Save, onSaved);
            return true;
        }

        _afterSaveCallback = onSaved;
        await SaveCoreAsync(StudioSaveOperation.Save, null, cancellationToken);
        return true;
    }

    private void BeginNaming(StudioSaveOperation operation,
        Func<TemplateLibraryDocument, CancellationToken, Task>? afterSaveCallback = null)
    {
        if (!CanSave || !TryApplyInputs())
        {
            _afterSaveCallback = null;
            return;
        }

        _afterSaveCallback = afterSaveCallback;
        _namingOperation   = operation;
        SetError("");
        SaveName = operation == StudioSaveOperation.Save
            ? DraftDisplayName
            : string.Format(_localization.Culture, Text("Studio_CopyName", "{0} copy"), DraftDisplayName);
        _isNamingDialogOpen = true;
        OnPropertyChanged(nameof(NamingDialogTitle));
        OnPropertyChanged(nameof(NamingDialogHint));
        ModalStateChanged();
    }

    private async Task ConfirmNameAsync(CancellationToken cancellationToken)
    {
        if (!IsNamingDialogOpen || IsSaving || !HasDraft)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(SaveName) || SaveName.Any(char.IsControl))
        {
            SetValidationError(
                "Studio.Input",
                Text("Studio_InvalidName", "Enter a nonempty template name without control characters."),
                controlName: "StudioSaveNameInput");
            return;
        }

        var operation = _namingOperation;
        var name      = SaveName.Trim();
        _isNamingDialogOpen = false;
        ModalStateChanged();
        await SaveCoreAsync(operation, name, cancellationToken);
    }

    private async Task SaveCoreAsync(StudioSaveOperation operation, string? name, CancellationToken cancellationToken)
    {
        var draft = _activeDraft;
        if (draft is null || draft.IsClosed || IsSaving || IsDisposed)
        {
            _afterSaveCallback = null;
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        TemplateLibraryDocument? savedDocument = null;
        SetSaving(true);
        SetError("");
        SetNotification("");
        try
        {
            var result = operation switch
            {
                StudioSaveOperation.Save when name is { Length: > 0 } && draft.SaveTarget is null =>
                    await _saveService.SaveAsAsync(draft, name, linked.Token),
                StudioSaveOperation.Save => await _saveService.SaveAsync(draft, linked.Token),
                StudioSaveOperation.SaveAs => await _saveService.SaveAsAsync(draft, name!, linked.Token),
                StudioSaveOperation.SaveCopy => await _saveService.SaveCopyAsync(draft, name!, linked.Token),
                _ => throw new InvalidOperationException("Unknown Studio save operation."),
            };
            // A committed write remains successful even if cancellation arrived after its commit point.
            if (!IsDisposed)
            {
                UpsertEntry(result.Document);
                QueueThumbnail(result.Document);
                if (ReferenceEquals(_activeDraft, draft))
                {
                    savedDocument = result.Document;
                    SetNotification(operation == StudioSaveOperation.SaveCopy
                        ? Text("Studio_CopySucceeded", "Template copy saved.")
                        : Text("Studio_SaveSucceeded", "Template saved."));
                    _diagnostics.ReportInfo(
                        "Studio.Persistence",
                        $"Template saved ({operation}: Name='{result.Document.Name}', Id={result.Document.TemplateId}, Version={result.Document.EntryVersion}).");
                    _isNamingDialogOpen = false;
                    ModalStateChanged();
                    RefreshDraftState();
                    ValidationErrors.Clear();
                }
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            _afterSaveCallback = null;
        }
        catch (TemplateLibraryConflictException conflict)
        {
            _afterSaveCallback = null;
            SetWarningError(
                "Studio.Persistence",
                Text("Studio_Conflict",
                    "This template changed in the library. Your draft is preserved. Save as a new entry or reopen the latest version."),
                conflict);
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            _afterSaveCallback = null;
            ReportFailure(exception);
        }
        finally
        {
            SetSaving(false);
        }

        var callback = _afterSaveCallback;
        _afterSaveCallback = null;
        if (callback is not null && savedDocument is not null && !IsDisposed && ReferenceEquals(_activeDraft, draft))
        {
            await callback(savedDocument, cancellationToken);
        }
    }

    /// <summary>The thumbnail rendering started by the last save, for callers that wait on it.</summary>
    public Task ThumbnailWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    /// <summary>Each save of a user template re-renders its library thumbnail on the sample photo; failure keeps the old one.</summary>
    private void QueueThumbnail(TemplateLibraryDocument document)
    {
        if (_thumbnails is null || _previewService is null || document.Source != TemplateSourceKind.User)
        {
            return;
        }

        var sample = StudioSamplePhoto.ResolvePreviewInput(_samples, _samplePhoto, document.PreviewSample);
        if (sample is null || !File.Exists(sample.Value.Path))
        {
            return;
        }

        ThumbnailWork = RenderThumbnailAsync(document, sample.Value.Path, sample.Value.Metadata, _thumbnails,
            _previewService);
    }

    private async Task RenderThumbnailAsync(TemplateLibraryDocument document, string samplePath,
        ImageMetadataOverride sampleMetadata, UserTemplateThumbnailStore store, ITemplatePreviewService previews)
    {
        try
        {
            var result = await previews.RenderWithMetadataAsync(document.CurrentRevision.Snapshot, samplePath,
                sampleMetadata, ThumbnailPpi, ThumbnailLongEdge, _lifetime.Token);
            using var bitmap = result.Bitmap;
            if (!IsDisposed)
            {
                store.Save(document.TemplateId, bitmap);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A thumbnail is a convenience; the saved template stands without it.
        }
    }

    private const double ThumbnailPpi      = 300;
    private const int    ThumbnailLongEdge = 480;

    private void UpsertEntry(TemplateLibraryDocument document)
    {
        var old           = LibraryEntries.FirstOrDefault(entry => entry.TemplateId == document.TemplateId);
        var selectWritten = SelectedLibraryEntry is null || SelectedLibraryEntry.TemplateId == document.TemplateId;
        if (old is not null)
        {
            LibraryEntries.Remove(old);
        }

        var entry = new StudioLibraryEntryViewModel(document, _thumbnailService, _localization);
        var index = 0;
        while (index < LibraryEntries.Count &&
               StringComparer.Ordinal.Compare(LibraryEntries[index].Name, document.Name) <= 0)
        {
            index++;
        }

        LibraryEntries.Insert(index, entry);
        if (selectWritten)
        {
            SelectedLibraryEntry = LibraryBrowser.VisibleEntries.Contains(entry) ? entry : LibraryBrowser.SelectedEntry;
        }
    }

    private static bool IsUserOperationFailure(Exception exception) => exception is IOException
        or UnauthorizedAccessException
        or System.Security.SecurityException or JsonException or ArgumentException or InvalidOperationException;

    private string FailureText(string message) => string.Format(_localization.Culture,
        Text("Studio_OperationFailed", "Operation failed: {0}"), message);

    private void ReportFailure(Exception exception, bool reveal = true, string source = "Studio.Editing")
    {
        if (IsDisposed)
        {
            return;
        }

        ValidationErrors.Clear();
        if (exception is StudioInputException input)
        {
            var controlName = ResolveErrorControlName(input);
            SetValidationError(
                "Studio.Input",
                Text(input.ResourceKey, input.Message),
                controlName: controlName,
                exception: input);
            CaptureErrorLocation(exception, reveal);
            return;
        }

        string[]? details = null;
        if (exception is JsonException json)
        {
            var detail = (json.Path is { Length: > 0 } path ? path + ": " : "") + json.Message;
            ValidationErrors.Add(detail);
            details = [detail];
        }

        SetExecutionError(source, FailureText(exception.Message), exception: exception, details: details);
        CaptureErrorLocation(exception, reveal);
    }
}
