using System.Text;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>Loads a published v8 design file for the existing no-window rendering commands.</summary>
public sealed class V8TemplateFileRenderService(
    TemplateDocumentSerializer serializer,
    TemplatePreviewService previews,
    ContainerNativeRenderer renderer) {
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly TemplateDocumentSerializer _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    private readonly TemplatePreviewService _previews = previews ?? throw new ArgumentNullException(nameof(previews));
    private readonly ContainerNativeRenderer _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));

    public TemplateSnapshot LoadSnapshot(string templatePath) {
        var path = Path.GetFullPath(templatePath);
        var directory = Path.GetDirectoryName(path)!;
        var capabilityPath = Path.Combine(directory, "capabilities.json");
        var definition = ReadDocument(path, _serializer.DeserializeDefinition);
        var capabilities = ReadDocument(capabilityPath, _serializer.DeserializeCapabilities);
        try {
            return _serializer.CreateSnapshot(definition, capabilities);
        } catch (JsonException exception) {
            throw new JsonException($"Template snapshot '{path}' with capabilities '{capabilityPath}' is invalid: {exception.Message}", exception);
        }
    }

    private static T ReadDocument<T>(string path, Func<string, T> deserialize) {
        try {
            return deserialize(File.ReadAllText(path, StrictUtf8));
        } catch (JsonException exception) {
            throw new JsonException($"Template document '{path}' is invalid: {exception.Message}", exception);
        } catch (DecoderFallbackException exception) {
            throw new JsonException($"Template document '{path}' is not valid UTF-8.", exception);
        } catch (FileNotFoundException) {
            throw;
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            throw new IOException($"Unable to read template file '{path}'.", exception);
        }
    }

    public ContainerNativePlan BuildPlan(string templatePath, LoadedImage source, double? outputPpi = null) {
        var snapshot = LoadSnapshot(templatePath);
        ContainerNativeRenderer.EnsureTemplateNativeContract();
        var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
        return _previews.BuildPlan(snapshot, source, new ContainerOutputContext(oriented, oriented, outputPpi));
    }

    public NativeRenderRequest CreateExportRequest(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output) =>
        _renderer.CreateExportRequest(plan, source, output);

    public void Export(ContainerNativePlan plan, LoadedImage source, NativeOutputImage output) {
        ContainerNativeRenderer.EnsureTemplateNativeContract();
        _renderer.Export(plan, source, output);
    }
}
