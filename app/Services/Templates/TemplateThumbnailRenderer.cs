using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Uses the same resolved composition and Native rasterizer as full previews,
/// with the parent's bundled sample, or the fixed in-memory fallback.
/// </summary>
public sealed class TemplateThumbnailRenderer : ITemplateThumbnailRenderer {
    private readonly NativeRenderRequestBuilder _requestBuilder;
    private readonly NativeRenderContractSerializer _serializer;
    private readonly NativePreviewBitmapRenderer _previewRenderer;

    public TemplateThumbnailRenderer(
        NativeRenderRequestBuilder requestBuilder,
        NativeRenderContractSerializer serializer) {
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _previewRenderer = new NativePreviewBitmapRenderer(requestBuilder, serializer, useLayeredPreview: false);
    }

    public Bitmap Render(TemplateThumbnailRequest request) {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Template);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.TargetLongEdge);

        if (request.Sample is { } sample) {
            var source = TemplatePreviewSourceLoader.OpenSample(sample);
            using var rendered = _previewRenderer.Render(request.Template, source, request.FormattingOptions);
            using var pixels = rendered.Lock();
            return ScaleToFit(new Bitmap(pixels.Format, AlphaFormat.Premul,
                pixels.Address, pixels.Size, rendered.Dpi, pixels.RowBytes), request.TargetLongEdge);
        }

        var composition = _requestBuilder.CreatePreviewCompositionWithDiagnostics(
            request.Template, TemplateThumbnailSample.Image, request.FormattingOptions);
        var compositionBytes = _serializer.SerializeCompositionUtf8(composition.Composition);
        return TemplateThumbnailSample.WithPinnedPixels((pixels, size) => {
            var compositionPin = GCHandle.Alloc(compositionBytes, GCHandleType.Pinned);
            try {
                var nativeRequest = new NativePreviewRenderRequestRaw {
                    Width = TemplateThumbnailSample.Width,
                    Height = TemplateThumbnailSample.Height,
                    PixelFormat = NativePreviewInputPixelFormat.Rgb8,
                    SourceImageFormat = NativePreviewSourceImageFormat.Png,
                    RowStride = TemplateThumbnailSample.Width * 3,
                    Data = pixels,
                    DataSize = size,
                    CompositionJsonUtf8 = compositionPin.AddrOfPinnedObject(),
                    CompositionJsonSize = checked((ulong)compositionBytes.Length),
                };
                using var frame = ManagedNativePreviewFrameFactory.CreatePreviewFrame(in nativeRequest);
                using var writable = NativePreviewFrameBitmapBridge.Create(frame);
                using var pixelsBuffer = writable.Lock();
                // Avalonia's Skia resize path accepts immutable bitmaps, not
                // WriteableBitmap. Copy the validated pixels before resizing;
                // the result is independent of both the lock and Native frame.
                var bitmap = new Bitmap(pixelsBuffer.Format, AlphaFormat.Premul,
                    pixelsBuffer.Address, pixelsBuffer.Size, writable.Dpi, pixelsBuffer.RowBytes);
                return ScaleToFit(bitmap, request.TargetLongEdge);
            }
            finally {
                compositionPin.Free();
            }
        });
    }

    private static Bitmap ScaleToFit(Bitmap bitmap, int targetLongEdge) {
        var size = bitmap.PixelSize;
        var longEdge = Math.Max(size.Width, size.Height);
        if (longEdge <= targetLongEdge) {
            return bitmap;
        }
        try {
            var scale = targetLongEdge / (double)longEdge;
            var scaledSize = new PixelSize(
                Math.Max(1, (int)Math.Round(size.Width * scale)),
                Math.Max(1, (int)Math.Round(size.Height * scale)));
            return bitmap.CreateScaledBitmap(scaledSize, BitmapInterpolationMode.HighQuality);
        }
        finally {
            bitmap.Dispose();
        }
    }
}
