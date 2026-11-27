using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates;

public sealed record GeneratedTemplatePreview(
    string TemplateId,
    string PreviewPath,
    int Width,
    int Height,
    bool Reused);

public sealed record TemplatePreviewGenerationResult(
    string TemplatesDirectory,
    IReadOnlyList<GeneratedTemplatePreview> Previews);

/// <summary>
/// Generates or repairs self-contained <c>preview.png</c> assets inside each bundled template directory
/// using the shared sample registry.
/// </summary>
public sealed class TemplatePreviewGenerationService
{
    public const int PreviewLongEdge = 768;

    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    private readonly TemplateDocumentSerializer _documents;
    private readonly TemplatePreviewService     _previews;
    private readonly ContainerNativeRenderer    _renderer;

    public TemplatePreviewGenerationService(TemplateDocumentSerializer documents,
        TemplatePreviewService previews, ContainerNativeRenderer renderer)
    {
        _documents = documents ?? throw new ArgumentNullException(nameof(documents));
        _previews  = previews ?? throw new ArgumentNullException(nameof(previews));
        _renderer  = renderer ?? throw new ArgumentNullException(nameof(renderer));
    }

    public TemplatePreviewGenerationResult Generate(TemplatePreviewGenerationCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.SamplesPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TemplatesDirectory);

        var samplesPath        = Path.GetFullPath(command.SamplesPath);
        var samplesDirectory   = Path.GetDirectoryName(samplesPath)
                                 ?? throw new ArgumentException("A valid samples manifest path is required.", nameof(command));
        var samplesManifest    = Path.GetFileName(samplesPath);
        var templatesDirectory = Path.GetFullPath(command.TemplatesDirectory);
        if (!File.Exists(samplesPath))
        {
            throw new ArgumentException($"The samples manifest was not found: '{samplesPath}'.", nameof(command));
        }

        if (!Directory.Exists(templatesDirectory))
        {
            throw new ArgumentException($"The templates directory was not found: '{templatesDirectory}'.", nameof(command));
        }

        var sampleRegistry = new SamplePhotoRegistry(new SamplePhotoRegistryOptions
        {
            DirectoryPath    = samplesDirectory,
            ManifestFileName = samplesManifest,
        });
        if (sampleRegistry.Warnings.Count > 0 || sampleRegistry.DefaultSample is null)
        {
            var reason = sampleRegistry.Warnings.Count > 0
                ? string.Join("; ", sampleRegistry.Warnings)
                : "No default sample is available.";
            throw new ArgumentException($"The sample registry '{samplesPath}' is invalid: {reason}", nameof(command));
        }

        var presets = ReadBundledPresets(templatesDirectory);
        if (presets.Length == 0)
        {
            throw new ArgumentException("The templates directory contains no bundled template.json files.", nameof(command));
        }

        var loadedSamples = new Dictionary<string, LoadedImage>(StringComparer.Ordinal);
        var results       = new List<GeneratedTemplatePreview>(presets.Length);
        foreach (var preset in presets)
        {
            var sample = ResolveSample(sampleRegistry, preset);
            var target = Path.Combine(preset.DirectoryPath, LibraryThumbnailService.BundledPreviewFileName);
            EnsureNotReparsePoint(target);

            if (!command.Force && TryReadExistingPreview(target) is { } existing)
            {
                results.Add(new GeneratedTemplatePreview(preset.TemplateId, target, existing.Width, existing.Height,
                    Reused: true));
                continue;
            }

            if (!loadedSamples.TryGetValue(sample.FilePath, out var source))
            {
                source = TemplatePreviewSourceLoader.OpenSample(sample);
                loadedSamples.Add(sample.FilePath, source);
            }

            var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
            var plan = _previews.BuildPlan(preset.Snapshot, source,
                new ContainerOutputContext(oriented,
                    new RasterImageSize(sample.Registration.LayoutWidth, sample.Registration.LayoutHeight)));
            using var bitmap = _renderer.RenderPreview(plan, source, PreviewLongEdge);
            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            WriteIfChanged(target, stream.ToArray());
            results.Add(new GeneratedTemplatePreview(preset.TemplateId, target, bitmap.PixelSize.Width,
                bitmap.PixelSize.Height, Reused: false));
        }

        return new TemplatePreviewGenerationResult(templatesDirectory, results);
    }

    private static TemplatePreviewSample ResolveSample(SamplePhotoRegistry registry, BundledPreset preset)
    {
        if (string.IsNullOrWhiteSpace(preset.PreviewSample))
        {
            return registry.DefaultSample!;
        }

        return registry.TryGetSample(preset.PreviewSample)
               ?? throw new ArgumentException(
                   $"Template '{preset.TemplateId}' references unknown preview sample '{preset.PreviewSample}'.");
    }

    private BundledPreset[] ReadBundledPresets(string directory)
    {
        var presets    = new List<BundledPreset>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var encoding   = new UTF8Encoding(false, true);
        foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            EnsureNotReparsePoint(child);
            var definitionPath = Path.Combine(child, "template.json");
            if (!File.Exists(definitionPath))
            {
                continue;
            }

            EnsureNotReparsePoint(definitionPath);
            var file = _documents.DeserializeTemplateFile(File.ReadAllText(definitionPath, encoding), definitionPath);
            var header = file.Header ??
                         throw new ArgumentException(
                             $"Bundled template '{definitionPath}' needs id and name at the top of template.json.");
            var id = header.Id;
            if (string.IsNullOrWhiteSpace(id) || !id.StartsWith("builtin.", StringComparison.Ordinal) ||
                !identities.Add(id))
            {
                throw new ArgumentException($"A bundled template must have a distinct builtin. identity ('{id}').");
            }

            var snapshot = _documents.CreateSnapshot(file.Definition);
            presets.Add(new BundledPreset(id, header.PreviewSample, snapshot, child));
        }

        return presets.ToArray();
    }

    private static void EnsureNotReparsePoint(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new ArgumentException($"Preview asset path cannot be a symbolic link or junction: '{path}'.");
            }
        }
    }

    private static (int Width, int Height)? TryReadExistingPreview(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < PngSignature.Length || !bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var bitmap = new Bitmap(stream);
            return bitmap.PixelSize.Width > 0 && bitmap.PixelSize.Height > 0
                ? (bitmap.PixelSize.Width, bitmap.PixelSize.Height)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidOperationException
                                              or NotSupportedException or FormatException or ExternalException)
        {
            return null;
        }
    }

    private static void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
        {
            return;
        }

        var temporaryPath = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed record BundledPreset(
        string TemplateId,
        string? PreviewSample,
        TemplateSnapshot Snapshot,
        string DirectoryPath);
}
