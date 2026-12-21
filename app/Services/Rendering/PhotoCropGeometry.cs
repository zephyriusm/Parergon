using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// 裁剪框交互手柄方位。
/// </summary>
public enum CropCornerHandle
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>
/// 裁剪框快捷对齐方向。
/// </summary>
public enum CropAlignAxis
{
    Center,
    HorizontalCenter,
    VerticalCenter,
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>
/// 无状态裁剪几何求解器：全部计算基于 EXIF 纠偏后的纯领域像素尺寸与归一化矩形，零 UI 框架依赖。
/// </summary>
public static class PhotoCropGeometry
{
    public const double DefaultMinimumSideFraction = 0.10;

    /// <summary>
    /// 解析预设与方向策略下的有效目标宽高比（宽 / 高）。
    /// </summary>
    public static double ResolveEffectiveAspectRatio(
        RasterImageSize orientedSourceSize,
        CropAspectPreset preset,
        CropOrientationMode orientation)
    {
        ValidateSourceSize(orientedSourceSize);

        var (longPart, shortPart) = preset switch
        {
            CropAspectPreset.Original => (
                (double)Math.Max(orientedSourceSize.Width, orientedSourceSize.Height),
                (double)Math.Min(orientedSourceSize.Width, orientedSourceSize.Height)),
            CropAspectPreset.Ratio16x9 => (16d, 9d),
            CropAspectPreset.Ratio4x3 => (4d, 3d),
            CropAspectPreset.Ratio3x2 => (3d, 2d),
            CropAspectPreset.Ratio5x4 => (5d, 4d),
            CropAspectPreset.Ratio1x1 => (1d, 1d),
            CropAspectPreset.Ratio239x100 => (2.39d, 1d),
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported crop aspect preset."),
        };

        var isPortrait = orientation switch
        {
            CropOrientationMode.Auto => orientedSourceSize.Height > orientedSourceSize.Width,
            CropOrientationMode.Landscape => false,
            CropOrientationMode.Portrait => true,
            _ => throw new ArgumentOutOfRangeException(nameof(orientation), orientation, "Unsupported crop orientation."),
        };

        return isPortrait ? shortPart / longPart : longPart / shortPart;
    }

    /// <summary>
    /// 按给定预设与方向策略计算最大内接居中裁剪框。
    /// </summary>
    public static NormalizedCropRect ComputeCenteredCrop(
        RasterImageSize orientedSourceSize,
        CropAspectPreset preset,
        CropOrientationMode orientation)
    {
        ValidateSourceSize(orientedSourceSize);
        var targetRatio = ResolveEffectiveAspectRatio(orientedSourceSize, preset, orientation);
        return ComputeCenteredCropForRatio(orientedSourceSize, targetRatio);
    }

    /// <summary>
    /// 按显式目标宽高比计算最大内接居中裁剪框。
    /// </summary>
    public static NormalizedCropRect ComputeCenteredCropForRatio(
        RasterImageSize orientedSourceSize,
        double targetAspectRatio)
    {
        ValidateSourceSize(orientedSourceSize);
        if (!double.IsFinite(targetAspectRatio) || targetAspectRatio <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(targetAspectRatio), "Target aspect ratio must be positive and finite.");
        }

        var sourceRatio = (double)orientedSourceSize.Width / orientedSourceSize.Height;
        if (Math.Abs(targetAspectRatio - sourceRatio) <= 1e-6)
        {
            return NormalizedCropRect.FullFrame;
        }

        if (targetAspectRatio > sourceRatio)
        {
            var height = Math.Clamp(sourceRatio / targetAspectRatio, 1d / orientedSourceSize.Height, 1d);
            var y      = Math.Max(0d, (1d - height) * 0.5d);
            return new NormalizedCropRect(0d, y, 1d, height);
        }
        else
        {
            var width = Math.Clamp(targetAspectRatio / sourceRatio, 1d / orientedSourceSize.Width, 1d);
            var x     = Math.Max(0d, (1d - width) * 0.5d);
            return new NormalizedCropRect(x, 0d, width, 1d);
        }
    }

    /// <summary>
    /// 计算裁剪后的精确整数像素尺寸。
    /// </summary>
    public static RasterImageSize ComputeCroppedPixelSize(
        RasterImageSize orientedSourceSize,
        NormalizedCropRect region)
    {
        return region.ToPixelRect(orientedSourceSize).Size;
    }

    /// <summary>
    /// 在整图 [0, 1] 边界内平移裁剪框，保持尺寸不变。
    /// </summary>
    public static NormalizedCropRect Translate(NormalizedCropRect region, double deltaX, double deltaY)
    {
        if (!double.IsFinite(deltaX) || !double.IsFinite(deltaY))
        {
            throw new ArgumentOutOfRangeException(nameof(deltaX), "Translation deltas must be finite.");
        }

        var x = Math.Clamp(region.X + deltaX, 0d, Math.Max(0d, 1d - region.Width));
        var y = Math.Clamp(region.Y + deltaY, 0d, Math.Max(0d, 1d - region.Height));
        return new NormalizedCropRect(x, y, region.Width, region.Height);
    }

    /// <summary>
    /// 锁定物理宽高比拖拽四角或四边手柄缩放裁剪框，绝不打破锁定比例或越出 [0, 1] 边界。
    /// </summary>
    public static NormalizedCropRect ResizeCornerLocked(
        NormalizedCropRect region,
        RasterImageSize orientedSourceSize,
        double lockedAspectRatio,
        CropCornerHandle handle,
        double pointerX,
        double pointerY,
        double minimumSideFraction = DefaultMinimumSideFraction)
    {
        ValidateSourceSize(orientedSourceSize);
        if (!double.IsFinite(lockedAspectRatio) || lockedAspectRatio <= 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(lockedAspectRatio), "Locked aspect ratio must be positive and finite.");
        }

        if (!double.IsFinite(pointerX) || !double.IsFinite(pointerY))
        {
            throw new ArgumentOutOfRangeException(nameof(pointerX), "Pointer coordinates must be finite.");
        }

        var clampedPointerX = Math.Clamp(pointerX, 0d, 1d);
        var clampedPointerY = Math.Clamp(pointerY, 0d, 1d);
        var normRatio       = lockedAspectRatio * orientedSourceSize.Height / orientedSourceSize.Width;

        // 最小宽度（归一化）同时满足原图比例下限与物理像素 >= 1x1 约束。
        var maxFit    = ComputeCenteredCropForRatio(orientedSourceSize, lockedAspectRatio);
        var minScale  = Math.Clamp(minimumSideFraction, 0d, 1d);
        var minWidth  = Math.Max(maxFit.Width * minScale, Math.Max(1d / orientedSourceSize.Width, normRatio / orientedSourceSize.Height));
        minWidth      = Math.Min(minWidth, maxFit.Width);

        var left   = region.X;
        var top    = region.Y;
        var right  = region.X + region.Width;
        var bottom = region.Y + region.Height;
        var cx     = (left + right) * 0.5d;
        var cy     = (top + bottom) * 0.5d;

        double maxWidth;
        double desiredWidth;
        double newX;
        double newY;

        switch (handle)
        {
            case CropCornerHandle.TopLeft:
                maxWidth     = Math.Min(right, bottom * normRatio);
                desiredWidth = Math.Max(right - clampedPointerX, (bottom - clampedPointerY) * normRatio);
                desiredWidth = Math.Clamp(desiredWidth, Math.Min(minWidth, maxWidth), maxWidth);
                newX         = right - desiredWidth;
                newY         = bottom - desiredWidth / normRatio;
                break;

            case CropCornerHandle.TopRight:
                maxWidth     = Math.Min(1d - left, bottom * normRatio);
                desiredWidth = Math.Max(clampedPointerX - left, (bottom - clampedPointerY) * normRatio);
                desiredWidth = Math.Clamp(desiredWidth, Math.Min(minWidth, maxWidth), maxWidth);
                newX         = left;
                newY         = bottom - desiredWidth / normRatio;
                break;

            case CropCornerHandle.BottomLeft:
                maxWidth     = Math.Min(right, (1d - top) * normRatio);
                desiredWidth = Math.Max(right - clampedPointerX, (clampedPointerY - top) * normRatio);
                desiredWidth = Math.Clamp(desiredWidth, Math.Min(minWidth, maxWidth), maxWidth);
                newX         = right - desiredWidth;
                newY         = top;
                break;

            case CropCornerHandle.BottomRight:
                maxWidth     = Math.Min(1d - left, (1d - top) * normRatio);
                desiredWidth = Math.Max(clampedPointerX - left, (clampedPointerY - top) * normRatio);
                desiredWidth = Math.Clamp(desiredWidth, Math.Min(minWidth, maxWidth), maxWidth);
                newX         = left;
                newY         = top;
                break;

            case CropCornerHandle.Left:
            {
                var maxH = 2d * Math.Min(cy, 1d - cy);
                maxWidth     = Math.Min(right, maxH * normRatio);
                desiredWidth = Math.Clamp(right - clampedPointerX, Math.Min(minWidth, maxWidth), maxWidth);
                var newH     = desiredWidth / normRatio;
                newX         = right - desiredWidth;
                newY         = Math.Clamp(cy - newH * 0.5d, 0d, Math.Max(0d, 1d - newH));
                break;
            }

            case CropCornerHandle.Right:
            {
                var maxH = 2d * Math.Min(cy, 1d - cy);
                maxWidth     = Math.Min(1d - left, maxH * normRatio);
                desiredWidth = Math.Clamp(clampedPointerX - left, Math.Min(minWidth, maxWidth), maxWidth);
                var newH     = desiredWidth / normRatio;
                newX         = left;
                newY         = Math.Clamp(cy - newH * 0.5d, 0d, Math.Max(0d, 1d - newH));
                break;
            }

            case CropCornerHandle.Top:
            {
                var maxW = 2d * Math.Min(cx, 1d - cx);
                maxWidth     = Math.Min(maxW, bottom * normRatio);
                desiredWidth = Math.Clamp((bottom - clampedPointerY) * normRatio, Math.Min(minWidth, maxWidth), maxWidth);
                var newH     = desiredWidth / normRatio;
                newX         = Math.Clamp(cx - desiredWidth * 0.5d, 0d, Math.Max(0d, 1d - desiredWidth));
                newY         = bottom - newH;
                break;
            }

            case CropCornerHandle.Bottom:
            {
                var maxW = 2d * Math.Min(cx, 1d - cx);
                maxWidth     = Math.Min(maxW, (1d - top) * normRatio);
                desiredWidth = Math.Clamp((clampedPointerY - top) * normRatio, Math.Min(minWidth, maxWidth), maxWidth);
                var newH     = desiredWidth / normRatio;
                newX         = Math.Clamp(cx - desiredWidth * 0.5d, 0d, Math.Max(0d, 1d - desiredWidth));
                newY         = top;
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(handle), handle, "Unsupported crop handle.");
        }

        var finalWidth  = Math.Clamp(desiredWidth, 1d / orientedSourceSize.Width, 1d);
        var finalHeight = Math.Clamp(finalWidth / normRatio, 1d / orientedSourceSize.Height, 1d);
        newX = Math.Clamp(newX, 0d, Math.Max(0d, 1d - finalWidth));
        newY = Math.Clamp(newY, 0d, Math.Max(0d, 1d - finalHeight));
        return new NormalizedCropRect(newX, newY, finalWidth, finalHeight);
    }

    /// <summary>
    /// 按指定轴向快捷对齐裁剪框。
    /// </summary>
    public static NormalizedCropRect AlignAxis(NormalizedCropRect region, CropAlignAxis axis)
    {
        var maxX = Math.Max(0d, 1d - region.Width);
        var maxY = Math.Max(0d, 1d - region.Height);
        return axis switch
        {
            CropAlignAxis.Center => new NormalizedCropRect(maxX * 0.5d, maxY * 0.5d, region.Width, region.Height),
            CropAlignAxis.HorizontalCenter => new NormalizedCropRect(maxX * 0.5d, region.Y, region.Width, region.Height),
            CropAlignAxis.VerticalCenter => new NormalizedCropRect(region.X, maxY * 0.5d, region.Width, region.Height),
            CropAlignAxis.Left => new NormalizedCropRect(0d, region.Y, region.Width, region.Height),
            CropAlignAxis.Right => new NormalizedCropRect(maxX, region.Y, region.Width, region.Height),
            CropAlignAxis.Top => new NormalizedCropRect(region.X, 0d, region.Width, region.Height),
            CropAlignAxis.Bottom => new NormalizedCropRect(region.X, maxY, region.Width, region.Height),
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "Unsupported crop alignment axis."),
        };
    }

    private static void ValidateSourceSize(RasterImageSize size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Oriented source dimensions must be positive.");
        }
    }
}
