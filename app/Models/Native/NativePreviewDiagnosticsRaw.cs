using System.Runtime.InteropServices;
using Parergon.App.Models.Rendering;

namespace Parergon.App.Models.Native;

/// <summary>Version 1 of the size-checked, opt-in Native diagnostic ABI.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePreviewDiagnosticsRaw
{
    internal static readonly uint Size = checked((uint)Marshal.SizeOf<NativePreviewDiagnosticsRaw>());
    public                   uint StructSize;
    public                   uint Version;
    public                   NativePreviewLayerStatisticsRaw Layers;
    public                   ulong TotalMicroseconds;
    public                   ulong CompositionParseMicroseconds;
    public                   ulong RasterRenderMicroseconds;
    public                   ulong CanvasAllocateMicroseconds;
    public                   ulong CanvasClearMicroseconds;
    public                   ulong BackgroundCoverMicroseconds;
    public                   ulong BackgroundBlurMicroseconds;
    public                   ulong BackgroundDownsampleMicroseconds;
    public                   ulong BackgroundGaussianHorizontalMicroseconds;
    public                   ulong BackgroundGaussianVerticalMicroseconds;
    public                   ulong BackgroundUpsampleMicroseconds;
    public                   ulong PhotoPrepareMicroseconds;
    public                   ulong SourcePlaceMicroseconds;
    public                   ulong BorderRenderMicroseconds;
    public                   ulong ShadowMicroseconds;
    public                   ulong ContentRenderMicroseconds;
    public                   ulong AutoForegroundMicroseconds;
    public                   ulong TextMeasureMicroseconds;
    public                   ulong TextRasterizeMicroseconds;
    public                   ulong TextCompositeMicroseconds;
    public                   ulong LogoDecodeMicroseconds;
    public                   ulong LogoResizeMicroseconds;
    public                   ulong LogoCompositeMicroseconds;
    public                   ulong ConnectorRenderMicroseconds;
    public                   ulong BaseCloneMicroseconds;
    public                   ulong ColorTransformMicroseconds;
    public                   ulong RasterOtherMicroseconds;
    public                   ulong OutputIccMicroseconds;
    public                   ulong OutputAllocateMicroseconds;
    public                   ulong OutputPackMicroseconds;
    public                   ulong FramePublishMicroseconds;

    public readonly PreviewNativeTiming ToTiming() => new(TotalMicroseconds / 1000d,
        Array.AsReadOnly(new[]
        {
            new PreviewNativeStageTiming("composition_parse", CompositionParseMicroseconds / 1000d),
            new PreviewNativeStageTiming("raster_render", RasterRenderMicroseconds / 1000d, true),
            new PreviewNativeStageTiming("canvas_allocate", CanvasAllocateMicroseconds / 1000d),
            new PreviewNativeStageTiming("canvas_clear", CanvasClearMicroseconds / 1000d),
            new PreviewNativeStageTiming("background_cover", BackgroundCoverMicroseconds / 1000d),
            new PreviewNativeStageTiming("background_blur", BackgroundBlurMicroseconds / 1000d, true),
            new PreviewNativeStageTiming("background_downsample", BackgroundDownsampleMicroseconds / 1000d),
            new PreviewNativeStageTiming("background_gaussian_horizontal",
                BackgroundGaussianHorizontalMicroseconds / 1000d),
            new PreviewNativeStageTiming("background_gaussian_vertical",
                BackgroundGaussianVerticalMicroseconds / 1000d),
            new PreviewNativeStageTiming("background_upsample", BackgroundUpsampleMicroseconds / 1000d),
            new PreviewNativeStageTiming("photo_prepare", PhotoPrepareMicroseconds / 1000d),
            new PreviewNativeStageTiming("source_place", SourcePlaceMicroseconds / 1000d, true),
            new PreviewNativeStageTiming("border_render", BorderRenderMicroseconds / 1000d),
            new PreviewNativeStageTiming("shadow", ShadowMicroseconds / 1000d),
            new PreviewNativeStageTiming("content_render", ContentRenderMicroseconds / 1000d, true),
            new PreviewNativeStageTiming("auto_foreground", AutoForegroundMicroseconds / 1000d),
            new PreviewNativeStageTiming("text_measure", TextMeasureMicroseconds / 1000d),
            new PreviewNativeStageTiming("text_rasterize", TextRasterizeMicroseconds / 1000d),
            new PreviewNativeStageTiming("text_composite", TextCompositeMicroseconds / 1000d),
            new PreviewNativeStageTiming("logo_decode", LogoDecodeMicroseconds / 1000d),
            new PreviewNativeStageTiming("logo_resize", LogoResizeMicroseconds / 1000d),
            new PreviewNativeStageTiming("logo_composite", LogoCompositeMicroseconds / 1000d),
            new PreviewNativeStageTiming("connector_render", ConnectorRenderMicroseconds / 1000d),
            new PreviewNativeStageTiming("base_clone", BaseCloneMicroseconds / 1000d),
            new PreviewNativeStageTiming("color_transform", ColorTransformMicroseconds / 1000d),
            new PreviewNativeStageTiming("raster_other", RasterOtherMicroseconds / 1000d),
            new PreviewNativeStageTiming("output_icc", OutputIccMicroseconds / 1000d),
            new PreviewNativeStageTiming("output_allocate", OutputAllocateMicroseconds / 1000d),
            new PreviewNativeStageTiming("output_pack", OutputPackMicroseconds / 1000d),
            new PreviewNativeStageTiming("frame_publish", FramePublishMicroseconds / 1000d),
        }));
}
