using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    /// <summary>Selecting a card changes the previewed photo's live configuration immediately.</summary>
    public void SelectTemplateForPreview(StudioLibraryEntryViewModel entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (IsDisposed || Session.IsExporting || !LibraryEntries.Contains(entry))
        {
            return;
        }

        if (ReferenceEquals(SelectedTemplate, entry))
        {
            ActivateSelectedTemplate(includePeers: true);
        }
        else
        {
            SelectedTemplate = entry;
        }
    }

    private void OnTemplateSelectionChanged(StudioLibraryEntryViewModel? selected)
    {
        if (IsDisposed || _suppressTemplateActivation || Session.IsExporting)
        {
            return;
        }

        ActivateSelectedTemplate(includePeers: true);
    }

    private GalleryPhotoRenderInput PreviewInput(ImageItemViewModel photo, TemplateSnapshot snapshot) =>
        Input(photo, snapshot, CapturePpi()) with
        {
            PreviewSource = _currentSource, PreviewSourceVersion = photo.Version,
        };
}
