using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.TemplateContractTests;

internal static class V8PipelineTestFixtures
{
    public static TemplateSnapshot Snapshot(DesignTextContent? content = null, bool symbols = true)
    {
        var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var bar      = snapshot.Definition.InfoBars[0];
        var root     = (ContainerNode)bar.Root;
        var slot     = root.Children[0];
        var text     = (TextNode)slot.Node;
        var definition = snapshot.Definition with
        {
            Formatting = snapshot.Definition.Formatting with { CameraModelSymbols = symbols },
            RootTextStyle = snapshot.Definition.RootTextStyle with
            {
                Font = snapshot.Definition.RootTextStyle.Font! with
                {
                    FallbackFamilyIds =
                    StyleValue<ImmutableArray<string>>.Explicit(["source-han-sans-sc", "noto-sans-math"]),
                },
            },
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = [slot with { Node = text with { Content = content ?? text.Content } }]
                    }
                }
            ],
        };
        return new TemplateDocumentSerializer().CreateSnapshot(definition);
    }

    public static ContainerNativePlan Plan(IServiceProvider services, LoadedImage source, TemplateSnapshot snapshot)
    {
        var size = PreviewImageGeometry.GetOrientedPixelSize(source);
        return services.GetRequiredService<TemplatePreviewService>()
            .BuildPlan(snapshot, source, new ContainerOutputContext(size, size, 300));
    }

    public static ContainerNativePlan Plan(IServiceProvider services, LoadedImage source, string name) =>
        services.GetRequiredService<TemplateFileRenderService>().BuildPlan(
            Path.Combine(AppContext.BaseDirectory, "templates", name, "template.json"), source, 300);

    public static ManagedNativePreviewProxy Proxy(LoadedImage source)
    {
        var bytes = Encoding.UTF8.GetBytes(source.SourcePath);
        var pin   = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var request = new NativePreviewProxyRequestRaw
            {
                SourceImageFormat =
                    source.Format == ImageFileFormat.Png
                        ? NativePreviewSourceImageFormat.Png
                        : NativePreviewSourceImageFormat.Jpeg,
                Orientation        = NativeImageOrientationMapper.Map(source.Metadata.Orientation),
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge     = (uint)Math.Max(source.PixelSize.Width, source.PixelSize.Height),
                SourcePathUtf8     = pin.AddrOfPinnedObject(),
                SourcePathSize     = (ulong)bytes.Length,
            };
            return ManagedNativePreviewProxyFactory.CreatePreviewProxy(in request);
        }
        finally
        {
            pin.Free();
        }
    }

    public static (WriteableBitmap Bitmap, NativePreviewLayerStatisticsRaw Layers) Render(
        IServiceProvider services, ContainerNativePlan plan, ManagedNativePreviewProxy proxy, bool layers)
    {
        var bytes = services.GetRequiredService<NativeRenderContractSerializer>()
            .SerializeCompositionUtf8(plan.Composition);
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using var frame = proxy.CreateFrame(pin.AddrOfPinnedObject(), (ulong)bytes.Length, layers, out var stats);
            return (NativePreviewFrameBitmapBridge.Create(frame), stats);
        }
        finally
        {
            pin.Free();
        }
    }

    public static (WriteableBitmap Bitmap, NativePreviewDiagnosticsV2Raw Diagnostics) RenderDiagnostic(
        IServiceProvider services, ContainerNativePlan plan, ManagedNativePreviewProxy proxy, bool layers)
    {
        var bytes = services.GetRequiredService<NativeRenderContractSerializer>()
            .SerializeCompositionUtf8(plan.Composition);
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            using var frame = proxy.CreateDiagnosticFrame(pin.AddrOfPinnedObject(), (ulong)bytes.Length, layers,
                out var diagnostics);
            using var copy = PreviewTimingOperation.MeasureCurrent("bitmap_copy");
            return (NativePreviewFrameBitmapBridge.Create(frame), diagnostics);
        }
        finally
        {
            pin.Free();
        }
    }
}
