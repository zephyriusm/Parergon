using System.Runtime.InteropServices;
using Parergon.App.Models.Logos;

namespace Parergon.App.Services.Native;

internal static class NativeLogoMeasurementInterop
{
    [DllImport("watermark_renderer", EntryPoint = "measure_logo_content_bounds_utf8",
        CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    internal static extern int MeasureContentBounds(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string resourcePath,
        LogoFormat format,
        double intrinsicWidth,
        double intrinsicHeight,
        out double top,
        out double bottom);
}
