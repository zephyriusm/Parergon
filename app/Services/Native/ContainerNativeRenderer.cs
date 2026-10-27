using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering.Containers;

namespace Parergon.App.Services.Native;

/// <summary>
/// Runs the same captured physical composition through file Preview and Export.
/// This validation entry point does not use the legacy EffectiveTemplate builder.
/// </summary>
public sealed class ContainerNativeRenderer(
    NativeRenderContractSerializer serializer,
    NativeImageExportWriter exporter) {
    private readonly NativeRenderContractSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    private readonly NativeImageExportWriter _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));

    public WriteableBitmap RenderPreview(ContainerNativePlan plan, LoadedImage source, CancellationToken cancellationToken = default) {
        ValidateSource(plan, source);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNativeContract();
        var path = Encoding.UTF8.GetBytes(Path.GetFullPath(source.SourcePath));
        var composition = _serializer.SerializeCompositionUtf8(plan.Composition);
        GCHandle pathPin = default;
        GCHandle compositionPin = default;
        try {
            pathPin = GCHandle.Alloc(path, GCHandleType.Pinned);
            compositionPin = GCHandle.Alloc(composition, GCHandleType.Pinned);
            var request = new NativePreviewFileRenderRequestRaw {
                SourceImageFormat = source.Format switch {
                    ImageFileFormat.Png => NativePreviewSourceImageFormat.Png,
                    ImageFileFormat.Jpeg => NativePreviewSourceImageFormat.Jpeg,
                    _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
                },
                SourcePathUtf8 = pathPin.AddrOfPinnedObject(), SourcePathSize = (ulong)path.Length,
                CompositionJsonUtf8 = compositionPin.AddrOfPinnedObject(), CompositionJsonSize = (ulong)composition.Length,
            };
            using var frame = ManagedNativePreviewFrameFactory.CreatePreviewFrameFromFile(in request);
            cancellationToken.ThrowIfCancellationRequested();
            return NativePreviewFrameBitmapBridge.Create(frame);
        }
        finally {
            if (compositionPin.IsAllocated) {
                compositionPin.Free();
            }
            if (pathPin.IsAllocated) {
                pathPin.Free();
            }
        }
    }

    public NativeRenderRequest CreateExportRequest(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output) {
        ValidateSource(plan, source);
        ArgumentNullException.ThrowIfNull(output);
        return new NativeRenderRequest(NativeRenderContract.Version,
            new NativeInputImage(Path.GetFullPath(source.SourcePath), source.Format switch {
                ImageFileFormat.Png => NativeImageFormat.Png,
                ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
                _ => throw new ContainerLayoutException("source.format", "Unsupported source format."),
            }, source.PixelSize), output with { Path = Path.GetFullPath(output.Path) }, plan.Composition);
    }

    /// <summary>
    /// Exports the validation composition. OutputContext PPI participates in
    /// font geometry but is not yet written to output-file metadata.
    /// </summary>
    public void Export(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output) {
        EnsureNativeContract();
        _exporter.Write(CreateExportRequest(plan, source, output), 1);
    }

    // Preview transports bare composition JSON, so its existing ABI cannot
    // reject new paint fields by request version. Refuse older DLLs explicitly.
    internal static void EnsureNativeContract(Func<uint>? queryVersion = null) {
        uint version;
        try {
            version = (queryVersion ?? NativePreviewFrameInterop.GetNativeRenderContractVersion)();
        }
        catch (EntryPointNotFoundException error) {
            throw new NotSupportedException(
                "Container rendering requires Native render contract version 9 or later; the loaded renderer does not expose its contract version.", error);
        }
        if (version < 9) {
            throw new NotSupportedException(
                $"Container rendering requires Native render contract version 9 or later; the loaded renderer reports version {version}.");
        }
    }

    private static void ValidateSource(ContainerNativePlan plan, LoadedImage source) {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(source);
        if (source.Metadata.Orientation is not (null or 1)) {
            throw new ContainerLayoutException("source.orientation", "The container pixel-validation entry point currently requires an oriented source with orientation 1.");
        }
        if (source.PixelSize != plan.OutputContext.OrientedSourceSize) {
            throw new ContainerLayoutException("source.pixelSize", "The source does not match the captured output context.");
        }
    }
}
