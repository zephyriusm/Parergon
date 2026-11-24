using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using TextAlignment = Parergon.App.Models.Templates.Documents.TextAlignment;

namespace Parergon.App.Models.Rendering.Containers;

/// <summary>
/// Evaluated content for the layout-to-pixels validation path. Bindings and
/// style requests are resolved before this input; this is not a template schema.
/// </summary>
public sealed record ContainerPaintDocument
{
    public required ContainerLayoutDocument Layout
    {
        get;
        init;
    }

    public IReadOnlyDictionary<string, ContainerLeafPaint> Leaves
    {
        get;
        init;
    } = new Dictionary<string, ContainerLeafPaint>();

    public IReadOnlyDictionary<string, ContainerDecoration> Decorations
    {
        get;
        init;
    } = new Dictionary<string, ContainerDecoration>();

    public IReadOnlyDictionary<string, ArgbColor> SurfaceColors
    {
        get;
        init;
    } = new Dictionary<string, ArgbColor>();

    public IReadOnlyDictionary<string, ArgbColor> SeparatorColors
    {
        get;
        init;
    } = new Dictionary<string, ArgbColor>();

    public IReadOnlyDictionary<string, LayoutSeparatorKind> SeparatorKinds
    {
        get;
        init;
    } = new Dictionary<string, LayoutSeparatorKind>();

    public IReadOnlyDictionary<string, ContainerTextPaint> GlyphSeparators
    {
        get;
        init;
    } = new Dictionary<string, ContainerTextPaint>();

    public IReadOnlyDictionary<CanvasSide, ArgbColor> FrameColors
    {
        get;
        init;
    } = new Dictionary<CanvasSide, ArgbColor>();

    public ArgbColor CanvasColor
    {
        get;
        init;
    } = new(255, 255, 255, 255);

    public NativeBackgroundPlan? Background
    {
        get;
        init;
    }

    public double PhotoCornerRadiusDu
    {
        get;
        init;
    }
}

public abstract record ContainerLeafPaint;

public sealed record ContainerTextPaint(string Text, string FontId, ContainerFontSize FontSize, ArgbColor Color)
    : ContainerLeafPaint
{
    public TextAlignment Alignment
    {
        get;
        init;
    }

    public double? LineHeightMultiplier
    {
        get;
        init;
    }

    public NativeFontFallbacks? FontFallbacks
    {
        get;
        init;
    }

    public FontResource? ResolvedFont
    {
        get;
        init;
    }

    /// <summary>The face is thickened because its family has no heavy face for the requested weight.</summary>
    public bool SyntheticBold
    {
        get;
        init;
    }

    /// <summary>The face is slanted because its family has no italic face.</summary>
    public bool SyntheticItalic
    {
        get;
        init;
    }
}

public sealed record ContainerGraphicPaint(string AssetId, DuSize DesignSize) : ContainerLeafPaint
{
    public ResolvedLogo? ResolvedResource
    {
        get;
        init;
    }

    public ArgbColor? TintColor
    {
        get;
        init;
    }

    public double Opacity
    {
        get;
        init;
    } = 1;
}

public sealed record ContainerRectanglePaint(DuSize Size, ArgbColor Color) : ContainerLeafPaint
{
    public double? StrokeWidthDu
    {
        get;
        init;
    }

    public bool HorizontalRule
    {
        get;
        init;
    } = true;
}

public sealed record ContainerDecoration(
    ArgbColor? Background = null,
    ArgbColor? Stroke = null,
    double StrokeWidthDu = 0,
    double CornerRadiusDu = 0);

public sealed record ContainerNativePlan(
    ContainerOutputContext OutputContext,
    ContainerCompositionLayout Layout,
    NativeCompositionPlan Composition)
{
    public IReadOnlyDictionary<string, TemplateOccurrence> Occurrences
    {
        get;
        init;
    } = new Dictionary<string, TemplateOccurrence>();
}
