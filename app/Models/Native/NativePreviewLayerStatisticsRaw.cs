using System.Runtime.InteropServices;

namespace Parergon.App.Models.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct NativePreviewLayerStatisticsRaw
{
    public ulong BaseRenderMicroseconds;
    public ulong ContentRenderMicroseconds;
    public ulong CachedPixelBytes;
    public uint  CachedBases;
    public uint  BaseReused;
}
