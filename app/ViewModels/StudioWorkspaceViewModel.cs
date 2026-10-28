using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;

namespace Parergon.App.ViewModels;

/// <summary>Owns the Studio session independently of the photo workspace.</summary>
public sealed class StudioWorkspaceViewModel : ViewModelBase {
    private StudioDraft? _activeDraft;

    public StudioDraft? ActiveDraft => _activeDraft;

    public bool HasDraft => _activeDraft is { IsClosed: false };

    public bool HasUnsavedChanges => HasDraft && _activeDraft!.HasUnsavedChanges;

    public string DraftDisplayName => HasDraft ? _activeDraft!.Metadata.Name : string.Empty;

    public string DraftDescription => HasDraft ? _activeDraft!.Metadata.Description : string.Empty;

    public ImmutableArray<InfoBarDefinition> InfoBars => HasDraft ? _activeDraft!.WorkingDefinition.InfoBars : [];

    public void OpenDraft(StudioDraft draft) {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.IsClosed) {
            throw new InvalidOperationException("A closed Studio draft cannot be opened again.");
        }

        if (ReferenceEquals(_activeDraft, draft)) {
            RefreshDraftState();
            return;
        }

        if (_activeDraft is { IsClosed: false }) {
            throw new InvalidOperationException("Close the current Studio draft before opening another one.");
        }

        _activeDraft = draft;
        OnPropertyChanged(nameof(ActiveDraft));
        RefreshDraftState();
    }

    /// <summary>Refreshes presentation after an edit or save without changing the draft.</summary>
    public void RefreshDraftState() {
        OnPropertyChanged(nameof(HasDraft));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(DraftDisplayName));
        OnPropertyChanged(nameof(DraftDescription));
        OnPropertyChanged(nameof(InfoBars));
    }
}
