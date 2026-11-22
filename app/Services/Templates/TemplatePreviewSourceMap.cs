using System.Text.Json;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates;

/// <summary>Build-only photograph choices, resolved relative to the source map.</summary>
internal static class TemplatePreviewSourceMap
{
    internal sealed record Selection(
        string FilePath,
        string? ManifestPath,
        TemplatePreviewSample? PreparedSample = null,
        string? SampleId = null);

    internal sealed record Configuration(
        Selection? DefaultImage,
        IReadOnlyDictionary<string, Selection> Templates,
        IReadOnlyList<Selection> Images,
        JsonElement? Document = null);

    public static IReadOnlyDictionary<string, Selection> Load(
        string? sourceMapPath, IReadOnlySet<string> templateIds) => Read(sourceMapPath, templateIds).Templates;

    public static Configuration Read(string? sourceMapPath, IReadOnlySet<string> templateIds)
    {
        var selections = new Dictionary<string, Selection>(StringComparer.Ordinal);
        if (sourceMapPath is null)
        {
            return new Configuration(null, selections, []);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(sourceMapPath);
        sourceMapPath = Path.GetFullPath(sourceMapPath);
        try
        {
            using var stream   = File.OpenRead(sourceMapPath);
            using var document = JsonDocument.Parse(stream);
            var       root     = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) ||
                number is not (1 or 2 or 3 or 4))
            {
                throw InvalidMap(sourceMapPath, "version 1, 2, 3 or 4 is required.");
            }

            var directory = Path.GetDirectoryName(sourceMapPath)!;
            if (number == 4 && !root.TryGetProperty("images", out _))
            {
                return ReadPreparedSamples(root, directory, sourceMapPath, templateIds);
            }

            if (!root.TryGetProperty("templates", out var templates) || templates.ValueKind != JsonValueKind.Object)
            {
                throw InvalidMap(sourceMapPath, "a templates object is required for photograph source mappings.");
            }

            var        images       = new Dictionary<string, Selection>(StringComparer.Ordinal);
            Selection? defaultImage = null;
            if (number >= 2)
            {
                if (!root.TryGetProperty("images", out var registrations) || registrations.ValueKind !=
                                                                          JsonValueKind.Object
                                                                          || !root.TryGetProperty("defaultImage",
                                                                              out var defaultId) ||
                                                                          defaultId.ValueKind != JsonValueKind.String
                                                                          || string.IsNullOrWhiteSpace(
                                                                              defaultId.GetString()))
                {
                    throw InvalidMap(sourceMapPath,
                        "version 2, 3 or 4 requires an images object and a defaultImage id.");
                }

                foreach (var registration in registrations.EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(registration.Name))
                    {
                        throw InvalidMap(sourceMapPath, "image ids must not be empty.");
                    }

                    if (!images.TryAdd(registration.Name, ReadSelection(registration.Value, directory,
                            sourceMapPath, $"image '{registration.Name}'", requireManifest: false)))
                    {
                        throw InvalidMap(sourceMapPath, $"duplicate image id '{registration.Name}'.");
                    }
                }

                if (!images.TryGetValue(defaultId.GetString()!, out defaultImage))
                {
                    throw InvalidMap(sourceMapPath, $"unknown defaultImage '{defaultId.GetString()}'.");
                }
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in templates.EnumerateObject())
            {
                if (!seen.Add(item.Name))
                {
                    throw InvalidMap(sourceMapPath, $"duplicate template id '{item.Name}'.");
                }

                if (!templateIds.Contains(item.Name))
                {
                    throw InvalidMap(sourceMapPath, $"unknown template id '{item.Name}'.");
                }

                if (number == 1 && item.Value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (number >= 2)
                {
                    if (item.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(
                                                                         item.Value.GetString())
                                                                     || !images.TryGetValue(item.Value.GetString()!,
                                                                         out var selected))
                    {
                        throw InvalidMap(sourceMapPath,
                            $"template '{item.Name}' must reference a registered image id.");
                    }

                    selections.Add(item.Name, selected);
                }
                else
                {
                    selections.Add(item.Name, ReadSelection(item.Value, directory,
                        sourceMapPath, $"template '{item.Name}'", requireManifest: true));
                }
            }

            return new Configuration(defaultImage, selections,
                number >= 2 ? images.Values.ToArray() : selections.Values.Distinct().ToArray(),
                number >= 2 ? root.Clone() : null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new ArgumentException(
                $"Source map '{sourceMapPath}' could not be read: {exception.Message}",
                nameof(sourceMapPath), exception);
        }
    }

    private static Configuration ReadPreparedSamples(JsonElement root, string directory,
        string path, IReadOnlySet<string> templateIds)
    {
        if (!root.TryGetProperty("samples", out var samples) || samples.ValueKind != JsonValueKind.Object)
        {
            throw InvalidMap(path, "direct sample configuration requires a samples object.");
        }

        var choices = new Dictionary<string, Selection>(StringComparer.Ordinal);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        foreach (var entry in samples.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                throw InvalidMap(path, "sample ids must not be empty.");
            }

            var registration = entry.Value.Deserialize<TemplatePreviewSampleRegistration>(options);
            if (registration is null || string.IsNullOrWhiteSpace(registration.File)
                                     || Path.IsPathRooted(registration.File) ||
                                     Path.GetFileName(registration.File) != registration.File
                                     || registration.File.Contains('/') || registration.File.Contains('\\')
                                     || !registration.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                throw InvalidMap(path, $"sample '{entry.Name}' must name a PNG in the asset directory.");
            }

            var samplePath = Path.GetFullPath(registration.File, directory);
            var choice = new Selection(samplePath, null,
                new TemplatePreviewSample(samplePath, registration), entry.Name);
            if (!choices.TryAdd(entry.Name, choice))
            {
                throw InvalidMap(path, $"duplicate sample id '{entry.Name}'.");
            }
        }

        if (choices.Count == 0)
        {
            throw InvalidMap(path, "at least one prepared sample is required.");
        }

        var selections = new Dictionary<string, Selection>(StringComparer.Ordinal);
        if (root.TryGetProperty("previews", out var previews))
        {
            if (previews.ValueKind != JsonValueKind.Array)
            {
                throw InvalidMap(path, "previews must be an array.");
            }

            foreach (var entry in previews.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(id.GetString())
                    || !entry.TryGetProperty("sampleId", out var sampleId) || sampleId.ValueKind != JsonValueKind.String
                    || !choices.TryGetValue(sampleId.GetString()!, out var choice))
                {
                    throw InvalidMap(path, "each preview must name a template id and a registered sampleId.");
                }

                if (!templateIds.Contains(id.GetString()!))
                {
                    continue;
                }

                if (!selections.TryAdd(id.GetString()!, choice))
                {
                    throw InvalidMap(path, $"duplicate preview id '{id.GetString()}'.");
                }
            }
        }

        return new Configuration(choices.Values.First(), selections, choices.Values.ToArray(), root.Clone());
    }

    private static Selection ReadSelection(JsonElement registration, string directory,
        string sourceMapPath, string label, bool requireManifest)
    {
        if (registration.ValueKind != JsonValueKind.Object
            || !registration.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(file.GetString()))
        {
            throw InvalidMap(sourceMapPath, $"{label} requires a nonempty file path.");
        }

        string? manifestPath = null;
        if (registration.TryGetProperty("manifest", out var manifest))
        {
            if (manifest.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(manifest.GetString()))
            {
                throw InvalidMap(sourceMapPath, $"{label}.manifest must be a nonempty path when supplied.");
            }

            manifestPath = Path.GetFullPath(manifest.GetString()!, directory);
        }
        else if (requireManifest)
        {
            throw InvalidMap(sourceMapPath, $"{label} requires a nonempty manifest path.");
        }

        return new Selection(Path.GetFullPath(file.GetString()!, directory), manifestPath);
    }

    private static ArgumentException InvalidMap(string path, string reason) =>
        new($"Source map '{path}' is invalid: {reason}", "sourceMapPath");
}
