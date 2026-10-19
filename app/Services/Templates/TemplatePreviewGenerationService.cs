using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Templates;

public sealed record GeneratedTemplatePreview(string Id, string File, string ThumbnailKey, int Width, int Height);

public sealed record TemplatePreviewGenerationResult(
    string ManifestPath,
    IReadOnlyList<GeneratedTemplatePreview> Previews,
    IReadOnlyList<string> Warnings);

/// <summary>Offline generation only; the template browser never decodes the full master photo.</summary>
public sealed class TemplatePreviewGenerationService {
    public const int PreviewLongEdge = 768;
    private readonly ImageService _images;
    private readonly TemplateLoader _templates;
    private readonly TemplateThumbnailRequestFactory _requests;
    private readonly NativePreviewBitmapRenderer _renderer;

    public TemplatePreviewGenerationService(
        ImageService images,
        TemplateLoader templates,
        TemplateThumbnailRequestFactory requests,
        NativePreviewBitmapRenderer renderer) {
        _images = images;
        _templates = templates;
        _requests = requests;
        _renderer = renderer;
    }

    public TemplatePreviewGenerationResult Generate(TemplatePreviewGenerationCommand command) {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.SourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TemplatesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.OutputDirectory);
        var sourcePath = Path.GetFullPath(command.SourcePath);
        var templatesDirectory = Path.GetFullPath(command.TemplatesDirectory);
        var outputDirectory = Path.GetFullPath(command.OutputDirectory);
        var manifestPath = Path.Combine(outputDirectory, "previews.json");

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
        foreach (var (preset, file) in presets) {
            if (!ids.Add(preset.Template.Id)) {
                throw new ArgumentException($"Duplicate template id '{preset.Template.Id}'.");
            }
            EnsureDifferentPath(sourcePath, Path.Combine(outputDirectory, file));
        }
        EnsureDifferentPath(sourcePath, manifestPath);

        var (source, sourceHash) = TemplatePreviewSourceLoader.Open(sourcePath, command.SourceManifestPath, _images);
        using var proxy = _renderer.CreateProxy(source, PreviewProxyLevel.LongEdge1536);
        var proxyImage = NativePreviewBitmapRenderer.CreateProxyImage(source, proxy);
        Directory.CreateDirectory(outputDirectory);
        var entries = new List<GeneratedTemplatePreview>();
        var images = new List<(string File, byte[] Png)>();
        foreach (var (preset, file) in presets) {
            var request = _requests.CreateForPreset(preset, new());
            using var rendered = _renderer.Render(request.Template, proxyImage, proxy, request.FormattingOptions);
            using var bitmap = Resize(rendered);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            images.Add((file, png.ToArray()));
            entries.Add(new GeneratedTemplatePreview(preset.Template.Id, file, request.Key,
                bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        }

        // Finish rendering the whole batch before replacing existing previews.
        foreach (var (file, png) in images) {
            File.WriteAllBytes(Path.Combine(outputDirectory, file), png);
        }
        // Commit the registry last so a failed generation is never advertised as complete.
        var manifest = new {
            Version = 1,
            Source = new {
                File = Path.GetFileName(sourcePath),
                Sha256 = sourceHash,
                Width = source.PixelSize.Width,
                Height = source.PixelSize.Height,
                Metadata = new {
                    source.Metadata.CameraMake,
                    source.Metadata.CameraModel,
                    source.Metadata.LensMake,
                    source.Metadata.LensModel,
                    source.Metadata.FocalLengthMillimeters,
                    source.Metadata.FocalLength35Millimeters,
                    source.Metadata.Aperture,
                    source.Metadata.ShutterSpeedSeconds,
                    source.Metadata.Iso,
                    source.Metadata.ExposureCompensation,
                    source.Metadata.ExposureMode,
                    source.Metadata.ExposureProgram,
                    source.Metadata.MeteringMode,
                    source.Metadata.Flash,
                    source.Metadata.WhiteBalance,
                    source.Metadata.ColorSpace,
                    source.Metadata.DateTimeOriginal,
                    source.Metadata.OffsetTimeOriginal,
                    source.Metadata.SubSecTimeOriginal,
                    source.Metadata.GpsLatitude,
                    source.Metadata.GpsLongitude,
                    source.Metadata.GpsAltitudeMeters,
                    source.Metadata.GpsDirectionDegrees,
                    source.Metadata.Orientation,
                    source.Metadata.SoftwareName,
                    source.Metadata.Artist,
                    source.Metadata.Copyright,
                },
            },
            Previews = entries,
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        }) + Environment.NewLine);
        return new TemplatePreviewGenerationResult(manifestPath, entries, source.Metadata.Warnings);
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
        if (string.Equals(sourcePath, destinationPath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) {
            throw new ArgumentException("A generated preview must not overwrite its source image.");
        }
    }
}
