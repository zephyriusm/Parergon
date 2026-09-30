using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Watermark.App.Models.Images;
using Watermark.App.Models.Native;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Rendering;

namespace Watermark.App.Services.Native;

/// <summary>
/// Produces a fully independent Avalonia preview bitmap through the formal
/// Native Preview producer. It owns neither the returned source proxy nor the
/// returned WriteableBitmap; callers determine their deterministic lifetime.
/// </summary>
public sealed class NativePreviewBitmapRenderer
{
    private readonly NativeRenderContractSerializer _compositionSerializer;
    private readonly NativeRenderRequestBuilder _requestBuilder;

    public NativePreviewBitmapRenderer(
        NativeRenderRequestBuilder requestBuilder,
        NativeRenderContractSerializer compositionSerializer)
    {
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _compositionSerializer = compositionSerializer ?? throw new ArgumentNullException(nameof(compositionSerializer));
    }

    public WriteableBitmap Render(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);

        using var proxy = CreateProxy(sourceImage, PreviewProxyLevel.Original);
        var proxyImage = CreateProxyImage(sourceImage, proxy);
        return Render(effectiveTemplate, proxyImage, proxy);
    }

    public ManagedNativePreviewProxy CreateProxy(
        LoadedImage sourceImage,
        PreviewProxyLevel level)
    {
        ArgumentNullException.ThrowIfNull(sourceImage);

        var sourcePathUtf8 = Encoding.UTF8.GetBytes(sourceImage.SourcePath);
        if (sourcePathUtf8.Length == 0)
        {
            throw new InvalidOperationException("Native preview source path must not be empty.");
        }

        var sourcePathPin = GCHandle.Alloc(sourcePathUtf8, GCHandleType.Pinned);
        try
        {
            var request = new NativePreviewProxyRequestRaw
            {
                SourceImageFormat = MapImageFormat(sourceImage.Format),
                Orientation = MapOrientation(sourceImage.Metadata.Orientation),
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge = checked((uint)level),
                SourcePathUtf8 = Marshal.UnsafeAddrOfPinnedArrayElement(sourcePathUtf8, 0),
                SourcePathSize = checked((ulong)sourcePathUtf8.Length),
            };

            return ManagedNativePreviewProxyFactory.CreatePreviewProxy(in request);
        }
        finally
        {
            sourcePathPin.Free();
        }
    }

    public WriteableBitmap Render(
        EffectiveTemplate effectiveTemplate,
        LoadedImage proxyImage,
        ManagedNativePreviewProxy proxy)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(proxyImage);
        ArgumentNullException.ThrowIfNull(proxy);

        var composition = _requestBuilder.CreatePreviewCompositionWithDiagnostics(
            effectiveTemplate,
            proxyImage);
        var compositionUtf8 = _compositionSerializer.SerializeCompositionUtf8(composition.Composition);
        if (compositionUtf8.Length == 0)
        {
            throw new InvalidOperationException("Native preview composition must not be empty.");
        }

        var compositionPin = GCHandle.Alloc(compositionUtf8, GCHandleType.Pinned);
        try
        {
            using var nativeFrame = proxy.CreateFrame(
                Marshal.UnsafeAddrOfPinnedArrayElement(compositionUtf8, 0),
                checked((ulong)compositionUtf8.Length));
            return NativePreviewFrameBitmapBridge.Create(nativeFrame);
        }
        finally
        {
            compositionPin.Free();
        }
    }

    public static LoadedImage CreateProxyImage(
        LoadedImage sourceImage,
        ManagedNativePreviewProxy proxy)
    {
        ArgumentNullException.ThrowIfNull(sourceImage);
        ArgumentNullException.ThrowIfNull(proxy);
        if (proxy.Width > int.MaxValue || proxy.Height > int.MaxValue)
        {
            throw new InvalidOperationException("Native preview proxy dimensions exceed managed limits.");
        }

        return new LoadedImage(
            sourceImage.SourcePath,
            sourceImage.Format,
            new RasterImageSize(checked((int)proxy.Width), checked((int)proxy.Height)),
            sourceImage.IccProfile,
            sourceImage.Metadata) {
            LayoutReferenceSize = sourceImage.LayoutReferenceSize ?? PreviewImageGeometry.GetOrientedPixelSize(sourceImage),
        };
    }

    private static NativePreviewSourceImageFormat MapImageFormat(ImageFileFormat format)
    {
        return format switch
        {
            ImageFileFormat.Jpeg => NativePreviewSourceImageFormat.Jpeg,
            ImageFileFormat.Png => NativePreviewSourceImageFormat.Png,
            _ => throw new NotSupportedException($"Preview source format '{format}' is not supported."),
        };
    }

    private static NativePreviewImageOrientation MapOrientation(int? orientation)
    {
        return orientation is >= (int)NativePreviewImageOrientation.Normal
            and <= (int)NativePreviewImageOrientation.Rotate90CounterClockwise
            ? (NativePreviewImageOrientation)orientation.Value
            : NativePreviewImageOrientation.Normal;
    }
}
