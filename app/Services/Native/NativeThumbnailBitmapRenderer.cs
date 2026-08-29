using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Watermark.App.Models.Images;
using Watermark.App.Models.Native;

namespace Watermark.App.Services.Native;

/// <summary>
/// Managed adapter for the source-only Thumbnail Native Pipeline. It creates
/// no Preview proxy and never accepts an EffectiveTemplate or Preview state.
/// </summary>
public sealed class NativeThumbnailBitmapRenderer
{
    public WriteableBitmap Render(
        string sourcePath,
        ImageFileFormat format,
        int orientation,
        int targetLongEdge)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        if (targetLongEdge <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetLongEdge));
        }

        var sourcePathUtf8 = Encoding.UTF8.GetBytes(Path.GetFullPath(sourcePath));
        if (sourcePathUtf8.Length == 0)
        {
            throw new InvalidOperationException("Thumbnail source path must not be empty.");
        }

        var sourcePathPin = GCHandle.Alloc(sourcePathUtf8, GCHandleType.Pinned);
        try
        {
            var request = new NativeThumbnailRequestRaw
            {
                SourceImageFormat = MapImageFormat(format),
                Orientation = MapOrientation(orientation),
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge = checked((uint)targetLongEdge),
                SourcePathUtf8 = Marshal.UnsafeAddrOfPinnedArrayElement(sourcePathUtf8, 0),
                SourcePathSize = checked((ulong)sourcePathUtf8.Length),
            };

            using var frame = ManagedNativePreviewFrameFactory.CreateThumbnailFrameFromFile(in request);
            return NativePreviewFrameBitmapBridge.Create(frame);
        }
        finally
        {
            sourcePathPin.Free();
        }
    }

    private static NativePreviewSourceImageFormat MapImageFormat(ImageFileFormat format)
    {
        return format switch
        {
            ImageFileFormat.Jpeg => NativePreviewSourceImageFormat.Jpeg,
            ImageFileFormat.Png => NativePreviewSourceImageFormat.Png,
            _ => throw new NotSupportedException($"Thumbnail source format '{format}' is not supported."),
        };
    }

    private static NativePreviewImageOrientation MapOrientation(int orientation)
    {
        return orientation is >= (int)NativePreviewImageOrientation.Normal
            and <= (int)NativePreviewImageOrientation.Rotate90CounterClockwise
            ? (NativePreviewImageOrientation)orientation
            : NativePreviewImageOrientation.Normal;
    }
}
