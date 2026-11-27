using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Unified library thumbnail loader for both built-in templates (self-contained <c>preview.png</c>)
/// and user templates (<see cref="UserTemplateThumbnailStore"/>), with optional asynchronous fallback rendering.
/// </summary>
public sealed class LibraryThumbnailService
{
    public const string BundledPreviewFileName = "preview.png";
    private const double FallbackRenderPpi      = 300;
    private const int    FallbackRenderLongEdge = 480;

    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    private readonly string?                     _bundledDirectory;
    private readonly UserTemplateThumbnailStore? _userThumbnails;
    private readonly SamplePhotoRegistry?        _samples;
    private readonly StudioSamplePhoto?          _fallbackSample;
    private readonly ITemplatePreviewService?    _previewService;
    private readonly object                      _indexLock = new();
    private          Dictionary<string, string>? _bundledDirectories;
    private readonly HashSet<string>             _warnings    = new(StringComparer.Ordinal);
    private readonly object                      _warningSync = new();

    public LibraryThumbnailService(
        BundledTemplateLibraryOptions? bundledOptions = null,
        UserTemplateThumbnailStore? userThumbnails = null,
        SamplePhotoRegistry? samples = null,
        ITemplatePreviewService? previewService = null,
        StudioSamplePhoto? fallbackSample = null)
    {
        var bundledPath = bundledOptions?.DirectoryPath
                          ?? Path.Combine(AppContext.BaseDirectory, "templates");
        _bundledDirectory = string.IsNullOrWhiteSpace(bundledPath) ? null : Path.GetFullPath(bundledPath);
        _userThumbnails   = userThumbnails;
        _samples          = samples;
        _previewService   = previewService;
        _fallbackSample   = fallbackSample;
        if (_userThumbnails is not null)
        {
            _userThumbnails.Changed += templateId => Changed?.Invoke(templateId);
        }
    }

    public event Action<string>? Changed;

    public bool CanRenderFallback => _previewService is not null && (_samples is not null || _fallbackSample is not null);

    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_warningSync)
            {
                return _warnings.ToArray();
            }
        }
    }

    public Bitmap? TryLoad(TemplateLibraryDocument document, int targetLongEdge = 320)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetLongEdge);
        if (document.Source == TemplateSourceKind.User)
        {
            return _userThumbnails?.TryLoad(document.TemplateId);
        }

        return TryLoadBundled(document.TemplateId, targetLongEdge);
    }

    public Bitmap? TryLoadBundled(string templateId, int targetLongEdge = 320)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetLongEdge);
        var directory = ResolveBundledDirectory(templateId);
        if (directory is null)
        {
            return null;
        }

        var previewPath = Path.Combine(directory, BundledPreviewFileName);
        if (!File.Exists(previewPath))
        {
            return null;
        }

        return LoadScaledPng(templateId, previewPath, targetLongEdge);
    }

    public async Task<Bitmap?> TryRenderFallbackAsync(TemplateLibraryDocument document, int targetLongEdge = 320,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetLongEdge);
        if (_previewService is null)
        {
            return null;
        }

        var sample = StudioSamplePhoto.ResolvePreviewInput(_samples, _fallbackSample, document.PreviewSample);
        if (sample is null || !File.Exists(sample.Value.Path))
        {
            return null;
        }

        try
        {
            var result = await _previewService.RenderWithMetadataAsync(document.CurrentRevision.Snapshot,
                sample.Value.Path, sample.Value.Metadata, FallbackRenderPpi, FallbackRenderLongEdge,
                cancellationToken).ConfigureAwait(false);
            using var rendered = result.Bitmap;
            if (document.Source == TemplateSourceKind.User && _userThumbnails is not null)
            {
                // Persist user thumbnails asynchronously when missing so later openings are instant.
                _userThumbnails.Save(document.TemplateId, rendered);
            }

            return ScaleBitmap(rendered, targetLongEdge);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            AddWarning($"Fallback thumbnail render failed for '{document.TemplateId}': {exception.Message}");
            return null;
        }
    }

    private string? ResolveBundledDirectory(string templateId)
    {
        if (_bundledDirectory is null)
        {
            return null;
        }

        lock (_indexLock)
        {
            _bundledDirectories ??= ScanBundledDirectories(_bundledDirectory);
            if (_bundledDirectories.TryGetValue(templateId, out var path))
            {
                return path;
            }

            _bundledDirectories = ScanBundledDirectories(_bundledDirectory);
            return _bundledDirectories.GetValueOrDefault(templateId);
        }
    }

    private static Dictionary<string, string> ScanBundledDirectories(string root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(root))
        {
            return map;
        }

        string[] directories;
        try
        {
            directories = Directory.GetDirectories(root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return map;
        }

        Array.Sort(directories, StringComparer.Ordinal);
        foreach (var directory in directories)
        {
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                var templatePath = Path.Combine(directory, "template.json");
                if (!File.Exists(templatePath))
                {
                    continue;
                }

                using var stream = File.OpenRead(templatePath);
                using var json   = JsonDocument.Parse(stream);
                if (json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty("id", out var idElement)
                    && idElement.ValueKind == JsonValueKind.String
                    && idElement.GetString() is { } id
                    && id.StartsWith("builtin.", StringComparison.Ordinal))
                {
                    map.TryAdd(id, directory);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }

        return map;
    }

    private Bitmap? LoadScaledPng(string templateId, string path, int targetLongEdge)
    {
        Bitmap? bitmap = null;
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                AddWarning($"Template preview '{templateId}' cannot be a symbolic link: '{path}'.");
                return null;
            }

            using var  stream    = File.OpenRead(path);
            Span<byte> signature = stackalloc byte[PngSignature.Length];
            if (stream.Read(signature) != signature.Length || !signature.SequenceEqual(PngSignature))
            {
                AddWarning($"Template preview '{templateId}' is not a PNG: '{path}'.");
                return null;
            }

            stream.Position = 0;
            bitmap          = new Bitmap(stream);
            if (bitmap.PixelSize.Width <= 0 || bitmap.PixelSize.Height <= 0)
            {
                AddWarning($"Template preview '{templateId}' has invalid dimensions.");
                return null;
            }

            return ScaleBitmap(bitmap, targetLongEdge, transferOwnership: true, ref bitmap);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or InvalidOperationException or NotSupportedException
                                              or FormatException or ExternalException)
        {
            AddWarning($"Template preview '{templateId}' could not be loaded: {exception.Message}");
            return null;
        }
        finally
        {
            bitmap?.Dispose();
        }
    }

    private static Bitmap ScaleBitmap(Bitmap source, int targetLongEdge)
    {
        Bitmap? unused = null;
        return ScaleBitmap(source, targetLongEdge, transferOwnership: false, ref unused);
    }

    private static Bitmap ScaleBitmap(Bitmap source, int targetLongEdge, bool transferOwnership, ref Bitmap? owned)
    {
        var width    = source.PixelSize.Width;
        var height   = source.PixelSize.Height;
        var longEdge = Math.Max(width, height);
        if (longEdge > targetLongEdge)
        {
            var scale = targetLongEdge / (double)longEdge;
            return source.CreateScaledBitmap(new PixelSize(
                    Math.Max(1, (int)Math.Round(width * scale)),
                    Math.Max(1, (int)Math.Round(height * scale))),
                BitmapInterpolationMode.HighQuality);
        }

        if (transferOwnership)
        {
            owned = null;
            return source;
        }

        return source.CreateScaledBitmap(source.PixelSize, BitmapInterpolationMode.HighQuality);
    }

    private void AddWarning(string warning)
    {
        lock (_warningSync)
        {
            if (_warnings.Add(warning))
            {
                Trace.TraceWarning(warning);
            }
        }
    }
}
