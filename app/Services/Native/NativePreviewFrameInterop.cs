using System.Runtime.InteropServices;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

/// <summary>
/// The direct Native renderer ABI. This is internal so formal callers cannot
/// manually release or re-transfer raw FrameHandle values.
/// </summary>
internal static class NativePreviewFrameInterop
{
    private const string NativeLibraryName = "watermark_renderer";

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_render_contract_version",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern uint GetNativeRenderContractVersion();

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_test_frame",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateTestFrame(
        uint width,
        uint height,
        uint rowPaddingBytes,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_preview_frame",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreatePreviewFrame(
        in NativePreviewRenderRequestRaw request,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_preview_frame_from_file",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreatePreviewFrameFromFile(
        in NativePreviewFileRenderRequestRaw request,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_preview_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreatePreviewProxy(
        in NativePreviewProxyRequestRaw request,
        out NativePreviewProxyRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_preview_frame_from_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreatePreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_raw_preview_frame_from_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateRawPreviewFrameFromProxy(
        in NativePreviewProxyRawFrameRequestRaw request,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_layered_preview_frame_from_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateLayeredPreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request,
        out NativePreviewFrameRaw output,
        out NativePreviewLayerStatisticsRaw statistics);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_diagnostic_preview_frame_v2_from_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateDiagnosticPreviewFrameV2FromProxy(
        in NativePreviewProxyRenderRequestRaw request, uint useLayers,
        out NativePreviewFrameRaw frame, out NativePreviewDiagnosticsV2Raw statistics, uint statisticsSize);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_diagnostic_preview_frame_from_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateDiagnosticPreviewFrameFromProxy(
        in NativePreviewProxyRenderRequestRaw request,
        uint useLayers,
        out NativePreviewFrameRaw output,
        out NativePreviewDiagnosticsRaw statistics,
        uint statisticsSize);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "create_thumbnail_frame_from_file",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus CreateThumbnailFrameFromFile(
        in NativeThumbnailRequestRaw request,
        out NativePreviewFrameRaw output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "validate_preview_frame",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus ValidatePreviewFrame(
        in NativePreviewFrameRaw frame);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_frame_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewFrameAbiLayout(
        out NativePreviewFrameAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_render_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewRenderRequestAbiLayout(
        out NativePreviewRenderRequestAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_file_render_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewFileRenderRequestAbiLayout(
        out NativePreviewFileRenderRequestAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_proxy_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewProxyRequestAbiLayout(
        out NativePreviewProxyRequestAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_proxy_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewProxyAbiLayout(
        out NativePreviewProxyAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_proxy_render_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewProxyRenderRequestAbiLayout(
        out NativePreviewProxyRenderRequestAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_preview_proxy_raw_frame_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativePreviewFrameStatus GetNativePreviewProxyRawFrameRequestAbiLayout(
        out NativePreviewProxyRawFrameRequestAbiLayout output);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "release_preview_frame",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern void ReleasePreviewFrame(IntPtr frameHandle);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "release_preview_proxy",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern void ReleasePreviewProxy(IntPtr proxyHandle);
}
