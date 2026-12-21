namespace Parergon.App.Models.Rendering;

/// <summary>
/// 规范画幅比例预设（无方向，横竖由方向策略与 EXIF 纠偏后原图比例共同决定）。
/// </summary>
public enum CropAspectPreset
{
    Original,
    Ratio16x9,
    Ratio4x3,
    Ratio3x2,
    Ratio5x4,
    Ratio1x1,
    Ratio239x100,
}

/// <summary>
/// 裁剪方向策略。
/// </summary>
public enum CropOrientationMode
{
    Auto,
    Landscape,
    Portrait,
}

/// <summary>
/// 裁剪构图审阅状态（非阻塞，不拦截预览与导出）。
/// </summary>
public enum CropReviewState
{
    None,
    AutoCentered,
    Manual,
}

/// <summary>
/// 成片画布对称补白策略。
/// </summary>
public enum CanvasAspectPadMode
{
    None,
    FollowPhotoCrop,
}

/// <summary>
/// 布局阶段实际生效的画布比例补白来源（模板自带补白优先于外装裱对称补白）。
/// </summary>
public enum CanvasPaddingAppliedSource
{
    None,
    TemplateMinimumAspect,
    OuterMatSymmetric,
}

/// <summary>
/// 纯领域整数像素矩形值类型，不依赖任何 UI 框架。
/// </summary>
public readonly record struct RasterPixelRect
{
    public RasterPixelRect(int x, int y, int width, int height)
    {
        if (x < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Pixel rectangle X must be non-negative.");
        }

        if (y < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(y), "Pixel rectangle Y must be non-negative.");
        }

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Pixel rectangle width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Pixel rectangle height must be positive.");
        }

        _ = checked(x + width);
        _ = checked(y + height);

        X      = x;
        Y      = y;
        Width  = width;
        Height = height;
    }

    public int X
    {
        get;
    }

    public int Y
    {
        get;
    }

    public int Width
    {
        get;
    }

    public int Height
    {
        get;
    }

    public RasterImageSize Size => new(Width, Height);
}

/// <summary>
/// 基于 EXIF 纠偏后整图坐标系的归一化裁剪矩形（[0, 1]）。
/// </summary>
public readonly record struct NormalizedCropRect
{
    private const double BoundEpsilon     = 1e-6;
    private const double FullFrameEpsilon = 1e-9;

    public static NormalizedCropRect FullFrame { get; } = new(0d, 0d, 1d, 1d);

    public NormalizedCropRect(double x, double y, double width, double height)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Normalized crop coordinates must be finite.");
        }

        if (x is < 0d or >= 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Normalized crop X must be in [0, 1).");
        }

        if (y is < 0d or >= 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(y), "Normalized crop Y must be in [0, 1).");
        }

        if (width <= 0d || x + width > 1d + BoundEpsilon)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Normalized crop width must be positive and within [0, 1].");
        }

        if (height <= 0d || y + height > 1d + BoundEpsilon)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Normalized crop height must be positive and within [0, 1].");
        }

        var clampedX      = CanonicalizeZero(Math.Clamp(x, 0d, 1d));
        var clampedY      = CanonicalizeZero(Math.Clamp(y, 0d, 1d));
        var clampedWidth  = CanonicalizeZero(Math.Clamp(width, 0d, 1d - clampedX));
        var clampedHeight = CanonicalizeZero(Math.Clamp(height, 0d, 1d - clampedY));
        if (clampedWidth <= 0d || clampedHeight <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Normalized crop collapsed to empty bounds.");
        }

        X      = clampedX;
        Y      = clampedY;
        Width  = clampedWidth;
        Height = clampedHeight;
    }

    public double X
    {
        get;
    }

    public double Y
    {
        get;
    }

    public double Width
    {
        get;
    }

    public double Height
    {
        get;
    }

    public bool IsFullFrame =>
        X <= FullFrameEpsilon
        && Y <= FullFrameEpsilon
        && Width >= 1d - FullFrameEpsilon
        && Height >= 1d - FullFrameEpsilon;

    /// <summary>
    /// 按与 C++ std::round 一致的 MidpointRounding.AwayFromZero 规则映射为精确整数像素矩形。
    /// </summary>
    public RasterPixelRect ToPixelRect(RasterImageSize orientedSourceSize)
    {
        if (orientedSourceSize.Width <= 0 || orientedSourceSize.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(orientedSourceSize), "Source dimensions must be positive.");
        }

        if (IsFullFrame)
        {
            return new RasterPixelRect(0, 0, orientedSourceSize.Width, orientedSourceSize.Height);
        }

        var x0 = Math.Clamp((int)Math.Round(X * orientedSourceSize.Width, MidpointRounding.AwayFromZero),
            0, orientedSourceSize.Width - 1);
        var y0 = Math.Clamp((int)Math.Round(Y * orientedSourceSize.Height, MidpointRounding.AwayFromZero),
            0, orientedSourceSize.Height - 1);
        var w = Math.Clamp((int)Math.Round(Width * orientedSourceSize.Width, MidpointRounding.AwayFromZero),
            1, orientedSourceSize.Width - x0);
        var h = Math.Clamp((int)Math.Round(Height * orientedSourceSize.Height, MidpointRounding.AwayFromZero),
            1, orientedSourceSize.Height - y0);
        return new RasterPixelRect(x0, y0, w, h);
    }

    /// <summary>
    /// 返回对齐到精确整数像素边界的归一化矩形，消除托管与原生之间的 1px 取整分裂。
    /// </summary>
    public NormalizedCropRect ToPixelAlignedNormalized(RasterImageSize orientedSourceSize)
    {
        var rect = ToPixelRect(orientedSourceSize);
        if (rect.X == 0 && rect.Y == 0
            && rect.Width == orientedSourceSize.Width
            && rect.Height == orientedSourceSize.Height)
        {
            return FullFrame;
        }

        return new NormalizedCropRect(
            (double)rect.X / orientedSourceSize.Width,
            (double)rect.Y / orientedSourceSize.Height,
            (double)rect.Width / orientedSourceSize.Width,
            (double)rect.Height / orientedSourceSize.Height);
    }

    private static double CanonicalizeZero(double value) => value == 0d ? 0d : value;
}

/// <summary>
/// 照片级裁剪与成片比例补白规格（归属 Gallery 照片编辑态，零侵入模板定义）。
/// </summary>
public sealed record PhotoCropSpec(
    CropAspectPreset Preset,
    CropOrientationMode Orientation,
    NormalizedCropRect Region,
    CropReviewState ReviewState,
    CanvasAspectPadMode CanvasPadMode)
{
    public static PhotoCropSpec None { get; } = new(
        CropAspectPreset.Original,
        CropOrientationMode.Auto,
        NormalizedCropRect.FullFrame,
        CropReviewState.None,
        CanvasAspectPadMode.None);

    public bool HasCrop => Preset != CropAspectPreset.Original || !Region.IsFullFrame;

    public bool HasCanvasPadding => CanvasPadMode != CanvasAspectPadMode.None;

    public bool IsDefault =>
        !HasCrop
        && !HasCanvasPadding
        && Orientation == CropOrientationMode.Auto
        && ReviewState == CropReviewState.None;
}
