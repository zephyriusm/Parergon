using System.ComponentModel;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    public bool HasClosePendingInputs => Session.ImageData.IsEditing || Session.Images.Any(photo =>
        photo.V8WatermarkInstance is { } instance
        && _fieldEditors.TryGetValue(instance.InstanceId, out var cached)
        && cached.Revision == instance.EditRevision
        && cached.Fields.Any(editor => editor.IsDirty));

    internal void ReportCloseBlocked() => SetError(Session.IsExporting
        ? Text("Gallery_CloseExporting", "Wait for export to finish, or cancel it before closing.")
        : Text("Gallery_CloseBusy", "Wait for the Gallery operation to finish before closing."));

    // Called only after the window actually closes; other Closing guards may refuse.
    internal void CompleteClose() {
        foreach (var field in Fields) field.PropertyChanged -= OnFieldChanged;
        Fields.Clear();
        _fieldEditors.Clear();
        Session.ImageData.CancelEditCommand.Execute(null);
        RefreshInspectorGroups();
        OnPropertyChanged(nameof(HasPendingInputs));
        OnPropertyChanged(nameof(HasClosePendingInputs));
    }

    private void OnImageDataCloseStateChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(ImageDataViewModel.IsEditing)) OnPropertyChanged(nameof(HasClosePendingInputs));
    }
}
