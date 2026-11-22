using System.Runtime.InteropServices;

namespace Parergon.App.Models.Native;

public enum NativeExportFileStatus
{
    Success           = 0,
    InvalidArgument   = 1,
    InvalidContract   = 2,
    InputFailed       = 3,
    RenderFailed      = 4,
    EncodeFailed      = 5,
    OutputExists      = 6,
    OutputWriteFailed = 7,
    Overflow          = 8,
    AllocationFailed  = 9,
    InternalError     = 10,
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct NativeExportFileRequestRaw
{
    public NativePreviewImageOrientation Orientation;
    public IntPtr                        RenderRequestJsonUtf8;
    public ulong                         RenderRequestJsonSize;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeExportFileRequestAbiLayout
{
    public uint StructSize;
    public uint OrientationOffset;
    public uint RenderRequestJsonUtf8Offset;
    public uint RenderRequestJsonSizeOffset;
}
