using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private sealed record ActiveTemplateDeleteTarget(string TemplateId, long ExpectedEntryVersion, string Name);

    private StudioLibraryEntryViewModel? _libraryOperationEntry;
    private ActiveTemplateDeleteTarget?  _activeDeleteTarget;
    private bool                         _deleteLibraryEntry;
    private string                       _libraryEntryName = "";

    public bool IsLibraryDialogOpen      => _libraryOperationEntry is not null || _activeDeleteTarget is not null;
    public bool IsLibraryRename          => IsLibraryDialogOpen && !_deleteLibraryEntry;
    public bool IsLibraryDelete          => IsLibraryDialogOpen && _deleteLibraryEntry;
    public bool CanDeleteCurrentTemplate => HasDraft && CanChangeDraft && _activeDraft!.SaveTarget is not null;

    public string DeleteCurrentTemplateToolTip => !HasDraft
        ? ""
        : _activeDraft!.SaveTarget is not null
            ? Text("Studio_DeleteTemplate", "Delete template")
            : _activeDraft.IsFromBuiltIn
                ? Text("Studio_DeleteBuiltInDisabledHint", "Built-in templates and unsaved copies cannot be deleted.")
                : Text("Studio_DeleteUnsavedDisabledHint",
                    "Unsaved templates cannot be deleted. Close the draft to discard it.");

    private bool CanManageSelectedEntry => CanChangeDraft && SelectedLibraryEntry is { IsUserTemplate: true };

    public string LibraryDialogTitle => _deleteLibraryEntry
        ? Text("Template_DeleteTitle", "Delete template")
        : Text("Library_Rename", "Rename template");

    public string LibraryDialogConfirmText => _deleteLibraryEntry
        ? Text("Template_ConfirmDelete", "Delete")
        : Text("Library_Rename", "Rename");

    public string LibraryDialogMessage => _activeDeleteTarget is { } activeTarget
        ? string.Format(_localization.Culture,
            Text("Template_DeleteMessage", "Delete “{0}”? Its saved file and unsaved edits will be removed."),
            activeTarget.Name)
        : _deleteLibraryEntry
            ? string.Format(_localization.Culture,
                Text("Library_DeleteMessage",
                    "Delete '{0}' from your library? Open drafts and photos keep their captured design."),
                _libraryOperationEntry?.Name)
            : Text("Library_RenameMessage",
                "Enter the new library name. Open drafts and photos keep their captured name.");

    public string LibraryEntryName
    {
        get => _libraryEntryName;
        set => SetProperty(ref _libraryEntryName, value);
    }

    private void BeginLibraryOperation(bool delete)
    {
        if (!CanManageSelectedEntry)
        {
            return;
        }

        _activeDeleteTarget    = null;
        _libraryOperationEntry = SelectedLibraryEntry;
        _deleteLibraryEntry    = delete;
        LibraryEntryName       = _libraryOperationEntry!.Name;
        SetError("");
        SetNotification("");
        NotifyLibraryDialogChanged();
        ModalStateChanged();
    }

    private void BeginDeleteCurrentTemplate()
    {
        if (!CanDeleteCurrentTemplate || _activeDraft?.SaveTarget is not { } target)
        {
            return;
        }

        var displayName = !string.IsNullOrWhiteSpace(DraftDisplayName)
            ? DraftDisplayName
            : LibraryEntries.FirstOrDefault(entry => entry.TemplateId == target.TemplateId)?.Name ?? target.TemplateId;
        _libraryOperationEntry = null;
        _activeDeleteTarget =
            new ActiveTemplateDeleteTarget(target.TemplateId, target.ExpectedEntryVersion, displayName);
        _deleteLibraryEntry = true;
        LibraryEntryName    = displayName;
        SetError("");
        SetNotification("");
        NotifyLibraryDialogChanged();
        ModalStateChanged();
    }

    private void NotifyLibraryDialogChanged()
    {
        foreach (var name in new[]
                 {
                     nameof(IsLibraryRename), nameof(IsLibraryDelete), nameof(LibraryDialogTitle),
                     nameof(LibraryDialogMessage), nameof(LibraryDialogConfirmText)
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private async Task ConfirmLibraryOperationAsync(CancellationToken cancellationToken)
    {
        if (IsBusy || IsSaving || IsDisposed)
        {
            return;
        }

        if (_activeDeleteTarget is { } activeTarget)
        {
            await DeleteActiveTemplateAsync(activeTarget, cancellationToken);
            return;
        }

        if (_libraryOperationEntry is not { IsUserTemplate: true } entry)
        {
            return;
        }

        if (!_deleteLibraryEntry &&
            (string.IsNullOrWhiteSpace(LibraryEntryName) || LibraryEntryName.Any(char.IsControl)))
        {
            SetValidationError(
                "Studio.Input",
                Text("Studio_InvalidName", "Enter a nonempty template name without control characters."),
                controlName: "StudioLibraryNameInput");
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        SetError("");
        SetBusy(true);
        try
        {
            if (_deleteLibraryEntry)
            {
                await _repository.DeleteAsync(entry.TemplateId, entry.Document.EntryVersion, linked.Token);
                _thumbnails?.Delete(entry.TemplateId);
                if (IsDisposed)
                {
                    return;
                }

                LibraryEntries.Remove(entry);
                SelectedLibraryEntry = LibraryBrowser.SelectedEntry;
                SetNotification(Text("Library_Deleted", "Template deleted from the library."));
                _diagnostics.ReportInfo("Studio.Library",
                    $"Template deleted from library (Id={entry.TemplateId}, Name='{entry.Name}').");
            }
            else
            {
                var document = await _repository.RenameAsync(entry.TemplateId, entry.Document.EntryVersion,
                    LibraryEntryName.Trim(), linked.Token);
                if (IsDisposed)
                {
                    return;
                }

                UpsertEntry(document);
                SetNotification(Text("Library_Renamed", "Template renamed."));
                _diagnostics.ReportInfo("Studio.Library",
                    $"Template renamed (Id={document.TemplateId}, Name='{document.Name}').");
            }

            _libraryOperationEntry = null;
            _deleteLibraryEntry    = false;
            NotifyLibraryDialogChanged();
            ModalStateChanged();
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (TemplateLibraryConflictException conflict)
        {
            _libraryOperationEntry = null;
            _deleteLibraryEntry    = false;
            NotifyLibraryDialogChanged();
            ModalStateChanged();
            SetWarningError(
                "Studio.Library",
                Text("Library_Conflict", "This library entry changed. Refresh the library before trying again."),
                conflict);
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

    private async Task DeleteActiveTemplateAsync(ActiveTemplateDeleteTarget activeTarget,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        SetError("");
        SetBusy(true);
        try
        {
            await _repository.DeleteAsync(activeTarget.TemplateId, activeTarget.ExpectedEntryVersion, linked.Token);
            _thumbnails?.Delete(activeTarget.TemplateId);
            if (IsDisposed)
            {
                return;
            }

            if (LibraryEntries.FirstOrDefault(entry => entry.TemplateId == activeTarget.TemplateId) is { } existing)
            {
                LibraryEntries.Remove(existing);
                SelectedLibraryEntry = LibraryBrowser.SelectedEntry;
            }

            _activeDeleteTarget = null;
            _deleteLibraryEntry = false;
            NotifyLibraryDialogChanged();
            ModalStateChanged();
            if (_activeDraft?.SaveTarget?.TemplateId == activeTarget.TemplateId)
            {
                CancelLiveApply();
                ReplaceDraft(null);
            }

            // ReplaceDraft 会清空提示消息，因此必须在重置草稿之后再设置已删除通知。
            SetNotification(Text("Template_Deleted", "Template deleted."));
            _diagnostics.ReportInfo("Studio.Library", $"Active template deleted (Id={activeTarget.TemplateId}).");
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (TemplateLibraryConflictException conflict)
        {
            _activeDeleteTarget = null;
            _deleteLibraryEntry = false;
            NotifyLibraryDialogChanged();
            ModalStateChanged();
            SetWarningError(
                "Studio.Library",
                Text("Library_Conflict", "This library entry changed. Refresh the library before trying again."),
                conflict);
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
}
