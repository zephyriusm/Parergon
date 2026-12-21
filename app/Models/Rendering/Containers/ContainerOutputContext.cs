namespace Parergon.App.Models.Rendering.Containers;

public enum ContainerFontSizeUnit
{
    Du,
    Pt
}

public readonly record struct ContainerFontSize(double Value, ContainerFontSizeUnit Unit);

/// <summary>
/// Captures the oriented source and target photo dimensions before layout.
/// Frame sizes, preview proxies and screen DPI do not participate in this scale.
/// </summary>
public sealed class ContainerOutputContext
{
    public ContainerOutputContext(
        RasterImageSize orientedSourceSize,
        RasterImageSize targetPhotoSize,
        double? outputPpi = null,
        NormalizedCropRect? sourceCrop = null,
        double? targetCanvasAspectRatio = null)
    {
        ValidateDimensions(orientedSourceSize, "outputContext.orientedSourceSize");
        ValidateDimensions(targetPhotoSize, "outputContext.targetPhotoSize");
        if (outputPpi is { } ppi && (!double.IsFinite(ppi) || ppi <= 0))
        {
            throw new ContainerLayoutException("outputContext.outputPpi", "Output PPI must be positive and finite.");
        }

        if (targetCanvasAspectRatio is { } canvasRatio && (!double.IsFinite(canvasRatio) || canvasRatio <= 0))
        {
            throw new ContainerLayoutException("outputContext.targetCanvasAspectRatio",
                "Target canvas aspect ratio must be positive and finite.");
        }

        NormalizedCropRect? effectiveCrop = null;
        var                 croppedSize   = orientedSourceSize;
        if (sourceCrop is { IsFullFrame: false } rawCrop)
        {
            var aligned = rawCrop.ToPixelAlignedNormalized(orientedSourceSize);
            if (!aligned.IsFullFrame)
            {
                effectiveCrop = aligned;
                croppedSize   = aligned.ToPixelRect(orientedSourceSize).Size;
            }
        }

        if (!CanRoundUniformScale(croppedSize, targetPhotoSize))
        {
            throw new ContainerLayoutException("outputContext.targetPhotoSize",
                "Target dimensions must preserve the cropped photo ratio, allowing only final nearest-pixel rounding.");
        }

        OrientedSourceSize      = orientedSourceSize;
        CroppedSourceSize       = croppedSize;
        SourceCrop              = effectiveCrop;
        TargetCanvasAspectRatio = targetCanvasAspectRatio;
        TargetPhotoSize         = targetPhotoSize;
        OutputPpi               = outputPpi;
        PixelsPerDu             = Math.Max(targetPhotoSize.Width, targetPhotoSize.Height) / 1000d;
        PhotoSizeDu             = new DuSize(targetPhotoSize.Width / PixelsPerDu, targetPhotoSize.Height / PixelsPerDu);
    }

    public RasterImageSize OrientedSourceSize
    {
        get;
    }

    public RasterImageSize CroppedSourceSize
    {
        get;
    }

    public NormalizedCropRect? SourceCrop
    {
        get;
    }

    public double? TargetCanvasAspectRatio
    {
        get;
    }

    public RasterImageSize TargetPhotoSize
    {
        get;
    }

    public double? OutputPpi
    {
        get;
    }

    public double PixelsPerDu
    {
        get;
    }

    public DuSize PhotoSizeDu
    {
        get;
    }

    public double ResolveFontSizeDu(ContainerFontSize size, string path = "fontSize")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Enum.IsDefined(size.Unit) || !double.IsFinite(size.Value) || size.Value <= 0)
        {
            throw new ContainerLayoutException(path,
                "Font size requires a positive finite value and a supported du/pt unit.");
        }

        if (size.Unit == ContainerFontSizeUnit.Du)
        {
            return size.Value;
        }

        if (OutputPpi is not { } ppi)
        {
            throw new ContainerLayoutException(path, "A participating pt font size requires an explicit output PPI.");
        }

        // Normalize factors before multiplying so an intermediate product does
        // not overflow when the final pt * PPI / 72 / k remains representable.
        var sizeExponent  = Math.ILogB(size.Value);
        var ppiExponent   = Math.ILogB(ppi);
        var scaleExponent = Math.ILogB(PixelsPerDu);
        var fraction = Math.ScaleB(size.Value, -sizeExponent) / 72d * Math.ScaleB(ppi, -ppiExponent)
                       / Math.ScaleB(PixelsPerDu, -scaleExponent);
        var resolved = Math.ScaleB(fraction, sizeExponent + ppiExponent - scaleExponent);
        if (!double.IsFinite(resolved) || resolved <= 0)
        {
            throw new ContainerLayoutException(path,
                "Resolved font size must be positive, finite and representable in du.");
        }

        return resolved;
    }

    private static void ValidateDimensions(RasterImageSize size, string path)
    {
        // A default value type can bypass RasterImageSize's constructor.
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new ContainerLayoutException(path, "Photo dimensions must be positive integers.");
        }
    }

    private static bool CanRoundUniformScale(RasterImageSize source, RasterImageSize target)
    {
        // For each axis, nearest-pixel rounding (half up) admits scales in
        // [(target - 0.5) / source, (target + 0.5) / source). The two half-open
        // intervals must overlap. Cross products are exact and fit in Int64
        // for positive Int32 dimensions, even at the supported maximum.
        var widthLower  = (2L * target.Width - 1) * source.Height;
        var widthUpper  = (2L * target.Width + 1) * source.Height;
        var heightLower = (2L * target.Height - 1) * source.Width;
        var heightUpper = (2L * target.Height + 1) * source.Width;
        return widthLower < heightUpper && heightLower < widthUpper;
    }
}
