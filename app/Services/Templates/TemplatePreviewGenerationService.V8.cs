using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates;

public sealed partial class TemplatePreviewGenerationService {
    private const string V8ManifestName = "library-previews.json";

    private static bool UsesV8Templates(string directory) {
        foreach (var child in Directory.EnumerateDirectories(Path.GetFullPath(directory))) {
            if (File.Exists(Path.Combine(child, "entry.json"))) return true;
            var definition = Path.Combine(child, "template.json");
            if (!File.Exists(definition)) continue;
            try {
                using var document = JsonDocument.Parse(File.ReadAllBytes(definition));
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("formatVersion", out var version)
                    && version.ValueKind == JsonValueKind.Number
                    && version.TryGetInt32(out var number) && number == 8) return true;
            } catch (JsonException) {
                // The legacy loader retains its established diagnostics for old fixtures.
            }
        }
        return false;
    }

    private TemplatePreviewGenerationResult GenerateV8(TemplatePreviewGenerationCommand command) {
        if (_documents is null || _v8Previews is null || _v8Renderer is null) {
            throw new InvalidOperationException("V8 preview generation requires the document serializer and container render services.");
        }
        var templatesDirectory = Path.GetFullPath(command.TemplatesDirectory);
        var outputDirectory = Path.GetFullPath(command.OutputDirectory);
        var manifestPath = Path.Combine(outputDirectory, V8ManifestName);
        var configurationPath = command.SourceMapPath is null ? null : Path.GetFullPath(command.SourceMapPath);
        var configurationHash = configurationPath is null ? null : SHA256.HashData(File.ReadAllBytes(configurationPath));
        var presets = ReadV8Presets(templatesDirectory);
        if (presets.Length == 0) throw new ArgumentException("The templates directory contains no v8 template.json files.");
        var ids = presets.Select(preset => preset.ThumbnailId).ToHashSet(StringComparer.Ordinal);
        if (ids.Count != presets.Length) throw new ArgumentException("Bundled templates must have distinct thumbnail IDs for preview generation.");
        var sourceConfiguration = TemplatePreviewSourceMap.Read(command.SourceMapPath, ids);
        var defaultSource = command.SourcePath is { } sourcePath
            ? new TemplatePreviewSourceMap.Selection(Path.GetFullPath(sourcePath), command.SourceManifestPath is { } sourceManifest
                ? Path.GetFullPath(sourceManifest) : null)
            : sourceConfiguration.DefaultImage
                ?? throw new ArgumentException("A registered preview sample or an explicit --source is required.");
        if (command.SourceManifestPath is not null && command.SourcePath is null) {
            throw new ArgumentException("A source manifest requires an explicit source image.");
        }
        var sourceChoices = sourceConfiguration.Images.Append(defaultSource).Distinct()
            .ToDictionary(choice => (File: choice.FilePath, Manifest: choice.ManifestPath, choice.SampleId));
        var selections = presets.ToDictionary(preset => preset.ThumbnailId,
            preset => sourceConfiguration.Templates.GetValueOrDefault(preset.ThumbnailId) ?? defaultSource, StringComparer.Ordinal);
        var configured = ReadExistingPreviews(sourceConfiguration.Document,
            configurationPath is null ? outputDirectory : Path.GetDirectoryName(configurationPath)!);
        var output = ReadExistingPreviews(ReadExistingDocument(manifestPath), outputDirectory);
        var existing = presets.ToDictionary(preset => preset.ThumbnailId, preset =>
            configured.GetValueOrDefault(preset.ThumbnailId) ?? output.GetValueOrDefault(preset.ThumbnailId)
                ?? new ExistingPreview(preset.File, 0, 0, null, null, outputDirectory), StringComparer.Ordinal);
        var outputNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { V8ManifestName };
        foreach (var definition in existing.Values) {
            ResolveV8AssetPath(outputDirectory, definition.File);
            AddOutputName(outputNames, definition.File.Replace('\\', '/'));
        }
        var inputPaths = sourceChoices.Values.SelectMany(choice => new[] { choice.FilePath, choice.ManifestPath })
            .Where(path => path is not null).Cast<string>().ToList();
        inputPaths.AddRange(presets.SelectMany(preset => new[] { preset.DefinitionPath, preset.EntryPath, preset.CapabilityPath }));
        var updatesConfiguration = configurationPath is not null && PathsEqual(configurationPath, manifestPath);
        if (configurationPath is not null && !updatesConfiguration) inputPaths.Add(configurationPath);
        ValidateOutputPaths(outputNames, inputPaths, outputDirectory);

        var reusableSamples = new Dictionary<string, NormalizedSample>(StringComparer.Ordinal);
        if (!command.Force) {
            foreach (var (id, definition) in existing) {
                var sample = TryReadSample(definition)
                    ?? (output.TryGetValue(id, out var outputDefinition) ? TryReadSample(outputDefinition) : null);
                if (sample is not null) reusableSamples.Add(id, sample);
            }
        }
        var normalized = new Dictionary<(string File, string? Manifest, string? SampleId), NormalizedSample>();
        foreach (var (id, sample) in reusableSamples) {
            var choice = selections[id];
            normalized.TryAdd((choice.FilePath, choice.ManifestPath, choice.SampleId), sample);
        }
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var selection in selections.Values.Distinct()) {
            var key = (selection.FilePath, selection.ManifestPath, selection.SampleId);
            if (normalized.ContainsKey(key)) continue;
            if (selection.PreparedSample is { } sample) {
                TemplatePreviewSourceLoader.OpenSample(sample);
                var bytes = File.ReadAllBytes(sample.FilePath);
                normalized.Add(key, new(sample.Registration with {
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                }, bytes));
            } else {
                var source = TemplatePreviewSourceLoader.Open(selection.FilePath, selection.ManifestPath, _images).Source;
                normalized.Add(key, Normalize(source));
                warnings.UnionWith(source.Metadata.Warnings);
            }
        }
        var samples = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in normalized.Values.Concat(reusableSamples.Values)) {
            ValidateAssetName(sample.Registration.File);
            if (samples.TryGetValue(sample.Registration.File, out var prior)) {
                if (!prior.AsSpan().SequenceEqual(sample.Png)) throw new ArgumentException("A sample filename refers to different images.");
                continue;
            }
            AddOutputName(outputNames, sample.Registration.File);
            ResolveV8AssetPath(outputDirectory, sample.Registration.File);
            samples.Add(sample.Registration.File, sample.Png);
        }
        var preparedPaths = sourceChoices.Values.Where(choice => choice.PreparedSample is not null)
            .Select(choice => choice.FilePath).ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        ValidateOutputPaths(outputNames, inputPaths.Where(path => !preparedPaths.Contains(path)), outputDirectory);

        // The complete batch is captured before any destination asset changes.
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "Parergon.V8PreviewInputs", Guid.NewGuid().ToString("N"));
        var entries = new List<GeneratedTemplatePreview>();
        var images = new List<(string File, byte[] Png)>();
        var loadedSamples = new Dictionary<string, LoadedImage>(StringComparer.Ordinal);
        foreach (var preset in presets) {
            var selection = selections[preset.ThumbnailId];
            var sample = reusableSamples.GetValueOrDefault(preset.ThumbnailId)
                ?? normalized[(selection.FilePath, selection.ManifestPath, selection.SampleId)];
            var registration = sample.Registration;
            var sourceSample = new TemplatePreviewSample(Path.Combine(temporaryDirectory, registration.File), registration);
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"v8-preview-v1|{preset.Snapshot.ContentHash}|{sourceSample.Identity}|{PreviewLongEdge}")));
            var definition = existing[preset.ThumbnailId];
            var reused = command.Force ? null : TryReadPreview(definition, outputDirectory);
            int width;
            int height;
            byte[] png;
            if (reused is not null) {
                (png, width, height) = (reused.Png, reused.Width, reused.Height);
            } else {
                if (!loadedSamples.TryGetValue(sourceSample.Identity, out var source)) {
                    Directory.CreateDirectory(temporaryDirectory);
                    WriteIfChanged(sourceSample.FilePath, sample.Png);
                    source = TemplatePreviewSourceLoader.OpenSample(sourceSample);
                    loadedSamples.Add(sourceSample.Identity, source);
                }
                var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
                var plan = _v8Previews.BuildPlan(preset.Snapshot, source, new ContainerOutputContext(oriented,
                    new RasterImageSize(registration.LayoutWidth, registration.LayoutHeight)));
                using var bitmap = _v8Renderer.RenderPreview(plan, source, PreviewLongEdge);
                using var stream = new MemoryStream();
                bitmap.Save(stream, PngBitmapEncoderOptions.Default);
                png = stream.ToArray();
                (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            }
            images.Add((definition.File, png));
            entries.Add(new(preset.ThumbnailId, definition.File, key, width, height) {
                Sample = registration, SampleId = selection.SampleId,
            });
        }
        var preparedSamples = sourceChoices.Values.Where(choice => choice.PreparedSample is not null)
            .ToDictionary(choice => choice.SampleId!, choice => choice.PreparedSample!.Registration, StringComparer.Ordinal);
        var manifest = SerializeManifest(entries, sourceConfiguration.Document, preparedSamples);
        if (configurationHash is not null
            && !configurationHash.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(configurationPath!)))) {
            throw new InvalidOperationException("The preview configuration changed during generation; no preview batch was committed.");
        }
        Directory.CreateDirectory(outputDirectory);
        foreach (var (file, bytes) in samples.Select(sample => (File: sample.Key, Png: sample.Value)).Concat(images)) {
            var destination = ResolveV8AssetPath(outputDirectory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            WriteIfChanged(destination, bytes);
        }
        WriteIfChanged(manifestPath, Encoding.UTF8.GetBytes(manifest));
        return new(manifestPath, entries, warnings.ToArray());
    }

    private V8PreviewPreset[] ReadV8Presets(string directory) {
        var documents = _documents ?? throw new InvalidOperationException("The v8 document serializer is required.");
        var templates = new List<V8PreviewPreset>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var encoding = new UTF8Encoding(false, true);
        foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal)) {
            var definitionPath = Path.Combine(child, "template.json");
            if (!File.Exists(definitionPath)) continue;
            var entryPath = Path.Combine(child, "entry.json");
            var capabilityPath = Path.Combine(child, "capabilities.json");
            if (!File.Exists(entryPath) || !File.Exists(capabilityPath)) {
                throw new ArgumentException("Every v8 template requires entry.json and capabilities.json; legacy and v8 definitions cannot be mixed.");
            }
            using var entry = JsonDocument.Parse(File.ReadAllText(entryPath, encoding));
            var id = TemplateJsonGuard.Required(entry.RootElement, "templateId").GetString();
            var thumbnail = TemplateJsonGuard.Required(entry.RootElement, "thumbnailId").GetString();
            if (string.IsNullOrWhiteSpace(id) || !id.StartsWith("builtin.", StringComparison.Ordinal) || !identities.Add(id)) {
                throw new ArgumentException("A bundled template must have a distinct builtin. identity.");
            }
            if (string.IsNullOrWhiteSpace(thumbnail)) throw new ArgumentException("A bundled thumbnail ID is required.");
            var snapshot = documents.CreateSnapshot(documents.DeserializeDefinition(File.ReadAllText(definitionPath, encoding)),
                documents.DeserializeCapabilities(File.ReadAllText(capabilityPath, encoding)));
            templates.Add(new(id, thumbnail, snapshot, "v8/" + Path.GetFileName(child) + ".png", definitionPath, entryPath, capabilityPath));
        }
        return templates.ToArray();
    }

    private static string ResolveV8AssetPath(string directory, string file) {
        var relative = file.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':')
            || relative.Split('/').Any(part => part is "" or "." or "..")
            || !relative.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("A generated library preview must name a contained PNG asset.");
        }
        var path = Path.GetFullPath(relative, directory);
        for (DirectoryInfo? parent = new(Path.GetDirectoryName(path)!); parent is not null; parent = parent.Parent) {
            if (PathsEqual(parent.FullName, directory)) break;
            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0) {
                throw new ArgumentException("A generated library preview must not traverse a linked asset directory.");
            }
        }
        return path;
    }

    private sealed record V8PreviewPreset(string TemplateId, string ThumbnailId, TemplateSnapshot Snapshot,
        string File, string DefinitionPath, string EntryPath, string CapabilityPath);
}
