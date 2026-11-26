using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Models.Rendering;

/// <summary>
/// 预览渲染目标规格：全画布按长边上限缩放，或视口按真实物理像素直接单次光栅化。
/// </summary>
public abstract record PreviewRenderTarget
{
    public sealed record FullCanvas(int MaximumLongEdge, double RenderScaling = 1d) : PreviewRenderTarget;

    public sealed record Viewport(
        DuRect RegionDu,
        RasterImageSize MaxPhysicalSize,
        double RenderScaling = 1d) : PreviewRenderTarget;
}
