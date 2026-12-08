using System.Text.Json;

namespace Parergon.App.ViewModels.Studio;

public sealed partial class StudioWorkspaceViewModel
{
    private void RestoreHistory(bool redo)
    {
        if (redo ? !CanRedo : !CanUndo)
        {
            return;
        }

        SettleInputs();
        try
        {
            var result = redo ? _activeDraft!.Redo() : _activeDraft!.Undo();
            if (result is null)
            {
                return;
            }

            SetError("");
            SetNotification("");
            ValidationErrors.Clear();
            RestoreCompositionSelection(result.SelectedInfoBarId);
            // Stepping through history never asks again about a direction already answered.
            _suppressDirectionSuggestion = true;
            try
            {
                RebuildTree(result.SelectedNodeId);
                RefreshDraftState();
            }
            finally
            {
                _suppressDirectionSuggestion = false;
            }
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            ReportFailure(exception);
        }
    }
}
