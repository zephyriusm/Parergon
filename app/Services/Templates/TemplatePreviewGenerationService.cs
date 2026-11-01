using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates;

public sealed record GeneratedTemplatePreview(string Id, string File, string ThumbnailKey, int Width, int Height) {
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TemplatePreviewSampleRegistration? Sample { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SampleId { get; init; }
}

public sealed record TemplatePreviewGenerationResult(
    string ManifestPath,
    IReadOnlyList<GeneratedTemplatePreview> Previews,
    IReadOnlyList<string> Warnings);

/// <summary>Offline generation only; the template browser never decodes the full master photo.</summary>
public sealed partial class TemplatePreviewGenerationService {
    public const int PreviewLongEdge = 768;
    private readonly ImageService _images;
    private readonly TemplateLoader _templates;
    private readonly TemplateThumbnailRequestFactory _requests;
    private readonly NativePreviewBitmapRenderer _renderer;
    private readonly TemplateDocumentSerializer? _documents;
    private readonly TemplatePreviewService? _v8Previews;
    private readonly ContainerNativeRenderer? _v8Renderer;

    public TemplatePreviewGenerationService(
        ImageService images,
        TemplateLoader templates,
        TemplateThumbnailRequestFactory requests,
        NativePreviewBitmapRenderer renderer,
        TemplateDocumentSerializer? documents = null,
        TemplatePreviewService? v8Previews = null,
        ContainerNativeRenderer? v8Renderer = null) {
        _images = images;
        _templates = templates;
        _requests = requests;
        _renderer = renderer;
        _documents = documents;
        _v8Previews = v8Previews;
        _v8Renderer = v8Renderer;
    }

    public TemplatePreviewGenerationResult Generate(TemplatePreviewGenerationCommand command) {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TemplatesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.OutputDirectory);
        if (UsesV8Templates(command.TemplatesDirectory)) return GenerateV8(command);
        var sourcePath = command.SourcePath is null ? null : Path.GetFullPath(command.SourcePath);
        var templatesDirectory = Path.GetFullPath(command.TemplatesDirectory);
        var outputDirectory = Path.GetFullPath(command.OutputDirectory);
        var manifestPath = Path.Combine(outputDirectory, "template-previews.json");
        var sourceManifestPath = command.SourceManifestPath is null ? null : Path.GetFullPath(command.SourceManifestPath);

        // Validate the complete batch before replacing any generated assets.
        var presets = Directory.EnumerateDirectories(templatesDirectory)
            .Order(StringComparer.Ordinal)
            .Select(directory => Path.Combine(directory, "template.json"))
            .Where(File.Exists)
            .Select(path => (Preset: _templates.LoadWithCapabilities(path),
                File: Path.GetFileName(Path.GetDirectoryName(path)) + ".png"))
            .ToArray();
        if (presets.Length == 0) {
            throw new ArgumentException("The templates directory contains no template.json files.");
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var outputNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "template-previews.json" };
        foreach (var (preset, file) in presets) {
            if (!ids.Add(preset.Template.Id)) {
                throw new ArgumentException($"Duplicate template id '{preset.Template.Id}'.");
            }
            AddOutputName(outputNames, file);
        }
        var sourceConfiguration = TemplatePreviewSourceMap.Read(command.SourceMapPath, ids);
        var sourceMap = sourceConfiguration.Templates;
        if (sourceManifestPath is not null && sourcePath is null) {
            throw new ArgumentException("A source manifest requires an explicit source image.");
        }
        var defaultSource = sourcePath is not null
            ? new TemplatePreviewSourceMap.Selection(sourcePath, sourceManifestPath)
            : sourceConfiguration.DefaultImage
                ?? throw new ArgumentException("A preview configuration with defaultImage or an explicit --source is required.");
        var inputPaths = new List<string>();
        foreach (var selection in sourceConfiguration.Images.Append(defaultSource)) {
            inputPaths.Add(selection.FilePath);
            if (selection.ManifestPath is { } selectedManifest) {
                inputPaths.Add(selectedManifest);
            }
        }
        var configurationPath = command.SourceMapPath is null ? null : Path.GetFullPath(command.SourceMapPath);
        var updatesConfiguration = configurationPath is not null && PathsEqual(configurationPath, manifestPath)
            && sourceConfiguration.Document?.GetProperty("version").GetInt32() >= 3;
        if (configurationPath is not null && !updatesConfiguration) {
            inputPaths.Add(configurationPath);
        }
        var configurationHash = updatesConfiguration ? SHA256.HashData(File.ReadAllBytes(configurationPath!)) : null;
        ValidateOutputPaths(outputNames, inputPaths, outputDirectory);

        var defaultSelection = (File: defaultSource.FilePath, Manifest: defaultSource.ManifestPath, defaultSource.SampleId);
        var sourceChoices = sourceConfiguration.Images.Append(defaultSource)
            .Distinct().ToDictionary(choice => (File: choice.FilePath, Manifest: choice.ManifestPath, choice.SampleId));
        var selections = presets.ToDictionary(item => item.Preset.Template.Id,
            item => sourceMap.TryGetValue(item.Preset.Template.Id, out var selected)
                ? (File: selected.FilePath, Manifest: selected.ManifestPath, selected.SampleId)
                : defaultSelection, StringComparer.Ordinal);
        var configured = ReadExistingPreviews(sourceConfiguration.Document,
            configurationPath is null ? outputDirectory : Path.GetDirectoryName(configurationPath)!);
        var output = ReadExistingPreviews(ReadExistingDocument(manifestPath), outputDirectory);
        var existing = presets.ToDictionary(item => item.Preset.Template.Id, item => {
            var id = item.Preset.Template.Id;
            var definition = configured.GetValueOrDefault(id) ?? output.GetValueOrDefault(id)
                ?? new ExistingPreview(item.File, 0, 0, null, null, outputDirectory);
            ValidateAssetName(definition.File);
            return definition;
        }, StringComparer.Ordinal);

        outputNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "template-previews.json" };
        foreach (var definition in existing.Values) {
            AddOutputName(outputNames, definition.File);
        }
        var reusableSamples = new Dictionary<string, NormalizedSample>(StringComparer.Ordinal);
        if (!command.Force) {
            foreach (var (id, definition) in existing) {
                var sample = TryReadSample(definition);
                if (sample is null && output.TryGetValue(id, out var outputDefinition)) {
                    sample = TryReadSample(outputDefinition);
                }
                if (sample is not null) {
                    reusableSamples.Add(id, sample);
                }
            }
        }
        var normalized = new Dictionary<(string File, string? Manifest, string? SampleId), NormalizedSample>();
        foreach (var (id, sample) in reusableSamples) {
            normalized.TryAdd(selections[id], sample);
        }
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var selection in selections.Values.Distinct()) {
            if (!normalized.ContainsKey(selection)) {
                if (sourceChoices[selection].PreparedSample is { } preparedSample) {
                    TemplatePreviewSourceLoader.OpenSample(preparedSample);
                    var bytes = File.ReadAllBytes(preparedSample.FilePath);
                    normalized.Add(selection, new NormalizedSample(preparedSample.Registration with {
                        Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    }, bytes));
                }
                else {
                    var source = TemplatePreviewSourceLoader.Open(selection.File, selection.Manifest, _images).Source;
                    normalized.Add(selection, Normalize(source));
                    warnings.UnionWith(source.Metadata.Warnings);
                }
            }
        }

        var samples = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in normalized.Values.Concat(reusableSamples.Values)) {
            if (samples.TryGetValue(sample.Registration.File, out var other)) {
                if (!other.AsSpan().SequenceEqual(sample.Png)) {
                    throw new ArgumentException($"Sample filename '{sample.Registration.File}' refers to different images.");
                }
            }
            else {
                ValidateAssetName(sample.Registration.File);
                samples.Add(sample.Registration.File, sample.Png);
                AddOutputName(outputNames, sample.Registration.File);
            }
        }
        var preparedInputPaths = sourceChoices.Values.Where(choice => choice.PreparedSample is not null)
            .Select(choice => choice.FilePath).ToHashSet(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        // Preview outputs were checked against every input before sample files
        // were added. A prepared sample itself is copied without changing bytes.
        ValidateOutputPaths(outputNames, inputPaths.Where(path => !preparedInputPaths.Contains(path)), outputDirectory);

        // Reused samples and newly normalized samples follow the same rendering path.
        string? temporaryDirectory = null;
        var entries = new List<GeneratedTemplatePreview>();
        var images = new List<(string File, byte[] Png)>();
        foreach (var (preset, _) in presets) {
            var id = preset.Template.Id;
            var definition = existing[id];
            var normalizedSample = reusableSamples.GetValueOrDefault(id) ?? normalized[selections[id]];
            var registration = normalizedSample.Registration;
            var sample = new TemplatePreviewSample(string.Empty, registration);
            var request = TemplateThumbnailRequestFactory.AttachSample(
                _requests.CreateForPreset(preset, useRegisteredSample: false), sample);
            var reused = command.Force ? null : TryReadPreview(definition, outputDirectory);
            if (reused is { } preview) {
                images.Add((definition.File, preview.Png));
                entries.Add(new GeneratedTemplatePreview(id, definition.File, request.Key,
                    preview.Width, preview.Height) { Sample = registration, SampleId = sourceChoices[selections[id]].SampleId });
                continue;
            }
            if (temporaryDirectory is null) {
                temporaryDirectory = Path.Combine(Path.GetTempPath(), "Parergon.PreviewInputs", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temporaryDirectory);
                foreach (var (file, samplePng) in samples) {
                    File.WriteAllBytes(Path.Combine(temporaryDirectory, file), samplePng);
                }
            }
            sample = sample with { FilePath = Path.Combine(temporaryDirectory, registration.File) };
            var sampleImage = TemplatePreviewSourceLoader.OpenSample(sample);
            using var rendered = _renderer.Render(request.Template, sampleImage, request.FormattingOptions);
            using var bitmap = Resize(rendered);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            images.Add((definition.File, png.ToArray()));
            entries.Add(new GeneratedTemplatePreview(id, definition.File, request.Key,
                bitmap.PixelSize.Width, bitmap.PixelSize.Height) { Sample = registration, SampleId = sourceChoices[selections[id]].SampleId });
        }

        var preparedSamples = sourceChoices.Values.Where(choice => choice.PreparedSample is not null)
            .ToDictionary(choice => choice.SampleId!, choice => choice.PreparedSample!.Registration, StringComparer.Ordinal);
        var manifestJson = SerializeManifest(entries, sourceConfiguration.Document, preparedSamples);

        if (configurationHash is not null
            && !configurationHash.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(configurationPath!)))) {
            throw new InvalidOperationException("The preview configuration changed during generation; generate again to preserve the edits.");
        }

        // Finish rendering and serializing the whole batch before replacing existing previews.
        Directory.CreateDirectory(outputDirectory);
        foreach (var (file, png) in samples) {
            WriteIfChanged(Path.Combine(outputDirectory, file), png);
        }
        foreach (var (file, png) in images) {
            WriteIfChanged(Path.Combine(outputDirectory, file), png);
        }
        // Commit the registry last so a failed generation is never advertised as complete.
        WriteIfChanged(manifestPath, Encoding.UTF8.GetBytes(manifestJson));
        return new TemplatePreviewGenerationResult(manifestPath, entries, warnings.ToArray());
    }

    private static JsonElement? ReadExistingDocument(string path) {
        try {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
            return null;
        }
    }

    private static Dictionary<string, ExistingPreview> ReadExistingPreviews(JsonElement? document, string directory) {
        var result = new Dictionary<string, ExistingPreview>(StringComparer.Ordinal);
        if (document is not { ValueKind: JsonValueKind.Object } root
            || !root.TryGetProperty("previews", out var previews) || previews.ValueKind != JsonValueKind.Array) {
            return result;
        }
        foreach (var preview in previews.EnumerateArray()) {
            if (preview.ValueKind != JsonValueKind.Object
                || !preview.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(id.GetString())
                || !preview.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(file.GetString())) {
                continue;
            }
            var width = 0;
            var height = 0;
            if (preview.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Array
                && size.GetArrayLength() == 2) {
                if (size[0].ValueKind == JsonValueKind.Number && size[1].ValueKind == JsonValueKind.Number) {
                    size[0].TryGetInt32(out width);
                    size[1].TryGetInt32(out height);
                }
            }
            else if (preview.TryGetProperty("width", out var widthElement) && widthElement.ValueKind == JsonValueKind.Number
                && preview.TryGetProperty("height", out var heightElement) && heightElement.ValueKind == JsonValueKind.Number) {
                widthElement.TryGetInt32(out width);
                heightElement.TryGetInt32(out height);
            }
            JsonElement registration = default;
            if (preview.TryGetProperty("sampleId", out var sampleId) && sampleId.ValueKind == JsonValueKind.String
                && sampleId.GetString() is { } sampleName && root.TryGetProperty("samples", out var samples)
                && samples.ValueKind == JsonValueKind.Object) {
                samples.TryGetProperty(sampleName, out registration);
            }
            else {
                preview.TryGetProperty("sample", out registration);
            }
            TemplatePreviewSampleRegistration? sample = null;
            if (registration.ValueKind == JsonValueKind.Object) {
                try {
                    sample = registration.Deserialize<TemplatePreviewSampleRegistration>(new JsonSerializerOptions {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    });
                }
                catch (JsonException) {
                    // Invalid sample registrations are repaired from the original photograph.
                }
            }
            if (!result.TryAdd(id.GetString()!, new ExistingPreview(file.GetString()!, width, height,
                sampleId.ValueKind == JsonValueKind.String ? sampleId.GetString() : null, sample, directory))) {
                throw new ArgumentException($"Duplicate preview id '{id.GetString()}'.");
            }
        }
        return result;
    }

    private static NormalizedSample? TryReadSample(ExistingPreview preview) {
        if (preview.Sample is not { } registration) {
            return null;
        }
        try {
            ValidateAssetName(registration.File);
            var path = Path.Combine(preview.Directory, registration.File);
            TemplatePreviewSourceLoader.OpenSample(new TemplatePreviewSample(path, registration));
            var bytes = File.ReadAllBytes(path);
            return new NormalizedSample(registration with {
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            }, bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException or FormatException
            or ImageLoadException) {
            return null;
        }
    }

    private static ExistingBitmap? TryReadPreview(ExistingPreview preview, string outputDirectory) {
        foreach (var directory in new[] { outputDirectory, preview.Directory }.Distinct(StringComparer.Ordinal)) {
            try {
                var bytes = File.ReadAllBytes(Path.Combine(directory, preview.File));
                ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
                if (bytes.Length < signature.Length || !bytes.AsSpan(0, signature.Length).SequenceEqual(signature)) {
                    continue;
                }
                using var stream = new MemoryStream(bytes, writable: false);
                using var bitmap = new Bitmap(stream);
                if ((preview.Width > 0 && bitmap.PixelSize.Width != preview.Width)
                    || (preview.Height > 0 && bitmap.PixelSize.Height != preview.Height)) {
                    continue;
                }
                return new ExistingBitmap(bytes, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException or FormatException
                or System.Runtime.InteropServices.ExternalException) {
                // Missing or invalid PNGs are rendered below; existing valid PNGs are retained.
            }
        }
        return null;
    }

    private static void ValidateAssetName(string file) {
        if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file)
            || Path.GetFileName(file) != file || file.Contains('/') || file.Contains('\\')
            || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("A generated preview must name a PNG inside its asset directory.");
        }
    }

    private static void WriteIfChanged(string path, byte[] bytes) {
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) {
            File.WriteAllBytes(path, bytes);
        }
    }

    private static string SerializeManifest(IReadOnlyList<GeneratedTemplatePreview> entries, JsonElement? configuration,
        IReadOnlyDictionary<string, TemplatePreviewSampleRegistration> preparedSamples) {
        var sampleIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var samples = new Dictionary<string, TemplatePreviewSampleRegistration>(preparedSamples, StringComparer.Ordinal);
        var previews = new List<PreviewRegistration>();
        foreach (var entry in entries) {
            var registration = entry.Sample ?? throw new InvalidOperationException("Generated previews require a sample.");
            var sampleId = entry.SampleId;
            if (sampleId is null) {
                var identity = new TemplatePreviewSample(string.Empty, registration).Identity;
                if (!sampleIds.TryGetValue(identity, out sampleId)) {
                    var index = samples.Count + 1;
                    do {
                        sampleId = "sample-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        index++;
                    } while (samples.ContainsKey(sampleId));
                    sampleIds.Add(identity, sampleId);
                    samples.Add(sampleId, registration);
                }
            }
            previews.Add(new PreviewRegistration(entry.Id, entry.File, [entry.Width, entry.Height], sampleId));
        }

        var typeInfoResolver = new DefaultJsonTypeInfoResolver();
        typeInfoResolver.Modifiers.Add(typeInfo => {
            if (typeInfo.Type == typeof(ImageMetadata)) {
                for (var index = typeInfo.Properties.Count - 1; index >= 0; index--) {
                    if (typeInfo.Properties[index].Name is "rawTags" or "warnings") {
                        typeInfo.Properties.RemoveAt(index);
                    }
                }
            }
            if (typeInfo.Type == typeof(TemplatePreviewSampleRegistration)) {
                var hash = typeInfo.Properties.FirstOrDefault(property => property.Name == "sha256");
                if (hash is not null) {
                    typeInfo.Properties.Remove(hash);
                }
            }
        });
        var options = new JsonSerializerOptions {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = typeInfoResolver,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
            writer.WriteStartObject();
            writer.WriteNumber("version", 4);
            if (configuration is { } document) {
                foreach (var property in document.EnumerateObject()) {
                    if (property.Name is not ("version" or "samples" or "previews")) {
                        property.WriteTo(writer);
                    }
                }
            }
            writer.WriteStartObject("samples");
            foreach (var (id, registration) in samples) {
                writer.WritePropertyName(id);
                JsonSerializer.Serialize(writer, registration, options);
            }
            writer.WriteEndObject();
            writer.WritePropertyName("previews");
            var previewRows = previews.Select(preview => "    " + JsonSerializer.Serialize(preview, options));
            writer.WriteRawValue("[\n" + string.Join(",\n", previewRows) + "\n  ]");
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static NormalizedSample Normalize(LoadedImage source) {
        using var bitmap = new NativeThumbnailBitmapRenderer().Render(source.SourcePath, source.Format,
            source.Metadata.Orientation ?? 1, TemplatePreviewSample.MaximumLongEdge);
        using var png = new MemoryStream();
        bitmap.Save(png, PngBitmapEncoderOptions.Default);
        var bytes = png.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var layoutSize = PreviewImageGeometry.GetOrientedPixelSize(source);
        var registration = new TemplatePreviewSampleRegistration(
            $"sample-{hash.ToLowerInvariant()}.png", hash, bitmap.PixelSize.Width, bitmap.PixelSize.Height,
            layoutSize.Width, layoutSize.Height, TemplatePreviewSourceLoader.CreateSampleMetadata(source.Metadata));
        return new NormalizedSample(registration, bytes);
    }

    private static Bitmap Resize(WriteableBitmap rendered) {
        using var pixels = rendered.Lock();
        var bitmap = new Bitmap(pixels.Format, AlphaFormat.Premul,
            pixels.Address, pixels.Size, rendered.Dpi, pixels.RowBytes);
        var longEdge = Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        if (longEdge <= PreviewLongEdge) {
            return bitmap;
        }
        using (bitmap) {
            var scale = PreviewLongEdge / (double)longEdge;
            return bitmap.CreateScaledBitmap(new PixelSize(
                Math.Max(1, (int)Math.Round(bitmap.PixelSize.Width * scale)),
                Math.Max(1, (int)Math.Round(bitmap.PixelSize.Height * scale))),
                BitmapInterpolationMode.HighQuality);
        }
    }

    private static void EnsureDifferentPath(string sourcePath, string destinationPath) {
        if (PathsEqual(sourcePath, destinationPath)) {
            throw new ArgumentException($"A generated preview must not overwrite a source image, manifest, or source map: '{destinationPath}'.");
        }
    }

    private static bool PathsEqual(string first, string second) => string.Equals(first, second,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void ValidateOutputPaths(
        IEnumerable<string> outputNames, IEnumerable<string> inputPaths, string outputDirectory) {
        foreach (var file in outputNames) {
            foreach (var inputPath in inputPaths) {
                EnsureDifferentPath(inputPath, Path.Combine(outputDirectory, file));
            }
        }
    }

    private static void AddOutputName(ISet<string> names, string file) {
        if (!names.Add(file)) {
            throw new ArgumentException($"Generated preview filename '{file}' is not unique.");
        }
    }

    private sealed record NormalizedSample(TemplatePreviewSampleRegistration Registration, byte[] Png);
    private sealed record ExistingPreview(string File, int Width, int Height, string? SampleId,
        TemplatePreviewSampleRegistration? Sample, string Directory);
    private sealed record ExistingBitmap(byte[] Png, int Width, int Height);
    private sealed record PreviewRegistration(string Id, string File, int[] Size, string SampleId);
}
