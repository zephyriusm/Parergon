using System.Text;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>Loads a published v8 design file for the existing no-window rendering commands.</summary>
public sealed class TemplateFileRenderService(
    TemplateDocumentSerializer serializer,
    TemplatePreviewService previews,
    ContainerNativeRenderer renderer)
{
    private readonly TemplateDocumentSerializer _serializer =
        serializer ?? throw new ArgumentNullException(nameof(serializer));

    private readonly TemplatePreviewService  _previews = previews ?? throw new ArgumentNullException(nameof(previews));
    private readonly ContainerNativeRenderer _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    public TemplateSnapshot LoadSnapshot(string templatePath)
    {
        var path       = Path.GetFullPath(templatePath);
        var definition = ReadDocument(path, text => _serializer.DeserializeDefinition(text, path));
        try
        {
            return TemplateDocumentSerializer.CreateSnapshotFromNormalized(definition);
        }
        catch (JsonException exception)
        {
            throw new JsonException($"Template snapshot '{path}' is invalid: {exception.Message}", exception);
        }
    }

    private static T ReadDocument<T>(string path, Func<string, T> deserialize)
    {
        try
        {
            return deserialize(TemplateFileIo.ReadStrictUtf8(path,
                $"Template document '{path}' is not valid UTF-8."));
        }
        catch (JsonException exception)
        {
            throw new JsonException($"Template document '{path}' is invalid: {exception.Message}", exception);
        }
        catch (FileNotFoundException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Unable to read template file '{path}'.", exception);
        }
    }

    public ContainerNativePlan BuildPlan(string templatePath, LoadedImage source, double? outputPpi = null,
        CliCropOptions? cropOptions = null)
    {
        var snapshot = LoadSnapshot(templatePath);
        ContainerNativeRenderer.EnsureNativeContract();
        var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
        var context  = ResolveOutputContext(oriented, outputPpi, cropOptions);
        return _previews.BuildPlan(snapshot, source, context);
    }

    private static ContainerOutputContext ResolveOutputContext(
        RasterImageSize oriented,
        double? outputPpi,
        CliCropOptions? cropOptions)
    {
        if (cropOptions is null || !cropOptions.HasEffect)
        {
            return new ContainerOutputContext(oriented, oriented, outputPpi);
        }

        NormalizedCropRect? alignedRegion = null;
        if (cropOptions.ExplicitRegion is { } explicitRect)
        {
            var aligned = explicitRect.ToPixelAlignedNormalized(oriented);
            if (!aligned.IsFullFrame)
            {
                alignedRegion = aligned;
            }
        }
        else if (cropOptions.AspectPreset is { } preset && preset != CropAspectPreset.Original)
        {
            var centered = PhotoCropGeometry.ComputeCenteredCrop(oriented, preset, cropOptions.Orientation)
                .ToPixelAlignedNormalized(oriented);
            if (!centered.IsFullFrame)
            {
                alignedRegion = centered;
            }
        }

        var croppedSize = alignedRegion is { } region
            ? region.ToPixelRect(oriented).Size
            : oriented;

        double? targetCanvasAspectRatio = null;
        if (cropOptions.PadCanvasToCrop)
        {
            targetCanvasAspectRatio = cropOptions.ExplicitRegion is not null
                ? (double)croppedSize.Width / croppedSize.Height
                : PhotoCropGeometry.ResolveEffectiveAspectRatio(
                    oriented,
                    cropOptions.AspectPreset ?? CropAspectPreset.Original,
                    cropOptions.Orientation);
        }

        return new ContainerOutputContext(oriented, croppedSize, outputPpi, alignedRegion, targetCanvasAspectRatio);
    }

    public NativeRenderRequest CreateExportRequest(ContainerNativePlan plan, LoadedImage source,
        NativeOutputImage output) =>
        _renderer.CreateExportRequest(plan, source, output);

    public void Export(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output)
    {
        ContainerNativeRenderer.EnsureNativeContract();
        _renderer.Export(plan, source, output);
    }
}
