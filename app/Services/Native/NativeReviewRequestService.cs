using Watermark.App.Models.Images;
using Watermark.App.Models.Native;
using Watermark.App.Services.Images;
using Watermark.App.Services.Templates;

namespace Watermark.App.Services.Native;

/// <summary>
/// Produces a final v8 JSON request from a physical source image, its real
/// ExifTool metadata, and a validated Template v5 or v6. This intentionally stops
/// before P/Invoke or GUI integration; the native visual-review executable
/// consumes the written request in a separate process.
/// </summary>
public sealed class NativeReviewRequestService
{
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;
    private readonly ImageService _imageService;
    private readonly NativeRenderContractSerializer _contractSerializer;
    private readonly NativeRenderRequestBuilder _requestBuilder;
    private readonly TemplateLoader _templateLoader;

    public NativeReviewRequestService(
        ImageService imageService,
        TemplateLoader templateLoader,
        EffectiveTemplateBuilder effectiveTemplateBuilder,
        NativeRenderRequestBuilder requestBuilder,
        NativeRenderContractSerializer contractSerializer)
    {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _templateLoader = templateLoader ?? throw new ArgumentNullException(nameof(templateLoader));
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _contractSerializer = contractSerializer
            ?? throw new ArgumentNullException(nameof(contractSerializer));
    }

    public NativeReviewRequestGenerationResult Generate(NativeReviewRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var inputPath = GetExistingFilePath(command.InputPath, "input image");
        var templatePath = GetExistingFilePath(command.TemplatePath, "template");
        var outputPath = GetAvailableOutputPath(command.OutputPath, inputPath);
        var requestPath = GetAvailableRequestPath(command.RequestPath);

        var sourceImage = _imageService.Open(inputPath);
        var template = _templateLoader.Load(templatePath);
        var effectiveTemplate = _effectiveTemplateBuilder.Build(template);
        var buildResult = _requestBuilder.CreateWithDiagnostics(
            effectiveTemplate,
            sourceImage,
            new NativeOutputImage(
                outputPath,
                MapOutputFormat(outputPath),
                IsJpegPath(outputPath) ? NativeRenderContract.DefaultJpegQuality : null));

        var json = _contractSerializer.SerializeUtf8(buildResult.Request);
        try
        {
            using var stream = new FileStream(
                requestPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None);
            stream.Write(json);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                $"Unable to create native review request '{requestPath}'.",
                exception);
        }

        return new NativeReviewRequestGenerationResult(
            inputPath,
            outputPath,
            requestPath,
            sourceImage.Metadata.Warnings,
            buildResult.Warnings.Select(warning => warning.Message).ToArray());
    }

    private static string GetExistingFilePath(string path, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"The {description} file does not exist.", fullPath);
        }

        return fullPath;
    }

    private static string GetAvailableOutputPath(string outputPath, string inputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var fullPath = Path.GetFullPath(outputPath);
        if (!IsJpegPath(fullPath)
            && !string.Equals(Path.GetExtension(fullPath), ".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Native review output must use .jpg, .jpeg, or .png.",
                nameof(outputPath));
        }

        if (string.Equals(fullPath, inputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The native review output must differ from its input image.", nameof(outputPath));
        }

        EnsureNewFilePath(fullPath, "output image");
        return fullPath;
    }

    private static string GetAvailableRequestPath(string requestPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestPath);

        var fullPath = Path.GetFullPath(requestPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Native review request must use a .json extension.", nameof(requestPath));
        }

        EnsureNewFilePath(fullPath, "request");
        return fullPath;
    }

    private static void EnsureNewFilePath(string path, string description)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException(
                $"The directory for native review {description} '{path}' does not exist.");
        }

        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new IOException(
                $"The native review {description} path '{path}' already exists. Choose a new path to avoid overwriting it.");
        }
    }

    private static NativeImageFormat MapOutputFormat(string outputPath)
    {
        return IsJpegPath(outputPath) ? NativeImageFormat.Jpeg : NativeImageFormat.Png;
    }

    private static bool IsJpegPath(string path)
    {
        var extension = Path.GetExtension(path);
        return string.Equals(extension, ".jpg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".jpeg", StringComparison.OrdinalIgnoreCase);
    }
}
