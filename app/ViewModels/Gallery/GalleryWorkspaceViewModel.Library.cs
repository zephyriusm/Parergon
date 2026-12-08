using System.Windows.Input;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private GalleryTemplateLibraryViewModel? _galleryLibrary;
    private ICommand?                        _libraryEditInStudioCommand;

    public ICommand? LibraryEditInStudioCommand
    {
        get => _libraryEditInStudioCommand;
        internal set
        {
            if (!SetProperty(ref _libraryEditInStudioCommand, value))
            {
                return;
            }

            _galleryLibrary?.SetEditInStudioCommand(value);
        }
    }

    public GalleryTemplateLibraryViewModel GalleryLibrary =>
        _galleryLibrary ??= new(LibraryBrowser, _localization, SelectTemplateForPreview, LibraryEditInStudioCommand);

    private void DisposeGalleryLibrary() => _galleryLibrary?.Dispose();
}
