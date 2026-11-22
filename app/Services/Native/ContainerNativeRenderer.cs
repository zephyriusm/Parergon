using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Runs the same captured physical composition through oriented Preview and Export.
/// Gallery and Studio use this renderer without the legacy EffectiveTemplate builder.
/// </summary>
public sealed class ContainerNativeRenderer(
    NativeRenderContractSerializer serializer,
    NativeImageExportWriter exporter)
{
    private readonly NativeRenderContractSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    private readonly NativeImageExportWriter _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source,
        CancellationToken cancellationToken = default)
    {
        return RenderPreview(plan, source, maximumLongEdge: 0, cancellationToken);
    }

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source, int maximumLongEdge,
        CancellationToken cancellationToken = default)
    {
        ValidateSource(plan, source);
        cancellationToken.ThrowIfCancellationRequested();
        if (plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeLogoInfoBarItem>().Any(item => item.Logo.Opacity is { } opacity && opacity != 1))
        {
            EnsureTemplateNativeContract();
        }
        else
        {
            EnsureNativeContract();
        }

        if (maximumLongEdge < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumLongEdge));
        }

        var composition = _serializer.SerializeCompositionUtf8(ContainerPreviewCompositionScaler.Scale(
            plan.Composition, maximumLongEdge, plan.OutputContext.OrientedSourceSize));
        // Proxies apply the captured EXIF orientation and ICC conversion before
        // consuming the already resolved composition. Display resolution does not enter layout.
        using var proxy          = CreateOrientedProxy(source);
        GCHandle  compositionPin = default;
        try
        {
            compositionPin = GCHandle.Alloc(composition, GCHandleType.Pinned);
            using var frame = proxy.CreateFrame(compositionPin.AddrOfPinnedObject(), (ulong)composition.Length,
                false, out _);
            cancellationToken.ThrowIfCancellationRequested();
            return NativePreviewFrameBitmapBridge.Create(frame);
        }
        finally
        {
            if (compositionPin.IsAllocated)
            {
                compositionPin.Free();
            }
        }
    }

    private static ManagedNativePreviewProxy CreateOrientedProxy(LoadedImage source)
    {
        var path = Encoding.UTF8.GetBytes(Path.GetFullPath(source.SourcePath));
        var pin  = GCHandle.Alloc(path, GCHandleType.Pinned);
        try
        {
            var request = new NativePreviewProxyRequestRaw
            {
                SourceImageFormat = source.Format switch
                {
                    ImageFileFormat.Png => NativePreviewSourceImageFormat.Png,
                    ImageFileFormat.Jpeg => NativePreviewSourceImageFormat.Jpeg,
                    _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
                },
                Orientation        = NativeImageOrientationMapper.Map(source.Metadata.Orientation),
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge     = (uint)PreviewProxyLevel.Original,
                SourcePathUtf8     = pin.AddrOfPinnedObject(),
                SourcePathSize     = (ulong)path.Length,
            };
            return ManagedNativePreviewProxyFactory.CreatePreviewProxy(in request);
        }
        finally
        {
            pin.Free();
        }
    }

    public NativeRenderRequest CreateExportRequest(ContainerNativePlan plan, LoadedImage source,
        NativeOutputImage output)
    {
        ValidateSource(plan, source);
        ArgumentNullException.ThrowIfNull(output);
        return new NativeRenderRequest(NativeRenderContract.Version,
            new NativeInputImage(Path.GetFullPath(source.SourcePath), source.Format switch
            {
                ImageFileFormat.Png => NativeImageFormat.Png,
                ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
                _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
            }, plan.OutputContext.OrientedSourceSize), output with { Path = Path.GetFullPath(output.Path) },
            plan.Composition);
    }

    /// <summary>
    /// Exports the validation composition. OutputContext PPI participates in
    /// font geometry but is not yet written to output-file metadata.
    /// </summary>
    public void Export(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output)
    {
        EnsureNativeContract();
        _exporter.Write(CreateExportRequest(plan, source, output), source.Metadata.Orientation);
    }

    // Preview transports bare composition JSON, so its existing ABI cannot
    // reject new paint fields by request version. Refuse older DLLs explicitly.
    internal static void EnsureNativeContract(Func<uint>? queryVersion = null)
    {
        EnsureVersion(9, queryVersion);
    }

    internal static void EnsureTemplateNativeContract(Func<uint>? queryVersion = null)
    {
        EnsureVersion(10, queryVersion);
    }

    private static void EnsureVersion(uint minimum, Func<uint>? queryVersion)
    {
        uint version;
        try
        {
            version = (queryVersion ?? NativePreviewFrameInterop.GetNativeRenderContractVersion)();
        }
        catch (EntryPointNotFoundException error)
        {
            throw new NotSupportedException(
                $"Container rendering requires Native render contract version {minimum} or later; the loaded renderer does not expose its contract version.",
                error);
        }

        if (version < minimum)
        {
            throw new NotSupportedException(
                $"Container rendering requires Native render contract version {minimum} or later; the loaded renderer reports version {version}.");
        }
    }

    private static void ValidateSource(ContainerNativePlan plan, LoadedImage source)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        if (source.Metadata.Orientation is not (null or >= 1 and <= 8))
        {
            throw new ContainerLayoutException("source.orientation",
                "Source orientation must be EXIF 1 through 8 or absent.");
        }

        if (PreviewImageGeometry.GetOrientedPixelSize(source) != plan.OutputContext.OrientedSourceSize)
        {
            throw new ContainerLayoutException("source.pixelSize",
                "The source does not match the captured output context.");
        }
    }
}
