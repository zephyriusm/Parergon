namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    public string CurrentPhotoPosition => $"{(Session.SelectedImage is { } photo ? Session.Images.IndexOf(photo) + 1 : 0)} / {Session.Images.Count}";
}
