namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// Inspector cards that share a frame edge or overlay; the title is hidden when it is the only group
/// unless the group carries a shared overlay placement anchor.
/// </summary>
public sealed record GalleryObjectCardGroupViewModel(
    string Title,
    IReadOnlyList<GalleryObjectCardViewModel> Cards,
    bool ShowTitle,
    GalleryFieldEditorViewModel? PlacementAnchorField = null)
{
    public bool HasPlacementAnchor => PlacementAnchorField is not null;

    /// <summary>存在多个分组，或当前叠加层分组在头部承载共享位置控件时显示分组头。</summary>
    public bool ShowHeader => ShowTitle || HasPlacementAnchor;
}
