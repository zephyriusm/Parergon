namespace Parergon.App.ViewModels;

/// <summary>Owns the Gallery boundary while the existing photo pipeline is reused.</summary>
public sealed class GalleryWorkspaceViewModel {
    public GalleryWorkspaceViewModel(MainViewModel session) {
        Session = session ?? throw new ArgumentNullException(nameof(session));
        Session.UseGalleryWorkspace();
    }

    // The DI container owns this session and its rendering resources.
    public MainViewModel Session { get; }
}
