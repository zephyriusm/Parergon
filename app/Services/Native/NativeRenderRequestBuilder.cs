using Watermark.App.Models.Images;
using Watermark.App.Models.Logos;
using Watermark.App.Models.Native;
using Watermark.App.Models.Rendering;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Rendering;

namespace Watermark.App.Services.Native;

/// <summary>
/// Converts a Managed EffectiveTemplate, image, and resolved metadata into a
/// version-8 Native request. Managed resolves all InfoBar Grid, clipping, and
/// LogoRegistry resources; Native receives only final physical content bounds
/// and resolved resources.
/// </summary>
public sealed class NativeRenderRequestBuilder
{
    private readonly InfoBarPlanBuilder _infoBarPlanBuilder;
    private readonly TemplateGeometryResolver _templateGeometryResolver;
    private readonly VisualScaleResolver _visualScaleResolver;

    public NativeRenderRequestBuilder(
        InfoBarPlanBuilder infoBarPlanBuilder,
        TemplateGeometryResolver templateGeometryResolver,
        VisualScaleResolver visualScaleResolver)
    {
        _infoBarPlanBuilder = infoBarPlanBuilder
            ?? throw new ArgumentNullException(nameof(infoBarPlanBuilder));
        _templateGeometryResolver = templateGeometryResolver
            ?? throw new ArgumentNullException(nameof(templateGeometryResolver));
        _visualScaleResolver = visualScaleResolver
            ?? throw new ArgumentNullException(nameof(visualScaleResolver));
    }

    public NativeRenderRequest Create(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage,
        NativeOutputImage output)
    {
        return CreateWithDiagnostics(effectiveTemplate, sourceImage, output).Request;
    }

    public NativeRenderRequestBuildResult CreateWithDiagnostics(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage,
        NativeOutputImage output)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);
        ArgumentNullException.ThrowIfNull(output);

        var compositionResult = CreatePreviewCompositionWithDiagnostics(effectiveTemplate, sourceImage);

        var request = new NativeRenderRequest(
            NativeRenderContract.Version,
            new NativeInputImage(
                Path.GetFullPath(sourceImage.SourcePath),
                MapImageFormat(sourceImage.Format),
                sourceImage.PixelSize),
            NormalizeOutput(output),
            compositionResult.Composition);

        return new NativeRenderRequestBuildResult(request, compositionResult.Warnings);
    }

    /// <summary>
    /// Resolves the v8 physical composition shared by Preview and Export. It
    /// deliberately performs no output-path validation or file operation.
    /// </summary>
    public NativePreviewCompositionBuildResult CreatePreviewCompositionWithDiagnostics(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);

        var fixedLayout = effectiveTemplate.Canvas.FixedLayout;
        ResolvedTemplateGeometry geometry;
        VisualScale visualScale;
        InfoBarPlanBuildResult infoBarBuild;
        if (fixedLayout?.SourceSize is { } sourceSizeLayout) {
            visualScale = new VisualScale(SourceSizeCanvasGeometry.ResolveDesignWidth(
                sourceSizeLayout, sourceImage.PixelSize, sourceImage.LayoutReferenceSize));
            var measurement = _infoBarPlanBuilder.MeasureSourceSizeContent(
                effectiveTemplate, sourceImage.Metadata, visualScale, sourceImage.PixelSize.Height);
            geometry = SourceSizeCanvasGeometry.Resolve(effectiveTemplate, sourceImage.PixelSize,
                measurement.MinimumWidthPx, measurement.MinimumHeightPx, sourceImage.LayoutReferenceSize);
            var content = measurement.Arrange(geometry.InfoBarPlacements.Single().Bounds);
            infoBarBuild = new InfoBarPlanBuildResult(Array.AsReadOnly(new[] { content }), measurement.Warnings);
        }
        else {
            geometry = _templateGeometryResolver.Resolve(effectiveTemplate, sourceImage.PixelSize);
            visualScale = _visualScaleResolver.Resolve(
                fixedLayout is null ? sourceImage.PixelSize : geometry.CanvasSize);
            infoBarBuild = _infoBarPlanBuilder.CreateContentPlans(
                effectiveTemplate, geometry.InfoBarPlacements, sourceImage.Metadata, visualScale);
        }
        var composition = new NativeCompositionPlan(
            MapLayout(geometry, effectiveTemplate.Background.Mode),
            Array.AsReadOnly(infoBarBuild.Plans
                .Select(infoBar => MapInfoBar(infoBar, effectiveTemplate.Background.Mode,
                    fixedLayout?.InfoLayout is not null))
                .ToArray()),
            MapBackground(effectiveTemplate.Background, fixedLayout is not null),
            fixedLayout is null ? null : new NativePhotoPlan(Math.Min(
                visualScale.ResolveLogical(fixedLayout.PhotoCornerRadiusLogical),
                Math.Min(geometry.ImageBounds.Width, geometry.ImageBounds.Height) / 2d)));

        return new NativePreviewCompositionBuildResult(composition, infoBarBuild.Warnings);
    }

    private static NativeResolvedLayout MapLayout(
        ResolvedTemplateGeometry geometry,
        BackgroundMode backgroundMode)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var solidBackgroundColor = GetSolidBackgroundColor(backgroundMode);

        return new NativeResolvedLayout(
            geometry.CanvasSize,
            geometry.ImageBounds,
            new NativeResolvedFrame(
                MapSide(geometry.Top, solidBackgroundColor),
                MapSide(geometry.Right, solidBackgroundColor),
                MapSide(geometry.Bottom, solidBackgroundColor),
                MapSide(geometry.Left, solidBackgroundColor)),
            Array.AsReadOnly(geometry.Overlays.Select(MapOverlay).ToArray()));
    }

    private static NativeBackgroundPlan MapBackground(BackgroundSettings background, bool fixedCanvas) {
        ArgumentNullException.ThrowIfNull(background);

        return new NativeBackgroundPlan(
            background.Mode switch {
                BackgroundMode.White or BackgroundMode.Black => NativeBackgroundMode.Solid,
                BackgroundMode.Blurry => NativeBackgroundMode.Image,
                _ => throw new ArgumentOutOfRangeException(nameof(background), background.Mode, null),
            },
            (double)background.Blur.Value,
            (double)background.Shadow.Value) {
            SolidColor = fixedCanvas ? GetSolidBackgroundColor(background.Mode) : null,
        };
    }

    private static NativeResolvedFrameSide MapSide(
        ResolvedFrameSide side,
        ArgbColor? solidBackgroundColor)
    {
        ArgumentNullException.ThrowIfNull(side);

        return new NativeResolvedFrameSide(
            side.Type,
            side.Bounds,
            side.Type == FrameSideType.Border && solidBackgroundColor is not null
                ? solidBackgroundColor
                : side.Color,
            side.PlacementId);
    }

    private static NativeResolvedOverlay MapOverlay(ResolvedTemplateOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);

        return new NativeResolvedOverlay(
            overlay.Id,
            overlay.Bounds,
            overlay.PlacementId);
    }

    private static NativeInfoBarPlan MapInfoBar(
        ResolvedInfoBarRenderPlan infoBar,
        BackgroundMode backgroundMode,
        bool adaptiveFixedForeground)
    {
        var solidBackgroundColor = GetSolidBackgroundColor(backgroundMode);
        var foregroundColor = adaptiveFixedForeground && backgroundMode == BackgroundMode.White
            ? new ArgbColor(255, 32, 33, 36)
            : (ArgbColor?)null;
        return new NativeInfoBarPlan(
            infoBar.Id,
            solidBackgroundColor ?? infoBar.BackgroundColor,
            Array.AsReadOnly(infoBar.Items.Select(item => MapItem(item, foregroundColor)).ToArray()));
    }

    private static ArgbColor? GetSolidBackgroundColor(BackgroundMode backgroundMode)
    {
        return backgroundMode switch
        {
            BackgroundMode.White => new ArgbColor(255, 255, 255, 255),
            BackgroundMode.Black => new ArgbColor(255, 0, 0, 0),
            BackgroundMode.Blurry => null,
            _ => throw new ArgumentOutOfRangeException(nameof(backgroundMode), backgroundMode, null),
        };
    }

    private static NativeInfoBarItem MapItem(ResolvedInfoBarItem item, ArgbColor? foregroundColor)
    {
        return item switch
        {
            ResolvedLogoInfoBarItem logo => new NativeLogoInfoBarItem(
                logo.Id,
                logo.Bounds,
                logo.ClipBounds,
                MapLogo(logo.Logo) with {
                    TintColor = foregroundColor ?? logo.Logo.TintColor,
                }),
            ResolvedTextInfoBarItem text => new NativeTextInfoBarItem(
                text.Id,
                text.Bounds,
                text.ClipBounds,
                text.Text,
                text.FontPath,
                foregroundColor ?? text.Color,
                text.FontSizePx),
            ResolvedConnectorInfoBarItem connector => new NativeConnectorInfoBarItem(
                connector.Id,
                connector.Bounds,
                connector.ClipBounds,
                MapConnectorRenderKind(connector.RenderKind),
                connector.Color,
                connector.Symbol,
                connector.FontPath,
                connector.FontSizePx),
            ResolvedDividerInfoBarItem divider => new NativeDividerInfoBarItem(
                divider.Id,
                divider.Bounds,
                divider.ClipBounds,
                divider.Color),
            _ => throw new NotSupportedException(
                $"Resolved information-bar item type '{item.GetType().Name}' is not supported."),
        };
    }

    private static NativeConnectorRenderKind MapConnectorRenderKind(ConnectorRenderKind renderKind)
    {
        return renderKind switch
        {
            ConnectorRenderKind.PrimitiveVerticalLine => NativeConnectorRenderKind.PrimitiveVerticalLine,
            ConnectorRenderKind.Glyph => NativeConnectorRenderKind.Glyph,
            _ => throw new NotSupportedException($"Connector render kind '{renderKind}' is not supported."),
        };
    }

    private static NativeResolvedLogo MapLogo(ResolvedLogo logo)
    {
        ArgumentNullException.ThrowIfNull(logo);

        return new NativeResolvedLogo(
            logo.AssetId,
            logo.AbsolutePath,
            MapLogoFormat(logo.Format),
            new NativeLogoIntrinsicSize(
                logo.IntrinsicSize.WidthPx,
                logo.IntrinsicSize.HeightPx)) { TintColor = logo.TintColor };
    }

    private static NativeLogoFormat MapLogoFormat(LogoFormat format)
    {
        return format switch
        {
            LogoFormat.Png => NativeLogoFormat.Png,
            LogoFormat.Svg => NativeLogoFormat.Svg,
            LogoFormat.Jpeg => NativeLogoFormat.Jpeg,
            _ => throw new NotSupportedException($"Logo format '{format}' is not supported."),
        };
    }

    private static NativeImageFormat MapImageFormat(ImageFileFormat format)
    {
        return format switch
        {
            ImageFileFormat.Jpeg => NativeImageFormat.Jpeg,
            ImageFileFormat.Png => NativeImageFormat.Png,
            _ => throw new NotSupportedException($"Image format '{format}' is not supported."),
        };
    }

    private static NativeOutputImage NormalizeOutput(NativeOutputImage output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(output.Path);

        var fullOutputPath = Path.GetFullPath(output.Path);
        return output.Format switch
        {
            NativeImageFormat.Jpeg => new NativeOutputImage(
                ValidateExtension(fullOutputPath, ".jpg", ".jpeg"),
                NativeImageFormat.Jpeg,
                ValidateJpegQuality(output.JpegQuality ?? NativeRenderContract.DefaultJpegQuality)),
            NativeImageFormat.Png when output.JpegQuality is null => new NativeOutputImage(
                ValidateExtension(fullOutputPath, ".png"),
                NativeImageFormat.Png),
            NativeImageFormat.Png => throw new ArgumentException(
                "PNG output cannot declare JPEG quality.",
                nameof(output)),
            _ => throw new NotSupportedException(
                $"Output format '{output.Format}' is not supported."),
        };
    }

    private static string ValidateExtension(string outputPath, params string[] allowedExtensions)
    {
        var extension = Path.GetExtension(outputPath);
        if (allowedExtensions.Any(allowed =>
                string.Equals(extension, allowed, StringComparison.OrdinalIgnoreCase)))
        {
            return outputPath;
        }

        throw new ArgumentException(
            $"Output path '{outputPath}' must use one of: {string.Join(", ", allowedExtensions)}.",
            nameof(outputPath));
    }

    private static int ValidateJpegQuality(int jpegQuality)
    {
        if (jpegQuality is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(jpegQuality),
                "JPEG quality must be between 0 and 100.");
        }

        return jpegQuality;
    }
}
