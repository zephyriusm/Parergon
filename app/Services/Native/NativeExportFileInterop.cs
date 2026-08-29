using System.Runtime.InteropServices;
using Watermark.App.Models.Native;

namespace Watermark.App.Services.Native;

internal static class NativeExportFileInterop {
    private const string NativeLibraryName = "watermark_renderer";

    [DllImport(
        NativeLibraryName,
        EntryPoint = "export_rendered_file",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativeExportFileStatus ExportRenderedFile(
        in NativeExportFileRequestRaw request);

    [DllImport(
        NativeLibraryName,
        EntryPoint = "get_native_export_file_request_abi_layout",
        CallingConvention = CallingConvention.Cdecl,
        ExactSpelling = true)]
    internal static extern NativeExportFileStatus GetNativeExportFileRequestAbiLayout(
        out NativeExportFileRequestAbiLayout output);
}
