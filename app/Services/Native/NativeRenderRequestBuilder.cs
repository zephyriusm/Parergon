using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Native;

/// <summary>
/// Converts a Managed EffectiveTemplate, image, and resolved metadata into a
/// current-version Native request. Managed resolves all InfoBar Grid, clipping, and
/// LogoRegistry resources; Native receives only final physical content bounds
/// and resolved resources.
/// </summary>
public sealed class NativeRenderRequestBuilder
{
    private readonly InfoBarPlanBuilder _infoBarPlanBuilder;
    private readonly TemplateGeometryResolver _templateGeometryResolver;
    private readonly VisualScaleResolver _visualScaleResolver;
    private readonly ApplicationConfigurationService? _configuration;

    public NativeRenderRequestBuilder(
        InfoBarPlanBuilder infoBarPlanBuilder,
        TemplateGeometryResolver templateGeometryResolver,
        VisualScaleResolver visualScaleResolver,
        ApplicationConfigurationService? configuration = null)
    {
        _infoBarPlanBuilder = infoBarPlanBuilder
            ?? throw new ArgumentNullException(nameof(infoBarPlanBuilder));
        _templateGeometryResolver = templateGeometryResolver
            ?? throw new ArgumentNullException(nameof(templateGeometryResolver));
        _visualScaleResolver = visualScaleResolver
            ?? throw new ArgumentNullException(nameof(visualScaleResolver));
        _configuration = configuration;
    }

    public MetadataFormattingOptions CaptureFormattingOptions() => new(
        _configuration?.Configuration.Global.CameraModelSymbols ?? false);

    public NativeRenderRequest Create(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage,
        NativeOutputImage output,
        MetadataFormattingOptions? formattingOptions = null)
    {
        return CreateWithDiagnostics(effectiveTemplate, sourceImage, output, formattingOptions).Request;
    }

    public NativeRenderRequestBuildResult CreateWithDiagnostics(
        EffectiveTemplate effectiveTemplate,
        LoadedImage sourceImage,
        NativeOutputImage output,
        MetadataFormattingOptions? formattingOptions = null)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);
        ArgumentNullException.ThrowIfNull(output);

        var compositionResult = CreatePreviewCompositionWithDiagnostics(effectiveTemplate, sourceImage, formattingOptions);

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
        LoadedImage sourceImage,
        MetadataFormattingOptions? formattingOptions = null)
    {
        ArgumentNullException.ThrowIfNull(effectiveTemplate);
        ArgumentNullException.ThrowIfNull(sourceImage);

        var planBuilder = _infoBarPlanBuilder.WithFormattingOptions(formattingOptions ?? CaptureFormattingOptions());
        var parameterOverlayIds = effectiveTemplate.Overlays
            .Where(overlay => overlay.ContentLayout == OverlayContentLayout.ParameterLines)
            .Select(overlay => $"overlay.{overlay.Id}").ToHashSet(StringComparer.Ordinal);
        var visualScale = _visualScaleResolver.Resolve(sourceImage.PixelSize);
        var measurements = effectiveTemplate.InfoBars.Where(bar => bar.Layout is not null)
            .ToDictionary(bar => bar.Id, bar => planBuilder.MeasureLabelValueContent(
                effectiveTemplate.MetadataDefaults, sourceImage.Metadata, bar, visualScale), StringComparer.Ordinal);
        var contentSizes = measurements.ToDictionary(pair => pair.Key,
            pair => (Width: pair.Value.MinimumWidthPx, Height: pair.Value.MinimumHeightPx), StringComparer.Ordinal);
        var geometry = _templateGeometryResolver.Resolve(effectiveTemplate, sourceImage.PixelSize, contentSizes);
        var infoBarBuild = planBuilder.CreateContentPlans(
            effectiveTemplate, geometry.InfoBarPlacements.Where(placement =>
                !parameterOverlayIds.Contains(placement.PlacementId) && !measurements.ContainsKey(placement.InfoBarId)).ToArray(),
            sourceImage.Metadata, visualScale);
        var measuredPlans = geometry.InfoBarPlacements.Where(placement => measurements.ContainsKey(placement.InfoBarId))
            .Select(placement => measurements[placement.InfoBarId].Arrange(placement.PlacementId, placement.Bounds));
        infoBarBuild = new InfoBarPlanBuildResult(infoBarBuild.Plans.Concat(measuredPlans).ToArray(),
            infoBarBuild.Warnings.Concat(measurements.Values.SelectMany(measurement => measurement.Warnings)).Distinct().ToArray());
        if (parameterOverlayIds.Count != 0) {
            var parameterBuild = planBuilder.CreateParameterOverlayPlans(
                effectiveTemplate, geometry, sourceImage.Metadata, visualScale);
            geometry = parameterBuild.Geometry;
            infoBarBuild = new InfoBarPlanBuildResult(
                infoBarBuild.Plans.Concat(parameterBuild.Content.Plans).ToArray(),
                infoBarBuild.Warnings.Concat(parameterBuild.Content.Warnings).Distinct().ToArray());
        }
        var photoCorners = effectiveTemplate.PhotoCorners;
        var hasPhotoCorners = photoCorners.Enabled && photoCorners.RadiusLogical > 0m;
        var composition = new NativeCompositionPlan(
            MapLayout(geometry, effectiveTemplate.Background.Mode),
            Array.AsReadOnly(infoBarBuild.Plans
                .Select(infoBar => MapInfoBar(infoBar, effectiveTemplate.Background.Mode,
                    parameterOverlayIds.Contains(infoBar.Id)))
                .ToArray()),
            MapBackground(effectiveTemplate.Background,
                TemplateGeometryResolver.RequiresContentMeasurement(effectiveTemplate)
                    || hasPhotoCorners),
            !hasPhotoCorners ? null : new NativePhotoPlan(Math.Min(
                visualScale.ResolveLogical(photoCorners.RadiusLogical),
                Math.Min(geometry.ImageBounds.Width, geometry.ImageBounds.Height) / 2d))) {
            ForegroundPalette = AutoForegroundPalette.Default,
        };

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

    private static NativeBackgroundPlan MapBackground(BackgroundSettings background, bool fillCanvas) {
        ArgumentNullException.ThrowIfNull(background);

        return new NativeBackgroundPlan(
            background.Mode switch {
                BackgroundMode.White or BackgroundMode.Black => NativeBackgroundMode.Solid,
                BackgroundMode.Blurry => NativeBackgroundMode.Image,
                _ => throw new ArgumentOutOfRangeException(nameof(background), background.Mode, null),
            },
            (double)background.Blur.Value,
            (double)background.Shadow.Value) {
            SolidColor = fillCanvas ? GetSolidBackgroundColor(background.Mode) : null,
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
        bool preserveOverlayBackground)
    {
        var solidBackgroundColor = GetSolidBackgroundColor(backgroundMode);
        return new NativeInfoBarPlan(
            infoBar.Id,
            preserveOverlayBackground ? infoBar.BackgroundColor : solidBackgroundColor ?? infoBar.BackgroundColor,
            Array.AsReadOnly(infoBar.Items.Select(MapItem).ToArray()));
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

    private static NativeInfoBarItem MapItem(ResolvedInfoBarItem item)
    {
        return item switch
        {
            ResolvedLogoInfoBarItem logo => new NativeLogoInfoBarItem(
                logo.Id,
                logo.Bounds,
                logo.ClipBounds,
                MapLogo(logo.Logo)),
            ResolvedTextInfoBarItem text => new NativeTextInfoBarItem(
                text.Id,
                text.Bounds,
                text.ClipBounds,
                text.Text,
                text.FontPath,
                text.Color,
                text.FontSizePx,
                text.FontFaceIndex,
                text.SyntheticItalic,
                text.SyntheticBold,
                text.AutoForeground,
                text.FontFallbacks),
            ResolvedConnectorInfoBarItem connector => new NativeConnectorInfoBarItem(
                connector.Id,
                connector.Bounds,
                connector.ClipBounds,
                MapConnectorRenderKind(connector.RenderKind),
                connector.Color,
                connector.Symbol,
                connector.FontPath,
                connector.FontSizePx,
                connector.FontFaceIndex,
                connector.AutoForeground),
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
                logo.IntrinsicSize.HeightPx)) {
            TintColor = logo.TintColor,
            AutoForeground = logo.AutoForeground,
            PreserveColor = logo.PreserveColor,
            BlackVariant = MapLogoVariant(logo.BlackVariant),
            WhiteVariant = MapLogoVariant(logo.WhiteVariant),
        };
    }

    private static NativeLogoResource? MapLogoVariant(LogoVariantResource? variant) {
        if (variant is not { IsAvailable: true, IntrinsicSize: { } size }) {
            return null;
        }
        return new NativeLogoResource(variant.AbsolutePath, MapLogoFormat(variant.Format),
            new NativeLogoIntrinsicSize(size.WidthPx, size.HeightPx));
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
