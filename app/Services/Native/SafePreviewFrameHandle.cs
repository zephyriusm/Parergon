using Microsoft.Win32.SafeHandles;

namespace Watermark.App.Services.Native;

/// <summary>
/// The sole managed owner of one Native FrameHandle. Its finalizer path is a
/// last-resort leak safeguard; normal callers release it through Dispose.
/// </summary>
public sealed class SafePreviewFrameHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    internal SafePreviewFrameHandle(IntPtr frameHandle)
        : base(ownsHandle: true)
    {
        SetHandle(frameHandle);
    }

    protected override bool ReleaseHandle()
    {
        NativePreviewFrameInterop.ReleasePreviewFrame(handle);
        return true;
    }
}
