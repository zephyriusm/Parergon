namespace Parergon.App.ViewModels.Gallery;

/// <summary>Inspector cards that share a frame edge or overlay; the title is hidden when it is the only group.</summary>
public sealed record GalleryObjectCardGroupViewModel(
    string Title,
    IReadOnlyList<GalleryObjectCardViewModel> Cards,
    bool ShowTitle);
