using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Rendering;

/// <summary>Scales a finished composition for display; it never resolves fonts or layout again.</summary>
internal static class ContainerPreviewCompositionScaler
{
    public static NativeCompositionPlan Scale(NativeCompositionPlan composition, int maximumLongEdge,
        RasterImageSize sourceSize)
    {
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
        // Derive the short axis from the captured source ratio. Rounding two
        // independent edges can otherwise exceed Native's one-pixel tolerance.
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
}
