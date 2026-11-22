using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates;

public sealed record GeneratedTemplatePreview(string Id, string File, string ThumbnailKey, int Width, int Height)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TemplatePreviewSampleRegistration? Sample
    {
        get;
        init;
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SampleId
    {
        get;
        init;
    }
}

public sealed record TemplatePreviewGenerationResult(
    string ManifestPath,
    IReadOnlyList<GeneratedTemplatePreview> Previews,
    IReadOnlyList<string> Warnings);

/// <summary>Offline generation only; runtime library cards never decode the full master photo.</summary>
public sealed partial class TemplatePreviewGenerationService
{
    public const     int                        PreviewLongEdge = 768;
    private readonly ImageService               _images;
    private readonly TemplateDocumentSerializer _documents;
    private readonly TemplatePreviewService     _v8Previews;
    private readonly ContainerNativeRenderer    _v8Renderer;

    public TemplatePreviewGenerationService(ImageService images, TemplateDocumentSerializer documents,
        TemplatePreviewService previews, ContainerNativeRenderer renderer)
    {
        _images     = images ?? throw new ArgumentNullException(nameof(images));
        _documents  = documents ?? throw new ArgumentNullException(nameof(documents));
        _v8Previews = previews ?? throw new ArgumentNullException(nameof(previews));
        _v8Renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
    }

    public TemplatePreviewGenerationResult Generate(TemplatePreviewGenerationCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TemplatesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.OutputDirectory);
        return GenerateBundled(command);
    }

    private static JsonElement? ReadExistingDocument(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static Dictionary<string, ExistingPreview> ReadExistingPreviews(JsonElement? document, string directory)
    {
        var result = new Dictionary<string, ExistingPreview>(StringComparer.Ordinal);
        if (document is not { ValueKind: JsonValueKind.Object } root
            || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var format) || format != 4
            || !root.TryGetProperty("previews", out var previews) || previews.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var preview in previews.EnumerateArray())
        {
            if (preview.ValueKind != JsonValueKind.Object
                || !preview.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(id.GetString())
                || !preview.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(file.GetString()))
            {
                continue;
            }

            var width  = 0;
            var height = 0;
            if (preview.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Array
                                                             && size.GetArrayLength() == 2)
            {
                if (size[0].ValueKind == JsonValueKind.Number && size[1].ValueKind == JsonValueKind.Number)
                {
                    size[0].TryGetInt32(out width);
                    size[1].TryGetInt32(out height);
                }
            }

            JsonElement registration = default;
            if (preview.TryGetProperty("sampleId", out var sampleId) && sampleId.ValueKind == JsonValueKind.String
                                                                     && sampleId.GetString() is { } sampleName &&
                                                                     root.TryGetProperty("samples", out var samples)
                                                                     && samples.ValueKind == JsonValueKind.Object)
            {
                samples.TryGetProperty(sampleName, out registration);
            }

            TemplatePreviewSampleRegistration? sample = null;
            if (registration.ValueKind == JsonValueKind.Object)
            {
                try
                {
                    sample = registration.Deserialize<TemplatePreviewSampleRegistration>(new JsonSerializerOptions
                    {
                        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    });
                }
                catch (JsonException)
                {
                    // Invalid sample registrations are repaired from the original photograph.
                }
            }

            if (!result.TryAdd(id.GetString()!, new ExistingPreview(file.GetString()!, width, height,
                    sampleId.ValueKind == JsonValueKind.String ? sampleId.GetString() : null, sample, directory)))
            {
                throw new ArgumentException($"Duplicate preview id '{id.GetString()}'.");
            }
        }

        return result;
    }

    private static NormalizedSample? TryReadSample(ExistingPreview preview)
    {
        if (preview.Sample is not { } registration)
        {
            return null;
        }

        try
        {
            ValidateAssetName(registration.File);
            var path = Path.Combine(preview.Directory, registration.File);
            TemplatePreviewSourceLoader.OpenSample(new TemplatePreviewSample(path, registration));
            var bytes = File.ReadAllBytes(path);
            return new NormalizedSample(registration with { Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), },
                bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidOperationException or NotSupportedException
                                              or FormatException
                                              or ImageLoadException)
        {
            return null;
        }
    }

    private static ExistingBitmap? TryReadPreview(ExistingPreview preview, string outputDirectory)
    {
        if (preview.Width <= 0 || preview.Height <= 0)
        {
            return null;
        }

        foreach (var directory in new[] { outputDirectory, preview.Directory }.Distinct(StringComparer.Ordinal))
        {
            try
            {
                var                bytes     = File.ReadAllBytes(Path.Combine(directory, preview.File));
                ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
                if (bytes.Length < signature.Length || !bytes.AsSpan(0, signature.Length).SequenceEqual(signature))
                {
                    continue;
                }

                using var stream = new MemoryStream(bytes, writable: false);
                using var bitmap = new Bitmap(stream);
                if ((preview.Width > 0 && bitmap.PixelSize.Width != preview.Width)
                    || (preview.Height > 0 && bitmap.PixelSize.Height != preview.Height))
                {
                    continue;
                }

                return new ExistingBitmap(bytes, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or InvalidOperationException
                                                  or NotSupportedException or FormatException
                                                  or System.Runtime.InteropServices.ExternalException)
            {
                // Missing or invalid PNGs are rendered below; existing valid PNGs are retained.
            }
        }

        return null;
    }

    private static void ValidateAssetName(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file)
                                            || Path.GetFileName(file) != file || file.Contains('/') ||
                                            file.Contains('\\')
                                            || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A generated preview must name a PNG inside its asset directory.");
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
                // An orphan temporary file is never included in the generated catalog.
            }
        }
    }

    private static string SerializeManifest(IReadOnlyList<GeneratedTemplatePreview> entries, JsonElement? configuration,
        IReadOnlyDictionary<string, TemplatePreviewSampleRegistration> preparedSamples)
    {
        var sampleIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var samples =
            new Dictionary<string, TemplatePreviewSampleRegistration>(preparedSamples, StringComparer.Ordinal);
        var previews = new List<PreviewRegistration>();
        foreach (var entry in entries)
        {
            var registration =
                entry.Sample ?? throw new InvalidOperationException("Generated previews require a sample.");
            var sampleId = entry.SampleId;
            if (sampleId is null)
            {
                var identity = new TemplatePreviewSample(string.Empty, registration).Identity;
                if (!sampleIds.TryGetValue(identity, out sampleId))
                {
                    var index = samples.Count + 1;
                    do
                    {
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
        typeInfoResolver.Modifiers.Add(typeInfo =>
        {
            if (typeInfo.Type == typeof(ImageMetadata))
            {
                for (var index = typeInfo.Properties.Count - 1; index >= 0; index--)
                {
                    if (typeInfo.Properties[index].Name is "rawTags" or "warnings")
                    {
                        typeInfo.Properties.RemoveAt(index);
                    }
                }
            }

            if (typeInfo.Type == typeof(TemplatePreviewSampleRegistration))
            {
                var hash = typeInfo.Properties.FirstOrDefault(property => property.Name == "sha256");
                if (hash is not null)
                {
                    typeInfo.Properties.Remove(hash);
                }
            }
        });
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy   = JsonNamingPolicy.CamelCase,
            TypeInfoResolver       = typeInfoResolver,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 4);
            if (configuration is { } document)
            {
                foreach (var property in document.EnumerateObject())
                {
                    if (property.Name is not ("version" or "samples" or "previews"))
                    {
                        property.WriteTo(writer);
                    }
                }
            }

            writer.WriteStartObject("samples");
            foreach (var (id, registration) in samples)
            {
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

    private static NormalizedSample Normalize(LoadedImage source)
    {
        using var bitmap = new NativeThumbnailBitmapRenderer().Render(source.SourcePath, source.Format,
            source.Metadata.Orientation ?? 1, TemplatePreviewSample.MaximumLongEdge);
        using var png = new MemoryStream();
        bitmap.Save(png, PngBitmapEncoderOptions.Default);
        var bytes      = png.ToArray();
        var hash       = Convert.ToHexString(SHA256.HashData(bytes));
        var layoutSize = PreviewImageGeometry.GetOrientedPixelSize(source);
        var registration = new TemplatePreviewSampleRegistration(
            $"sample-{hash.ToLowerInvariant()}.png", hash, bitmap.PixelSize.Width, bitmap.PixelSize.Height,
            layoutSize.Width, layoutSize.Height, TemplatePreviewSourceLoader.CreateSampleMetadata(source.Metadata));
        return new NormalizedSample(registration, bytes);
    }

    private static void EnsureDifferentPath(string sourcePath, string destinationPath)
    {
        if (PathsEqual(sourcePath, destinationPath))
        {
            throw new ArgumentException(
                $"A generated preview must not overwrite a source image, manifest, or source map: '{destinationPath}'.");
        }
    }

    private static bool PathsEqual(string first, string second) => string.Equals(Path.GetFullPath(first),
        Path.GetFullPath(second),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void ValidateOutputPaths(
        IEnumerable<string> outputNames, IEnumerable<string> inputPaths, string outputDirectory)
    {
        foreach (var file in outputNames)
        {
            foreach (var inputPath in inputPaths)
            {
                EnsureDifferentPath(inputPath, Path.Combine(outputDirectory, file));
            }
        }
    }

    private static void AddOutputName(ISet<string> names, string file)
    {
        if (!names.Add(file))
        {
            throw new ArgumentException($"Generated preview filename '{file}' is not unique.");
        }
    }

    private sealed record NormalizedSample(TemplatePreviewSampleRegistration Registration, byte[] Png);

    private sealed record ExistingPreview(
        string File,
        int Width,
        int Height,
        string? SampleId,
        TemplatePreviewSampleRegistration? Sample,
        string Directory);

    private sealed record ExistingBitmap(byte[] Png, int Width, int Height);

    private sealed record PreviewRegistration(string Id, string File, int[] Size, string SampleId);
}
