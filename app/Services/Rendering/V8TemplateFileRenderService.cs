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

    public static bool IsV8(string templatePath) {
        try {
            // This probe chooses a loader; the chosen loader owns format/read diagnostics.
            // A valid v8 candidate is read again with strict UTF-8 in LoadSnapshot.
            using var document = JsonDocument.Parse(File.ReadAllText(templatePath));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("formatVersion", out var version)
                && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out var value)
                && value == TemplateDocumentSerializer.DefinitionFormatVersion;
        } catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    public TemplateSnapshot LoadSnapshot(string templatePath) {
        var path = Path.GetFullPath(templatePath);
        var directory = Path.GetDirectoryName(path)!;
        var definition = _serializer.DeserializeDefinition(File.ReadAllText(path, StrictUtf8));
        var capabilities = _serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json"), StrictUtf8));
        return _serializer.CreateSnapshot(definition, capabilities);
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
