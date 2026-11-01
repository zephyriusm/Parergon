using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Produces a physical Native request from a v8 template or an explicit legacy
/// fixture. The standalone review executable consumes the written JSON.
/// </summary>
public sealed class NativeReviewRequestService
{
    private readonly EffectiveTemplateBuilder _effectiveTemplateBuilder;
    private readonly ImageService _imageService;
    private readonly NativeRenderContractSerializer _contractSerializer;
    private readonly NativeRenderRequestBuilder _requestBuilder;
    private readonly TemplateLoader _templateLoader;
    private readonly V8TemplateFileRenderService? _v8Templates;

    public NativeReviewRequestService(
        ImageService imageService,
        TemplateLoader templateLoader,
        EffectiveTemplateBuilder effectiveTemplateBuilder,
        NativeRenderRequestBuilder requestBuilder,
        NativeRenderContractSerializer contractSerializer,
        V8TemplateFileRenderService? v8Templates = null)
    {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _templateLoader = templateLoader ?? throw new ArgumentNullException(nameof(templateLoader));
        _effectiveTemplateBuilder = effectiveTemplateBuilder
            ?? throw new ArgumentNullException(nameof(effectiveTemplateBuilder));
        _requestBuilder = requestBuilder ?? throw new ArgumentNullException(nameof(requestBuilder));
        _contractSerializer = contractSerializer
            ?? throw new ArgumentNullException(nameof(contractSerializer));
        _v8Templates = v8Templates;
    }

    public NativeReviewRequestGenerationResult Generate(NativeReviewRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var inputPath = GetExistingFilePath(command.InputPath, "input image");
        var templatePath = GetExistingFilePath(command.TemplatePath, "template");
        var outputPath = GetAvailableOutputPath(command.OutputPath, inputPath);
        var requestPath = GetAvailableRequestPath(command.RequestPath);
        if (command.OutputPpi is { } ppi && (!double.IsFinite(ppi) || ppi <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "Output PPI must be positive and finite.");
        }

        var sourceImage = _imageService.Open(inputPath);
        var output = new NativeOutputImage(outputPath, MapOutputFormat(outputPath),
            IsJpegPath(outputPath) ? NativeRenderContract.DefaultJpegQuality : null);
        NativeRenderRequest renderRequest;
        string[] fontWarnings;
        if (V8TemplateFileRenderService.IsV8(templatePath))
        {
            // The standalone review executable decodes raw pixels and has no orientation transport.
            if (sourceImage.Metadata.Orientation is not (null or 1))
            {
                throw new NotSupportedException(
                    "The standalone native review tool cannot apply EXIF orientation. Use the render command to export oriented v8 photos.");
            }
            var renderer = _v8Templates ?? throw new InvalidOperationException("The v8 template rendering service is required.");
            var plan = renderer.BuildPlan(templatePath, sourceImage, command.OutputPpi);
            renderRequest = renderer.CreateExportRequest(plan, sourceImage, output);
            fontWarnings = [];
        }
        else
        {
            var template = _templateLoader.Load(templatePath);
            var effectiveTemplate = _effectiveTemplateBuilder.Build(template);
            var buildResult = _requestBuilder.CreateWithDiagnostics(effectiveTemplate, sourceImage, output);
            renderRequest = buildResult.Request;
            fontWarnings = buildResult.Warnings.Select(warning => warning.Message).ToArray();
        }

        var json = _contractSerializer.SerializeUtf8(renderRequest);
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
            fontWarnings);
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
