using System.Text.Json;

namespace Parergon.App.ViewModels;

public sealed partial class StudioWorkspaceViewModel {
    private void RestoreHistory(bool redo) {
        if (redo ? !CanRedo : !CanUndo) return;
        try {
            var result = redo ? _activeDraft!.Redo() : _activeDraft!.Undo();
            if (result is null) return;
            SetError("");
            SetNotification("");
            ValidationErrors.Clear();
            RestoreCompositionSelection(result.SelectedPlacementId);
            RebuildTree(result.SelectedNodeId);
            RefreshDraftState();
        } catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException) {
            ReportFailure(exception);
        }
    }
}
