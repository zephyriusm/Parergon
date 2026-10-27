using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Rendering.Containers;

/// <summary>
/// Evaluated content for the layout-to-pixels validation path. Bindings and
/// style requests are resolved before this input; this is not a template schema.
/// </summary>
public sealed record ContainerPaintDocument {
    public required ContainerLayoutDocument Layout { get; init; }
    public IReadOnlyDictionary<string, ContainerLeafPaint> Leaves { get; init; } = new Dictionary<string, ContainerLeafPaint>();
    public IReadOnlyDictionary<string, ContainerDecoration> Decorations { get; init; } = new Dictionary<string, ContainerDecoration>();
    public IReadOnlyDictionary<string, ArgbColor> SurfaceColors { get; init; } = new Dictionary<string, ArgbColor>();
    public IReadOnlyDictionary<string, ArgbColor> SeparatorColors { get; init; } = new Dictionary<string, ArgbColor>();
    public ArgbColor CanvasColor { get; init; } = new(255, 255, 255, 255);
    public NativeBackgroundPlan? Background { get; init; }
    public double PhotoCornerRadiusDu { get; init; }
}

public abstract record ContainerLeafPaint;

public sealed record ContainerTextPaint(string Text, string FontId, ContainerFontSize FontSize, ArgbColor Color)
    : ContainerLeafPaint;

public sealed record ContainerGraphicPaint(string AssetId, DuSize DesignSize) : ContainerLeafPaint;

public sealed record ContainerRectanglePaint(DuSize Size, ArgbColor Color) : ContainerLeafPaint;

public sealed record ContainerDecoration(
    ArgbColor? Background = null,
    ArgbColor? Stroke = null,
    double StrokeWidthDu = 0,
    double CornerRadiusDu = 0);

public sealed record ContainerNativePlan(
    ContainerOutputContext OutputContext,
    ContainerCompositionLayout Layout,
    NativeCompositionPlan Composition);
