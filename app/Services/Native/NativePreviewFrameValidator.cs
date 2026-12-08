using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

/// <summary>
/// Validates the managed view of the Native preview-frame ABI without reading
/// frame pixels or assuming ownership of FrameHandle.
/// </summary>
public static class NativePreviewFrameValidator
{
    public static bool TryValidate(NativePreviewFrameRaw frame, out string? error) =>
        TryValidate(frame, out _, out _, out error);

    internal static bool TryValidate(
        NativePreviewFrameRaw frame,
        out ulong rowCopyBytes,
        out ulong requiredDataSize,
        out string? error)
    {
        rowCopyBytes     = 0;
        requiredDataSize = 0;

        if (frame.Width == 0 || frame.Height == 0)
        {
            error = "Preview frame dimensions must be positive.";
            return false;
        }

        if (frame.PixelFormat != NativePreviewPixelFormat.Bgra8)
        {
            error = "Preview frame pixels must use BGRA8.";
            return false;
        }

        if (frame.AlphaMode != NativePreviewAlphaMode.Premultiplied)
        {
            error = "Preview frame alpha must be premultiplied.";
            return false;
        }

        if (frame.Data == IntPtr.Zero || frame.FrameHandle == IntPtr.Zero)
        {
            error = "Preview frame data and ownership handle must be non-null.";
            return false;
        }

        if (!TryMultiply(frame.Width, 4UL, out var minimumRowStride)
            || frame.RowStride < minimumRowStride
            || !TryMultiply(frame.RowStride, frame.Height, out var minimumDataSize)
            || frame.DataSize < minimumDataSize)
        {
            error = "Preview frame stride or data size is invalid.";
            return false;
        }

        if (!FitsNativeOffset(minimumDataSize - frame.RowStride))
        {
            error = "Preview frame offsets exceed the process address space.";
            return false;
        }

        rowCopyBytes     = minimumRowStride;
        requiredDataSize = minimumDataSize;
        error            = null;
        return true;
    }

    internal static bool TryMultiply(ulong left, ulong right, out ulong result)
    {
        if (left != 0 && right > ulong.MaxValue / left)
        {
            result = 0;
            return false;
        }

        result = left * right;
        return true;
    }

    internal static bool FitsNativeOffset(ulong offset) =>
        IntPtr.Size == sizeof(long) || offset <= uint.MaxValue;
}
