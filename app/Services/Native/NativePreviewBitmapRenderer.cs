using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Produces a fully independent Avalonia preview bitmap through the formal
/// Native Preview producer. It owns neither the returned source proxy nor the
/// returned WriteableBitmap; callers determine their deterministic lifetime.
/// </summary>
public sealed class NativePreviewBitmapRenderer
{
    private readonly NativeRenderContractSerializer _compositionSerializer;
    private readonly NativeRenderRequestBuilder _requestBuilder;
    private readonly bool _useLayeredPreview;

    public NativePreviewBitmapRenderer(
        NativeRenderRequestBuilder requestBuilder,
        NativeRenderContractSerializer compositionSerializer,
        bool? useLayeredPreview = null)
    {
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _compositionSerializer = compositionSerializer ?? throw new ArgumentNullException(nameof(compositionSerializer));
        _useLayeredPreview = useLayeredPreview
            ?? string.Equals(Environment.GetEnvironmentVariable("PARERGON_PREVIEW_LAYERS"), "1", StringComparison.Ordinal);
    }

    public WriteableBitmap Render(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage,
        MetadataFormattingOptions? formattingOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);
        cancellationToken.ThrowIfCancellationRequested();

        using var proxy = CreateProxy(sourceImage, PreviewProxyLevel.Original);
        cancellationToken.ThrowIfCancellationRequested();
        var proxyImage = CreateProxyImage(sourceImage, proxy);
        return Render(effectiveTemplate, proxyImage, proxy, formattingOptions, cancellationToken);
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
                Orientation = NativeImageOrientationMapper.Map(sourceImage.Metadata.Orientation),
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
        ManagedNativePreviewProxy proxy,
        MetadataFormattingOptions? formattingOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(proxyImage);
        ArgumentNullException.ThrowIfNull(proxy);
        cancellationToken.ThrowIfCancellationRequested();

        NativePreviewCompositionBuildResult composition;
        using (PreviewTimingOperation.MeasureCurrent("composition")) {
            composition = _requestBuilder.CreatePreviewCompositionWithDiagnostics(
                effectiveTemplate, proxyImage, formattingOptions);
        }
        cancellationToken.ThrowIfCancellationRequested();
        byte[] compositionUtf8;
        using (PreviewTimingOperation.MeasureCurrent("serialization")) {
            compositionUtf8 = _compositionSerializer.SerializeCompositionUtf8(composition.Composition);
        }
        if (compositionUtf8.Length == 0)
        {
            throw new InvalidOperationException("Native preview composition must not be empty.");
        }
        cancellationToken.ThrowIfCancellationRequested();

        var compositionPin = GCHandle.Alloc(compositionUtf8, GCHandleType.Pinned);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ManagedNativePreviewFrame nativeFrame;
            NativePreviewLayerStatisticsRaw layers;
            NativePreviewDiagnosticsV2Raw nativeDiagnostics = default;
            var collectDiagnostics = PreviewTimingOperation.HasCurrent;
            using (PreviewTimingOperation.MeasureCurrent("native_render")) {
                if (collectDiagnostics) {
                    nativeFrame = proxy.CreateDiagnosticFrame(
                        Marshal.UnsafeAddrOfPinnedArrayElement(compositionUtf8, 0),
                        checked((ulong)compositionUtf8.Length), _useLayeredPreview, out nativeDiagnostics);
                    layers = nativeDiagnostics.Preview.Layers;
                } else {
                    nativeFrame = proxy.CreateFrame(
                        Marshal.UnsafeAddrOfPinnedArrayElement(compositionUtf8, 0),
                        checked((ulong)compositionUtf8.Length), _useLayeredPreview, out layers);
                }
            }
            using (nativeFrame)
            {
                if (collectDiagnostics) {
                    PreviewTimingOperation.RecordCurrentNative(nativeDiagnostics.ToTiming());
                }
                if (collectDiagnostics && _useLayeredPreview) {
                    PreviewTimingOperation.RecordCurrentLayers(new PreviewLayerTiming(
                        layers.BaseReused != 0, layers.CachedPixelBytes, layers.CachedBases,
                        layers.BaseRenderMicroseconds / 1000d, layers.ContentRenderMicroseconds / 1000d));
                }
                cancellationToken.ThrowIfCancellationRequested();
                using (PreviewTimingOperation.MeasureCurrent("bitmap_copy")) {
                    return NativePreviewFrameBitmapBridge.Create(nativeFrame);
                }
            }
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
}
