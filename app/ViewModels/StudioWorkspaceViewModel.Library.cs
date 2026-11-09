using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private StudioLibraryEntryViewModel? _libraryOperationEntry;
    private bool _deleteLibraryEntry;
    private string _libraryEntryName = "";

    public bool IsLibraryDialogOpen => _libraryOperationEntry is not null;
    public bool IsLibraryRename => IsLibraryDialogOpen && !_deleteLibraryEntry;
    private bool CanManageSelectedEntry => CanChangeDraft && SelectedLibraryEntry is { IsUserTemplate: true };
    public string LibraryDialogTitle => _deleteLibraryEntry ? Text("Library_Delete", "Delete template") : Text("Library_Rename", "Rename template");
    public string LibraryDialogMessage => _deleteLibraryEntry
        ? string.Format(_localization.Culture, Text("Library_DeleteMessage", "Delete '{0}' from your library? Open drafts and photos keep their captured design."), _libraryOperationEntry?.Name)
        : Text("Library_RenameMessage", "Enter the new library name. Open drafts and photos keep their captured name.");
    public string LibraryEntryName { get => _libraryEntryName; set => SetProperty(ref _libraryEntryName, value); }

    private void BeginLibraryOperation(bool delete) {
        if (!CanManageSelectedEntry) return;
        _libraryOperationEntry = SelectedLibraryEntry;
        _deleteLibraryEntry = delete;
        LibraryEntryName = _libraryOperationEntry!.Name;
        SetError("");
        SetNotification("");
        foreach (var name in new[] { nameof(IsLibraryRename), nameof(LibraryDialogTitle), nameof(LibraryDialogMessage) }) OnPropertyChanged(name);
        ModalStateChanged();
    }

    private async Task ConfirmLibraryOperationAsync(CancellationToken cancellationToken) {
        if (_libraryOperationEntry is not { IsUserTemplate: true } entry || IsBusy || IsSaving || _disposed) return;
        if (!_deleteLibraryEntry && (string.IsNullOrWhiteSpace(LibraryEntryName) || LibraryEntryName.Any(char.IsControl))) {
            SetError(Text("Studio_InvalidName", "Enter a nonempty template name without control characters."));
            return;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        SetError("");
        SetBusy(true);
        try {
            if (_deleteLibraryEntry) {
                await _repository.DeleteAsync(entry.TemplateId, entry.Document.EntryVersion, linked.Token);
                _thumbnails?.Delete(entry.TemplateId);
                if (_disposed) return;
                LibraryEntries.Remove(entry);
                SelectedLibraryEntry = LibraryBrowser.SelectedEntry;
                SetNotification(Text("Library_Deleted", "Template deleted from the library."));
            } else {
                var document = await _repository.RenameAsync(entry.TemplateId, entry.Document.EntryVersion, LibraryEntryName.Trim(), linked.Token);
                if (_disposed) return;
                UpsertEntry(document);
                SetNotification(Text("Library_Renamed", "Template renamed."));
            }
            _libraryOperationEntry = null;
            ModalStateChanged();
        } catch (OperationCanceledException) when (linked.IsCancellationRequested) {
        } catch (TemplateLibraryConflictException) {
            _libraryOperationEntry = null;
            ModalStateChanged();
            SetError(Text("Library_Conflict", "This library entry changed. Refresh the library before trying again."));
        } catch (Exception exception) when (IsUserOperationFailure(exception)) {
            ReportFailure(exception);
        } finally {
            SetBusy(false);
        }
    }
}
