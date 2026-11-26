using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

/// <summary>
/// Copies a validated Native preview frame into an independent Avalonia bitmap.
/// It never owns or disposes the source frame.
/// </summary>
public static class NativePreviewFrameBitmapBridge
{
    private const double BaseDpi = 96d;

    public static WriteableBitmap Create(ManagedNativePreviewFrame frame) =>
        Create(frame, 1d);

    public static WriteableBitmap Create(ManagedNativePreviewFrame frame, double renderScaling)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var effectiveScale = double.IsFinite(renderScaling) && renderScaling > 0d ? renderScaling : 1d;
        var bitmapDpi      = new Vector(BaseDpi * effectiveScale, BaseDpi * effectiveScale);

        // Read the pointer before allocating a bitmap so an already-disposed
        // source fails without creating any destination resource.
        var              sourceAddress = frame.Data;
        var              copyPlan      = CreateCopyPlan(frame);
        WriteableBitmap? bitmap        = null;
        try
        {
            bitmap = new WriteableBitmap(
                copyPlan.Size,
                bitmapDpi,
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using (var framebuffer = bitmap.Lock())
            {
                CopyRows(frame, sourceAddress, framebuffer, copyPlan);
            }

            var result = bitmap;
            bitmap = null;
            return result;
        }
        catch
        {
            bitmap?.Dispose();
            throw;
        }
    }

    internal static void CopyRows(ManagedNativePreviewFrame frame, ILockedFramebuffer framebuffer)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(framebuffer);

        var sourceAddress = frame.Data;
        var copyPlan      = CreateCopyPlan(frame);
        ValidateFramebuffer(framebuffer, copyPlan);
        CopyRows(frame, sourceAddress, framebuffer, copyPlan);
    }

    private static CopyPlan CreateCopyPlan(ManagedNativePreviewFrame frame)
    {
        if (frame.Width == 0 || frame.Height == 0)
        {
            throw new InvalidOperationException("Native preview frame dimensions must be positive.");
        }

        if (frame.Width > int.MaxValue || frame.Height > int.MaxValue)
        {
            throw new InvalidOperationException("Native preview frame dimensions exceed Avalonia limits.");
        }

        if (frame.PixelFormat != NativePreviewPixelFormat.Bgra8
            || frame.AlphaMode != NativePreviewAlphaMode.Premultiplied)
        {
            throw new InvalidOperationException("Native preview frame format must be BGRA8 premultiplied.");
        }

        if (!TryMultiply(frame.Width, 4UL, out var rowCopyBytes)
            || frame.RowStride < rowCopyBytes
            || !TryMultiply(frame.RowStride, frame.Height, out var requiredSourceBytes)
            || frame.DataSize < requiredSourceBytes)
        {
            throw new InvalidOperationException("Native preview frame stride or data size is invalid.");
        }

        if (rowCopyBytes > int.MaxValue
            || !FitsNativeOffset(requiredSourceBytes - frame.RowStride))
        {
            throw new InvalidOperationException("Native preview frame offsets exceed the process address space.");
        }

        return new CopyPlan(
            new PixelSize(checked((int)frame.Width), checked((int)frame.Height)),
            rowCopyBytes);
    }

    private static void ValidateFramebuffer(ILockedFramebuffer framebuffer, CopyPlan copyPlan)
    {
        if (framebuffer.Size != copyPlan.Size
            || framebuffer.Format != PixelFormat.Bgra8888
            || framebuffer.AlphaFormat != AlphaFormat.Premul
            || framebuffer.Address == IntPtr.Zero
            || framebuffer.RowBytes <= 0
            || (ulong)framebuffer.RowBytes < copyPlan.RowCopyBytes)
        {
            throw new InvalidOperationException("Avalonia framebuffer does not match the preview frame contract.");
        }

        if (!TryMultiply((ulong)framebuffer.RowBytes, (ulong)copyPlan.Size.Height, out var destinationBytes)
            || !FitsNativeOffset(destinationBytes - (ulong)framebuffer.RowBytes))
        {
            throw new InvalidOperationException("Avalonia framebuffer offsets exceed the process address space.");
        }
    }

    private static unsafe void CopyRows(
        ManagedNativePreviewFrame frame,
        IntPtr sourceAddress,
        ILockedFramebuffer framebuffer,
        CopyPlan copyPlan)
    {
        var source            = (byte*)sourceAddress;
        var destination       = (byte*)framebuffer.Address;
        var sourceStride      = frame.RowStride;
        var destinationStride = (ulong)framebuffer.RowBytes;
        var rowCopyBytes      = checked((long)copyPlan.RowCopyBytes);

        for (var y = 0U; y < frame.Height; ++y)
        {
            var sourceOffset      = sourceStride * y;
            var destinationOffset = destinationStride * y;
            Buffer.MemoryCopy(
                source + (nint)sourceOffset,
                destination + (nint)destinationOffset,
                rowCopyBytes,
                rowCopyBytes);
        }
    }

    private static bool TryMultiply(ulong left, ulong right, out ulong result)
    {
        if (left != 0 && right > ulong.MaxValue / left)
        {
            result = 0;
            return false;
        }

        result = left * right;
        return true;
    }

    private static bool FitsNativeOffset(ulong offset)
    {
        return IntPtr.Size == sizeof(long) || offset <= uint.MaxValue;
    }

    private readonly record struct CopyPlan(
        PixelSize Size,
        ulong RowCopyBytes);
}
