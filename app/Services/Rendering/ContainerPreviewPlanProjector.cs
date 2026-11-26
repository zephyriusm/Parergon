using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// 单次投影器：从权威 <see cref="ContainerNativePlan"/> 直接投影到全画布显示尺寸或真实物理视口，
/// 消除中间二次缩放与整数取整累加误差。
/// </summary>
internal static class ContainerPreviewPlanProjector
{
    internal const int    MaxViewportEdgePx = 4096;
    internal const long   MaxViewportPixels = 16_000_000L;
    internal const double MaxPreviewPxPerDu = 64.0;

    internal sealed record ViewportProjection(
        NativeCompositionPlan Composition,
        DuRect ActualViewportDu,
        RasterImageSize OutputSize,
        RasterImageSize RequiredPhotoSize);

    public static NativeCompositionPlan ProjectFullCanvas(ContainerNativePlan plan, int maximumLongEdge,
        RasterImageSize proxySize)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return ProjectFullCanvas(plan.Composition, maximumLongEdge, proxySize);
    }

    public static NativeCompositionPlan ProjectFullCanvas(NativeCompositionPlan composition, int maximumLongEdge,
        RasterImageSize sourceSize)
    {
        ArgumentNullException.ThrowIfNull(composition);
        var size     = composition.Layout.CanvasSize;
        var longEdge = Math.Max(size.Width, size.Height);
        if (maximumLongEdge <= 0 || longEdge <= maximumLongEdge)
        {
            return composition;
        }

        var scale = (double)maximumLongEdge / longEdge;
        var canvas = new RasterImageSize(Math.Max(1, (int)Math.Round(size.Width * scale)),
            Math.Max(1, (int)Math.Round(size.Height * scale)));
        var frame         = composition.Layout.Frame;
        var originalPhoto = composition.Layout.ImageBounds;
        var photoWidth    = Math.Min(canvas.Width, (int)Math.Round(originalPhoto.Width * scale));
        var photoHeight   = Math.Min(canvas.Height, (int)Math.Round(originalPhoto.Height * scale));
        // 根据源图宽高比推算短边，避免双边独立取整超出 Native 的 1px 容差。
        if (sourceSize.Width >= sourceSize.Height)
        {
            photoHeight = (int)Math.Round(photoWidth * (double)sourceSize.Height / sourceSize.Width);
            if (photoHeight > canvas.Height)
            {
                photoHeight = canvas.Height;
                photoWidth  = (int)Math.Round(photoHeight * (double)sourceSize.Width / sourceSize.Height);
            }
        }
        else
        {
            photoWidth = (int)Math.Round(photoHeight * (double)sourceSize.Width / sourceSize.Height);
            if (photoWidth > canvas.Width)
            {
                photoWidth  = canvas.Width;
                photoHeight = (int)Math.Round(photoWidth * (double)sourceSize.Height / sourceSize.Width);
            }
        }

        if (photoWidth == 0 || photoHeight == 0)
        {
            throw new InvalidOperationException("The display preview is too small to represent the photo bounds.");
        }

        var photoBounds = new PixelRect(
            Math.Clamp((int)Math.Round(originalPhoto.X * scale), 0, canvas.Width - photoWidth),
            Math.Clamp((int)Math.Round(originalPhoto.Y * scale), 0, canvas.Height - photoHeight), photoWidth,
            photoHeight);
        var layout = new NativeResolvedLayout(canvas, photoBounds,
            new NativeResolvedFrame(Side(frame.Top), Side(frame.Right), Side(frame.Bottom), Side(frame.Left)),
            composition.Layout.Overlays.Select(overlay => overlay with { Bounds = Pixel(overlay.Bounds) }).ToArray());
        var bars = composition.InfoBarPlacements.Select(bar => bar with
            {
                Items = bar.Items.Select(Item).Where(item => !IsSubPixelLogo(item)).ToArray(),
            })
            .ToArray();
        return new NativeCompositionPlan(layout, bars, composition.Background,
            composition.Photo is { } photo
                ? photo with
                {
                    CornerRadiusPx = Math.Min(photo.CornerRadiusPx * scale,
                        Math.Min(photoBounds.Width, photoBounds.Height) / 2d),
                }
                : null) { ForegroundPalette = composition.ForegroundPalette, };

        PixelRect Pixel(PixelRect rect)
        {
            var x      = Edge(rect.X, true);
            var y      = Edge(rect.Y, false);
            var right  = Math.Max(x, Edge(rect.X + rect.Width, true));
            var bottom = Math.Max(y, Edge(rect.Y + rect.Height, false));
            return new PixelRect(x, y, right - x, bottom - y);
        }

        int Edge(int value, bool horizontal)
        {
            var start  = horizontal ? originalPhoto.X : originalPhoto.Y;
            var length = horizontal ? originalPhoto.Width : originalPhoto.Height;
            if (value == start)
            {
                return horizontal ? photoBounds.X : photoBounds.Y;
            }

            if (value == start + length)
            {
                return horizontal ? photoBounds.X + photoBounds.Width : photoBounds.Y + photoBounds.Height;
            }

            return Math.Clamp((int)Math.Round(value * scale), 0, horizontal ? canvas.Width : canvas.Height);
        }

        ContentPixelRect Content(ContentPixelRect rect) =>
            new(rect.X * scale, rect.Y * scale, rect.Width * scale, rect.Height * scale);

        NativeResolvedFrameSide Side(NativeResolvedFrameSide side)
        {
            if (side.Type == FrameSideType.None)
            {
                return side;
            }

            var bounds = Pixel(side.Bounds);
            if (side.Type == FrameSideType.Border && (bounds.Width == 0 || bounds.Height == 0))
            {
                return new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
            }

            return side with { Bounds = bounds };
        }

        static bool IsSubPixelLogo(NativeInfoBarItem item) => item is NativeLogoInfoBarItem logo &&
                                                               (Math.Round(logo.Bounds.Width) < 1 ||
                                                                Math.Round(logo.Bounds.Height) < 1);

        NativeInfoBarItem Item(NativeInfoBarItem item) => item switch
        {
            NativeTextInfoBarItem text => text with
            {
                Bounds = Content(text.Bounds),
                ClipBounds = Content(text.ClipBounds),
                FontSizePx = text.FontSizePx * scale,
            },
            NativeLogoInfoBarItem logo => logo with
            {
                Bounds = Content(logo.Bounds), ClipBounds = Content(logo.ClipBounds)
            },
            NativeDividerInfoBarItem divider => divider with
            {
                Bounds = Content(divider.Bounds),
                ClipBounds = Content(divider.ClipBounds),
                Decoration = divider.Decoration is { } decoration
                    ? decoration with
                    {
                        CornerRadiusPx = decoration.CornerRadiusPx * scale,
                        StrokeWidthPx = decoration.StrokeWidthPx * scale,
                    }
                    : null,
            },
            NativeConnectorInfoBarItem connector => connector with
            {
                Bounds = Content(connector.Bounds),
                ClipBounds = Content(connector.ClipBounds),
                FontSizePx = connector.FontSizePx * scale,
            },
            _ => throw new InvalidOperationException("Unsupported container paint item."),
        };
    }

    public static ViewportProjection ProjectViewport(ContainerNativePlan plan, PreviewRenderTarget.Viewport target)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(target);

        var canvasDu = plan.Layout.Canvas;
        var regionDu = target.RegionDu.Intersect(canvasDu);
        if (!regionDu.HasArea)
        {
            regionDu = canvasDu;
        }

        var (maxW, maxH) = ClampPhysicalBounds(target.MaxPhysicalSize);
        var idealPxPerDu = Math.Min(Math.Min(maxW / regionDu.Width, maxH / regionDu.Height), MaxPreviewPxPerDu);
        idealPxPerDu = Math.Max(idealPxPerDu, 1e-4);

        var outputWidth  = Math.Clamp((int)Math.Round(regionDu.Width * idealPxPerDu), 1, maxW);
        var outputHeight = Math.Clamp((int)Math.Round(regionDu.Height * idealPxPerDu), 1, maxH);
        var outputSize   = new RasterImageSize(outputWidth, outputHeight);

        // 选择严格不裁剪 regionDu 任何边缘的最大等比像素密度，并使目标居中对齐。
        var pxPerDu        = Math.Min(outputWidth / regionDu.Width, outputHeight / regionDu.Height);
        var actualWidthDu  = outputWidth / pxPerDu;
        var actualHeightDu = outputHeight / pxPerDu;
        var actualXDu      = regionDu.X - (actualWidthDu - regionDu.Width) / 2d;
        var actualYDu      = regionDu.Y - (actualHeightDu - regionDu.Height) / 2d;
        var actualViewport = new DuRect(actualXDu, actualYDu, actualWidthDu, actualHeightDu);

        var k0              = plan.OutputContext.PixelsPerDu;
        var lengthScale     = pxPerDu / k0;
        var virtualCanvasW  = canvasDu.Width * pxPerDu;
        var virtualCanvasH  = canvasDu.Height * pxPerDu;
        var photoDu         = plan.Layout.Photo;
        var photoBoundsPx   = new ContentPixelRect(
            (photoDu.X - canvasDu.X) * pxPerDu,
            (photoDu.Y - canvasDu.Y) * pxPerDu,
            photoDu.Width * pxPerDu,
            photoDu.Height * pxPerDu);
        var originXPx = (actualViewport.X - canvasDu.X) * pxPerDu;
        var originYPx = (actualViewport.Y - canvasDu.Y) * pxPerDu;

        var viewport = new NativeRenderViewport(
            virtualCanvasW,
            virtualCanvasH,
            photoBoundsPx,
            originXPx,
            originYPx,
            outputSize,
            ShadowRadiusScale: lengthScale);

        var composition   = plan.Composition;
        var originalFrame = composition.Layout.Frame;
        var originalPhoto = composition.Layout.ImageBounds;
        var projectedPhotoInViewport = new ContentPixelRect(
            photoBoundsPx.X - originXPx,
            photoBoundsPx.Y - originYPx,
            photoBoundsPx.Width,
            photoBoundsPx.Height);

        var frame = new NativeResolvedFrame(
            ProjectFrameSide(originalFrame.Top),
            ProjectFrameSide(originalFrame.Right),
            ProjectFrameSide(originalFrame.Bottom),
            ProjectFrameSide(originalFrame.Left));

        var projectedBars = new List<NativeInfoBarPlan>(composition.InfoBarPlacements.Count);
        foreach (var bar in composition.InfoBarPlacements)
        {
            var items = new List<NativeInfoBarItem>(bar.Items.Count);
            foreach (var item in bar.Items)
            {
                var projected = ProjectItem(item);
                if (IsVisibleInViewport(projected.ClipBounds, outputSize) && !IsSubPixelLogo(projected))
                {
                    items.Add(projected);
                }
            }

            if (items.Count > 0)
            {
                projectedBars.Add(bar with { Items = items });
            }
        }

        var canvasRect = new PixelRect(0, 0, outputSize.Width, outputSize.Height);
        var overlays = projectedBars.Count == 0
            ? Array.Empty<NativeResolvedOverlay>()
            : [new NativeResolvedOverlay(projectedBars[0].Id, canvasRect, projectedBars[0].Id)];

        var layout = new NativeResolvedLayout(outputSize, new PixelRect(0, 0, 1, 1), frame, overlays);
        var projectedPhoto = composition.Photo is { } photo
            ? photo with
            {
                CornerRadiusPx = Math.Min(photo.CornerRadiusPx * lengthScale,
                    Math.Min(photoBoundsPx.Width, photoBoundsPx.Height) / 2d),
            }
            : null;

        var projectedComposition = new NativeCompositionPlan(layout, projectedBars, composition.Background,
            projectedPhoto)
        {
            ForegroundPalette = composition.ForegroundPalette,
            Viewport          = viewport,
        };

        var intersectsPhoto = projectedPhotoInViewport.X < outputWidth
                              && projectedPhotoInViewport.Y < outputHeight
                              && projectedPhotoInViewport.X + projectedPhotoInViewport.Width > 0
                              && projectedPhotoInViewport.Y + projectedPhotoInViewport.Height > 0;
        var requiredPhotoSize = intersectsPhoto
            ? new RasterImageSize(
                Math.Max(1, (int)Math.Ceiling(photoBoundsPx.Width)),
                Math.Max(1, (int)Math.Ceiling(photoBoundsPx.Height)))
            : new RasterImageSize(0, 0);

        return new ViewportProjection(projectedComposition, actualViewport, outputSize, requiredPhotoSize);

        ContentPixelRect ProjectRect(ContentPixelRect rect) => new(
            rect.X * lengthScale - originXPx,
            rect.Y * lengthScale - originYPx,
            rect.Width * lengthScale,
            rect.Height * lengthScale);

        NativeInfoBarItem ProjectItem(NativeInfoBarItem item) => item switch
        {
            NativeTextInfoBarItem text => text with
            {
                Bounds     = ProjectRect(text.Bounds),
                ClipBounds = ProjectRect(text.ClipBounds),
                FontSizePx = text.FontSizePx * lengthScale,
            },
            NativeLogoInfoBarItem logo => logo with
            {
                Bounds     = ProjectRect(logo.Bounds),
                ClipBounds = ProjectRect(logo.ClipBounds),
            },
            NativeDividerInfoBarItem divider => divider with
            {
                Bounds     = ProjectRect(divider.Bounds),
                ClipBounds = ProjectRect(divider.ClipBounds),
                Decoration = divider.Decoration is { } decoration
                    ? decoration with
                    {
                        CornerRadiusPx = decoration.CornerRadiusPx * lengthScale,
                        StrokeWidthPx  = decoration.StrokeWidthPx * lengthScale,
                    }
                    : null,
            },
            NativeConnectorInfoBarItem connector => connector with
            {
                Bounds     = ProjectRect(connector.Bounds),
                ClipBounds = ProjectRect(connector.ClipBounds),
                FontSizePx = connector.FontSizePx * lengthScale,
            },
            _ => throw new InvalidOperationException("Unsupported container paint item."),
        };

        NativeResolvedFrameSide ProjectFrameSide(NativeResolvedFrameSide side)
        {
            if (side.Type != FrameSideType.Border)
            {
                return new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
            }

            var x1     = ProjectFrameEdge(side.Bounds.X, true);
            var y1     = ProjectFrameEdge(side.Bounds.Y, false);
            var x2     = ProjectFrameEdge(side.Bounds.X + side.Bounds.Width, true);
            var y2     = ProjectFrameEdge(side.Bounds.Y + side.Bounds.Height, false);
            var left   = Math.Clamp(Math.Min(x1, x2), 0, outputWidth);
            var top    = Math.Clamp(Math.Min(y1, y2), 0, outputHeight);
            var right  = Math.Clamp(Math.Max(x1, x2), left, outputWidth);
            var bottom = Math.Clamp(Math.Max(y1, y2), top, outputHeight);
            if (right <= left || bottom <= top)
            {
                return new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
            }

            return side with { Bounds = new PixelRect(left, top, right - left, bottom - top) };
        }

        int ProjectFrameEdge(int value, bool horizontal)
        {
            var start  = horizontal ? originalPhoto.X : originalPhoto.Y;
            var length = horizontal ? originalPhoto.Width : originalPhoto.Height;
            if (value == start)
            {
                return (int)Math.Round(horizontal ? projectedPhotoInViewport.X : projectedPhotoInViewport.Y);
            }

            if (value == start + length)
            {
                return (int)Math.Round(horizontal
                    ? projectedPhotoInViewport.X + projectedPhotoInViewport.Width
                    : projectedPhotoInViewport.Y + projectedPhotoInViewport.Height);
            }

            var origin = horizontal ? originXPx : originYPx;
            return (int)Math.Round(value * lengthScale - origin);
        }

        static bool IsVisibleInViewport(ContentPixelRect clip, RasterImageSize size)
        {
            var left   = Math.Max(0d, clip.X);
            var top    = Math.Max(0d, clip.Y);
            var right  = Math.Min(size.Width, clip.X + clip.Width);
            var bottom = Math.Min(size.Height, clip.Y + clip.Height);
            return right > left && bottom > top;
        }

        static bool IsSubPixelLogo(NativeInfoBarItem item) =>
            item is NativeLogoInfoBarItem logo
            && (Math.Round(logo.Bounds.Width) < 1 || Math.Round(logo.Bounds.Height) < 1);
    }

    private static (int Width, int Height) ClampPhysicalBounds(RasterImageSize requested)
    {
        var width  = Math.Clamp(requested.Width, 1, MaxViewportEdgePx);
        var height = Math.Clamp(requested.Height, 1, MaxViewportEdgePx);
        var pixels = (long)width * height;
        if (pixels > MaxViewportPixels)
        {
            var factor = Math.Sqrt((double)MaxViewportPixels / pixels);
            width  = Math.Max(1, (int)Math.Floor(width * factor));
            height = Math.Max(1, (int)Math.Floor(height * factor));
        }

        return (width, height);
    }
}
