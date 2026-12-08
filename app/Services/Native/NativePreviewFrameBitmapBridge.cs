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

    private static CopyPlan CreateCopyPlan(ManagedNativePreviewFrame frame) =>
        CreateCopyPlan(frame.Width, frame.Height, frame.RowCopyBytes);

    internal static CopyPlan CreateCopyPlan(uint width, uint height, ulong rowCopyBytes)
    {
        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new InvalidOperationException("Native preview frame dimensions exceed Avalonia limits.");
        }

        if (rowCopyBytes > int.MaxValue)
        {
            throw new InvalidOperationException("Native preview frame row byte count exceeds Avalonia limits.");
        }

        return new CopyPlan(
            new PixelSize((int)width, (int)height),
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

        if (!NativePreviewFrameValidator.TryMultiply((ulong)framebuffer.RowBytes, (ulong)copyPlan.Size.Height,
                out var destinationBytes)
            || !NativePreviewFrameValidator.FitsNativeOffset(destinationBytes - (ulong)framebuffer.RowBytes))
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

    internal readonly record struct CopyPlan(
        PixelSize Size,
        ulong RowCopyBytes);
}
