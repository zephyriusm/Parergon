using System.ComponentModel;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.ViewModels.Shared;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    public bool HasClosePendingInputs => Session.ImageData.IsEditing
                                         || Session.Images.Any(photo =>
                                         {
                                             var active = photo.WatermarkInstance;
                                             if (active is not null && HasCurrentPendingInputs(active))
                                             {
                                                 return true;
                                             }

                                             return _photoTemplates.Where(pair => pair.Key.Photo == photo.PhotoId)
                                                 .Select(pair => pair.Value)
                                                 .Any(instance => (active is null || ReferenceEquals(instance, active)
                                                                      || TemplateKey(photo, instance) !=
                                                                      TemplateKey(photo, active)) &&
                                                                  HasCurrentPendingInputs(instance));
                                         });

    private bool HasCurrentPendingInputs(GalleryWatermarkInstance instance) =>
        _fieldEditors.TryGetValue(instance.InstanceId, out var cached) && cached.Revision == instance.EditRevision
                                                                       && cached.Fields.Any(editor => editor.IsDirty);

    internal void ReportCloseBlocked() => SetWarningError(
        "Gallery.Lifecycle",
        Session.IsExporting
            ? Text("Gallery_CloseExporting", "Wait for export to finish, or cancel it before closing.")
            : Text("Gallery_CloseBusy", "Wait for the Gallery operation to finish before closing."));

    // Called only after the window actually closes; other Closing guards may refuse.
    internal void CompleteClose()
    {
        IsExportDialogOpen = false;
        Session.DismissImportErrorDialog();
        CancelAutoEdits();
        if (!IsDisposed)
        {
            _lifetime.Cancel();
        }

        InvalidatePreview();
        foreach (var field in Fields)
        {
            field.PropertyChanged -= OnFieldChanged;
        }

        Fields.Clear();
        _fieldEditors.Clear();
        _photoTemplates.Clear();
        _initialPhotoStates.Clear();
        _undoHistory.Clear();
        _redoHistory.Clear();
        Session.ImageData.CancelEditCommand.Execute(null);
        RefreshObjectCards();
        OnPropertyChanged(nameof(HasPendingInputs));
        OnPropertyChanged(nameof(HasClosePendingInputs));
    }

    private void OnImageDataCloseStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageDataViewModel.IsEditing))
        {
            OnPropertyChanged(nameof(HasClosePendingInputs));
        }
    }
}
