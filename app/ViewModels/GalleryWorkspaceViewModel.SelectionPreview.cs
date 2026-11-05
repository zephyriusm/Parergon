using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    // Kept for callers compiled against the former trial-preview API. Selecting
    // a card now changes the photo's live configuration immediately.
    public bool IsCandidatePreview => false;
    public string PreviewTemplateName => ActiveTemplateName;
    public string PreviewStatus => "";
    public RelayCommand ShowAppliedPreviewCommand { get; } = new(() => { }, () => false);

    public void SelectTemplateForPreview(StudioLibraryEntryViewModel entry) {
        ArgumentNullException.ThrowIfNull(entry);
        if (_disposed || Session.IsExporting || !LibraryEntries.Contains(entry)) return;
        if (ReferenceEquals(SelectedTemplate, entry)) ActivateSelectedTemplate(includePeers: true);
        else SelectedTemplate = entry;
    }

    public void ShowAppliedPreview() { }

    private void OnTemplateSelectionChanged(StudioLibraryEntryViewModel? selected) {
        if (_disposed || _suppressTemplateActivation || Session.IsExporting) return;
        ActivateSelectedTemplate(includePeers: true);
    }

    private void ClearCandidatePreview() { }

    private GalleryPhotoRenderInput PreviewInput(ImageItemViewModel photo, TemplateSnapshot snapshot) =>
        Input(photo, snapshot, CapturePpi()) with {
            PreviewSource = _currentSource,
            PreviewSourceVersion = photo.Version,
        };
}
