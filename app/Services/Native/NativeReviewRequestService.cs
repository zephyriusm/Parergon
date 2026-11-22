using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;

namespace Parergon.App.Services.Native;

/// <summary>
/// Produces a physical Native request from a published v8 template.
/// The standalone review executable consumes the written JSON.
/// </summary>
public sealed class NativeReviewRequestService
{
    private readonly ImageService                   _imageService;
    private readonly NativeRenderContractSerializer _contractSerializer;
    private readonly TemplateFileRenderService      _templates;

    public NativeReviewRequestService(ImageService imageService,
        NativeRenderContractSerializer contractSerializer, TemplateFileRenderService templates)
    {
        _imageService       = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _contractSerializer = contractSerializer ?? throw new ArgumentNullException(nameof(contractSerializer));
        _templates          = templates ?? throw new ArgumentNullException(nameof(templates));
    }

    public NativeReviewRequestGenerationResult Generate(NativeReviewRequestCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var inputPath    = GetExistingFilePath(command.InputPath, "input image");
        var templatePath = GetExistingFilePath(command.TemplatePath, "template");
        var outputPath   = GetAvailableOutputPath(command.OutputPath, inputPath);
        var requestPath  = GetAvailableRequestPath(command.RequestPath);
        if (command.OutputPpi is { } ppi && (!double.IsFinite(ppi) || ppi <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "Output PPI must be positive and finite.");
        }

        var sourceImage = _imageService.Open(inputPath);
        var output = new NativeOutputImage(outputPath, MapOutputFormat(outputPath),
            IsJpegPath(outputPath) ? NativeRenderContract.DefaultJpegQuality : null);
        // The standalone review executable decodes raw pixels and has no orientation transport.
        if (sourceImage.Metadata.Orientation is not (null or 1))
        {
            throw new NotSupportedException(
                "The standalone native review tool cannot apply EXIF orientation. Use the render command to export oriented v8 photos.");
        }

        var plan          = _templates.BuildPlan(templatePath, sourceImage, command.OutputPpi);
        var renderRequest = _templates.CreateExportRequest(plan, sourceImage, output);
        var json          = _contractSerializer.SerializeUtf8(renderRequest);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(requestPath)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(json);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, requestPath, overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Unable to create native review request '{requestPath}'.", exception);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An orphan temporary file is never advertised as a review request.
            }
        }

        return new NativeReviewRequestGenerationResult(
            inputPath,
            outputPath,
            requestPath,
            sourceImage.Metadata.Warnings,
            []);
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
            throw new ArgumentException("The native review output must differ from its input image.",
                nameof(outputPath));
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
