using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Images;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Renders a published v8 template to JPEG through the shared physical plan.
/// </summary>
public sealed class MinimalImageRenderPipeline
{
    private readonly ImageService              _imageService;
    private readonly TemplateFileRenderService _templates;

    public MinimalImageRenderPipeline(ImageService imageService, TemplateFileRenderService templates)
    {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _templates    = templates ?? throw new ArgumentNullException(nameof(templates));
    }

    public MinimalRenderResult Render(MinimalRenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var inputPath    = GetExistingInputPath(request.InputPath);
        var templatePath = GetExistingTemplatePath(request.TemplatePath);
        var outputPath   = GetAvailableJpegOutputPath(request.OutputPath, inputPath);
        ValidateJpegQuality(request.JpegQuality);
        if (request.OutputPpi is { } ppi && (!double.IsFinite(ppi) || ppi <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Output PPI must be positive and finite.");
        }

        var sourceImage = _imageService.Open(inputPath);
        var plan        = _templates.BuildPlan(templatePath, sourceImage, request.OutputPpi, request.Crop);
        _templates.Export(plan, sourceImage,
            new NativeOutputImage(outputPath, NativeImageFormat.Jpeg, request.JpegQuality));
        var layout = plan.Composition.Layout;
        var photo  = layout.ImageBounds;
        return new MinimalRenderResult(inputPath, templatePath, outputPath, plan.OutputContext.OrientedSourceSize,
            layout.CanvasSize, new FrameThickness(photo.Y, layout.CanvasSize.Width - photo.X - photo.Width,
                layout.CanvasSize.Height - photo.Y - photo.Height, photo.X))
        {
            CroppedPhotoSize = plan.OutputContext.CroppedSourceSize,
        };
    }

    private static string GetExistingInputPath(string inputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);

        var fullInputPath = Path.GetFullPath(inputPath);
        if (!File.Exists(fullInputPath))
        {
            throw new FileNotFoundException("The input image file does not exist.", fullInputPath);
        }

        return fullInputPath;
    }

    private static string GetExistingTemplatePath(string templatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);

        var fullTemplatePath = Path.GetFullPath(templatePath);
        if (!File.Exists(fullTemplatePath))
        {
            throw new FileNotFoundException("The template file does not exist.", fullTemplatePath);
        }

        return fullTemplatePath;
    }

    private static string GetAvailableJpegOutputPath(string outputPath, string inputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var fullOutputPath = Path.GetFullPath(outputPath);
        if (!string.Equals(Path.GetExtension(fullOutputPath), ".jpg", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetExtension(fullOutputPath), ".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Render output must use a .jpg or .jpeg extension.", nameof(outputPath));
        }

        if (string.Equals(fullOutputPath, inputPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The output image path must be different from the input image path.",
                nameof(outputPath));
        }

        var outputDirectory = Path.GetDirectoryName(fullOutputPath);
        if (string.IsNullOrWhiteSpace(outputDirectory) || !Directory.Exists(outputDirectory))
        {
            throw new DirectoryNotFoundException(
                $"The output directory '{outputDirectory}' does not exist.");
        }

        if (File.Exists(fullOutputPath) || Directory.Exists(fullOutputPath))
        {
            throw new IOException(
                $"The output path '{fullOutputPath}' already exists. Choose a new output path to avoid overwriting it.");
        }

        return fullOutputPath;
    }

    private static void ValidateJpegQuality(int jpegQuality)
    {
        if (jpegQuality is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(jpegQuality),
                "JPEG quality must be between 0 and 100.");
        }
    }
}
