using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>Classifies placement structure independently of names, photo orientation and content layout.</summary>
public static class TemplateCategoryClassifier
{
    public static TemplateCategory Classify(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var horizontal = definition.Frame?.Top is InfoBarFrameEdge || definition.Frame?.Bottom is InfoBarFrameEdge;
        var vertical   = definition.Frame?.Left is InfoBarFrameEdge || definition.Frame?.Right is InfoBarFrameEdge;
        var overlay    = !definition.Overlays.IsDefaultOrEmpty;
        if ((horizontal && vertical) || (overlay && (horizontal || vertical)))
        {
            return TemplateCategory.Composite;
        }

        if (overlay)
        {
            return TemplateCategory.Overlay;
        }

        if (horizontal)
        {
            return TemplateCategory.Horizontal;
        }

        if (vertical)
        {
            return TemplateCategory.Vertical;
        }

        return TemplateCategory.Frame;
    }

    public static bool IsFrame(TemplateCategory category) => category is TemplateCategory.Frame
        or TemplateCategory.Horizontal or TemplateCategory.Vertical;
}
