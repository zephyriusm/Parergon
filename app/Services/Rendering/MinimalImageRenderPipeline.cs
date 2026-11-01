using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Native;
using Parergon.App.Services.Images;
using Parergon.App.Services.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Renders a v8 template, or an explicitly supplied historical Minimal fixture, to JPEG.
/// </summary>
public sealed class MinimalImageRenderPipeline {
    private static readonly ArgbColor OpaqueWhite = new(255, 255, 255, 255);

    private readonly ImageService _imageService;
    private readonly MinimalTemplateRenderer _minimalTemplateRenderer;
    private readonly TemplateLoader _templateLoader;
    private readonly V8TemplateFileRenderService? _v8Templates;

    public MinimalImageRenderPipeline(
        ImageService imageService,
        TemplateLoader templateLoader,
        MinimalTemplateRenderer minimalTemplateRenderer,
        V8TemplateFileRenderService? v8Templates = null) {
        _imageService = imageService ?? throw new ArgumentNullException(nameof(imageService));
        _templateLoader = templateLoader ?? throw new ArgumentNullException(nameof(templateLoader));
        _minimalTemplateRenderer = minimalTemplateRenderer
            ?? throw new ArgumentNullException(nameof(minimalTemplateRenderer));
        _v8Templates = v8Templates;
    }

    public MinimalRenderResult Render(MinimalRenderRequest request) {
        ArgumentNullException.ThrowIfNull(request);

        var inputPath = GetExistingInputPath(request.InputPath);
        var templatePath = GetExistingTemplatePath(request.TemplatePath);
        var outputPath = GetAvailableJpegOutputPath(request.OutputPath, inputPath);
        ValidateJpegQuality(request.JpegQuality);
        if (request.OutputPpi is { } ppi && (!double.IsFinite(ppi) || ppi <= 0)) {
            throw new ArgumentOutOfRangeException(nameof(request), "Output PPI must be positive and finite.");
        }

        var sourceImage = _imageService.Open(inputPath);
        if (V8TemplateFileRenderService.IsV8(templatePath)) {
            var renderer = _v8Templates ?? throw new InvalidOperationException("The v8 template rendering service is required.");
            var plan = renderer.BuildPlan(templatePath, sourceImage, request.OutputPpi);
            renderer.Export(plan, sourceImage, new NativeOutputImage(outputPath, NativeImageFormat.Jpeg, request.JpegQuality));
            var layout = plan.Composition.Layout;
            var photo = layout.ImageBounds;
            return new MinimalRenderResult(inputPath, templatePath, outputPath, plan.OutputContext.OrientedSourceSize,
                layout.CanvasSize, new FrameThickness(photo.Y, layout.CanvasSize.Width - photo.X - photo.Width,
                    layout.CanvasSize.Height - photo.Y - photo.Height, photo.X));
        }
        var template = _templateLoader.Load(templatePath);

        using var inputStream = File.OpenRead(inputPath);
        using var sourceBitmap = new Bitmap(inputStream);

        var decodedSourceSize = new RasterImageSize(
            sourceBitmap.PixelSize.Width,
            sourceBitmap.PixelSize.Height);

        if (decodedSourceSize != sourceImage.PixelSize) {
            throw new InvalidOperationException(
                "The raster decoder dimensions do not match the image dimensions used by the layout system.");
        }

        var renderPlan = _minimalTemplateRenderer.CreateRenderPlan(template, sourceImage.PixelSize);
        using var targetBitmap = new RenderTargetBitmap(
            new PixelSize(renderPlan.Layout.CanvasSize.Width, renderPlan.Layout.CanvasSize.Height),
            new Vector(96, 96));

        DrawComposition(targetBitmap, sourceBitmap, renderPlan);

        using (var outputStream = new FileStream(
                   outputPath,
                   FileMode.CreateNew,
                   FileAccess.Write,
                   FileShare.None)) {
            targetBitmap.Save(outputStream, new JpegBitmapEncoderOptions {
                Quality = request.JpegQuality,
            });
        }

        return new MinimalRenderResult(
            inputPath,
            templatePath,
            outputPath,
            sourceImage.PixelSize,
            renderPlan.Layout.CanvasSize,
            renderPlan.Layout.FrameThickness);
    }

    private static void DrawComposition(
        RenderTargetBitmap targetBitmap,
        Bitmap sourceBitmap,
        MinimalTemplateRenderPlan renderPlan) {
        var canvasSize = renderPlan.Layout.CanvasSize;
        var sourceSize = renderPlan.Layout.SourceImageSize;
        var frame = renderPlan.Layout.FrameThickness;
        var canvasRect = new Rect(0, 0, canvasSize.Width, canvasSize.Height);
        var sourceDestination = new Rect(frame.Left, frame.Top, sourceSize.Width, sourceSize.Height);

        using var drawingContext = targetBitmap.CreateDrawingContext();
        drawingContext.DrawRectangle(CreateBrush(OpaqueWhite), null, canvasRect);

        DrawFrameEdge(
            drawingContext,
            renderPlan.TopFrameColor,
            new Rect(0, 0, canvasSize.Width, frame.Top));
        DrawFrameEdge(
            drawingContext,
            renderPlan.LeftFrameColor,
            new Rect(0, frame.Top, frame.Left, sourceSize.Height));
        drawingContext.DrawImage(
            sourceBitmap,
            new Rect(0, 0, sourceBitmap.Size.Width, sourceBitmap.Size.Height),
            sourceDestination);
        DrawFrameEdge(
            drawingContext,
            renderPlan.RightFrameColor,
            new Rect(canvasSize.Width - frame.Right, frame.Top, frame.Right, sourceSize.Height));
        DrawFrameEdge(
            drawingContext,
            renderPlan.BottomFrameColor,
            new Rect(0, canvasSize.Height - frame.Bottom, canvasSize.Width, frame.Bottom));
    }

    private static void DrawFrameEdge(DrawingContext drawingContext, ArgbColor color, Rect rect) {
        if (rect.Width <= 0 || rect.Height <= 0) {
            return;
        }

        drawingContext.DrawRectangle(CreateBrush(color), null, rect);
    }

    private static SolidColorBrush CreateBrush(ArgbColor color) {
        return new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
    }

    private static string GetExistingInputPath(string inputPath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);

        var fullInputPath = Path.GetFullPath(inputPath);
        if (!File.Exists(fullInputPath)) {
            throw new FileNotFoundException("The input image file does not exist.", fullInputPath);
        }

        return fullInputPath;
    }

    private static string GetExistingTemplatePath(string templatePath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(templatePath);

        var fullTemplatePath = Path.GetFullPath(templatePath);
        if (!File.Exists(fullTemplatePath)) {
            throw new FileNotFoundException("The template file does not exist.", fullTemplatePath);
        }

        return fullTemplatePath;
    }

    private static string GetAvailableJpegOutputPath(string outputPath, string inputPath) {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var fullOutputPath = Path.GetFullPath(outputPath);
        if (!string.Equals(Path.GetExtension(fullOutputPath), ".jpg", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetExtension(fullOutputPath), ".jpeg", StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("Render output must use a .jpg or .jpeg extension.", nameof(outputPath));
        }

        if (string.Equals(fullOutputPath, inputPath, StringComparison.OrdinalIgnoreCase)) {
            throw new ArgumentException("The output image path must be different from the input image path.", nameof(outputPath));
        }

        var outputDirectory = Path.GetDirectoryName(fullOutputPath);
        if (string.IsNullOrWhiteSpace(outputDirectory) || !Directory.Exists(outputDirectory)) {
            throw new DirectoryNotFoundException(
                $"The output directory '{outputDirectory}' does not exist.");
        }

        if (File.Exists(fullOutputPath) || Directory.Exists(fullOutputPath)) {
            throw new IOException(
                $"The output path '{fullOutputPath}' already exists. Choose a new output path to avoid overwriting it.");
        }

        return fullOutputPath;
    }

    private static void ValidateJpegQuality(int jpegQuality) {
        if (jpegQuality is < 0 or > 100) {
            throw new ArgumentOutOfRangeException(
                nameof(jpegQuality),
                "JPEG quality must be between 0 and 100.");
        }
    }
}
