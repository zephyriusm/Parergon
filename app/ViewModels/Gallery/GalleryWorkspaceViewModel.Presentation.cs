namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    public bool HasCurrentPhoto => Session.SelectedImage is not null;

    public string CurrentPhotoDimensions => Session.SelectedImage is { } photo
        ? $"{photo.CroppedPixelSize.Width} × {photo.CroppedPixelSize.Height}"
        : "";

    public string CurrentPhotoPosition => Session.Images.Count == 0
        ? ""
        : $"{(Session.SelectedImage is { } photo ? Session.Images.IndexOf(photo) + 1 : 0)} / {Session.Images.Count}";
}
