using Microsoft.Win32.SafeHandles;

namespace Watermark.App.Services.Native;

/// <summary>
/// The sole managed owner of one Native PreviewProxyHandle. Normal preview
/// scheduling disposes this deterministically; finalization is only a leak
/// safeguard.
/// </summary>
public sealed class SafePreviewProxyHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    internal SafePreviewProxyHandle(IntPtr proxyHandle)
        : base(ownsHandle: true)
    {
        SetHandle(proxyHandle);
    }

    protected override bool ReleaseHandle()
    {
        NativePreviewFrameInterop.ReleasePreviewProxy(handle);
        return true;
    }
}
