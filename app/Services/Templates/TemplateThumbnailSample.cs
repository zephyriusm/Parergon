using System.Runtime.InteropServices;
using Watermark.App.Models.Images;
using Watermark.App.Models.Rendering;

namespace Watermark.App.Services.Templates;

/// <summary>
/// An application-owned, deterministic landscape and metadata sample. Nothing
/// is decoded from disk, and no user's photograph or metadata enters a card.
/// </summary>
public static class TemplateThumbnailSample {
    public const string Version = "sample-v2";

    internal const int Width = 768;
    internal const int Height = 512;
    private static readonly byte[] Pixels = CreatePixels();

    internal static LoadedImage Image { get; } = new(
        "template-thumbnail-sample",
        ImageFileFormat.Png,
        new RasterImageSize(Width, Height),
        null,
        new ImageMetadata {
            CameraMake = "NIKON CORPORATION",
            CameraModel = "Nikon Z 8",
            LensMake = "NIKON",
            LensModel = "NIKKOR Z 24-70mm f/2.8 S",
            FocalLengthMillimeters = 35,
            FocalLength35Millimeters = 35,
            Aperture = 2.8,
            ShutterSpeedSeconds = 1m / 250m,
            Iso = 100,
            DateTimeOriginal = new DateTime(2025, 4, 12, 18, 20, 0, DateTimeKind.Unspecified),
            Orientation = 1,
        });

    internal static T WithPinnedPixels<T>(Func<IntPtr, ulong, T> render) {
        ArgumentNullException.ThrowIfNull(render);
        var pixelsPin = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
        try {
            return render(pixelsPin.AddrOfPinnedObject(), checked((ulong)Pixels.Length));
        }
        finally {
            pixelsPin.Free();
        }
    }

    private static byte[] CreatePixels() {
        var pixels = new byte[Width * Height * 3];
        // Piecewise silhouettes keep the scene recognizable even on a small
        // card; warm sky and cool water expose both light and dark frames.
        (double X, double Y)[] distantRidge = [
            (0, 0.53), (0.11, 0.43), (0.18, 0.48), (0.33, 0.28),
            (0.47, 0.47), (0.56, 0.39), (0.68, 0.50), (0.83, 0.38), (1, 0.50),
        ];
        (double X, double Y)[] nearRidge = [
            (0, 0.50), (0.14, 0.57), (0.29, 0.61), (0.44, 0.62),
            (0.61, 0.60), (0.79, 0.54), (0.92, 0.47), (1, 0.52),
        ];
        for (var x = 0; x < Width; x++) {
            var u = x / (double)(Width - 1);
            var distantTop = InterpolateRidge(distantRidge, u);
            var nearTop = InterpolateRidge(nearRidge, u);
            for (var y = 0; y < Height; y++) {
                var v = y / (double)(Height - 1);
                var color = Sky(u, v);
                if (v >= distantTop) {
                    var shade = 0.5 + (0.5 * Math.Sin((u * 19) + (v * 8)));
                    color = Blend(new Rgb(72, 91, 112), new Rgb(123, 130, 142), shade);
                    var snowLine = 0.375 + (0.015 * Math.Sin(u * 78));
                    if (u is > 0.24 and < 0.42 && v < snowLine) {
                        color = Blend(new Rgb(189, 192, 192), new Rgb(233, 220, 207), shade);
                    }
                }
                if (v >= nearTop) {
                    color = Blend(new Rgb(42, 70, 82), new Rgb(58, 87, 94), (v - nearTop) * 3);
                }
                if (v >= 0.635) {
                    color = Lake(u, v);
                }
                var foregroundTop = 0.98 - (0.17 * Math.Pow(Math.Abs(u - 0.56) * 1.9, 2));
                if (v >= foregroundTop) {
                    color = Blend(new Rgb(24, 47, 53), new Rgb(38, 63, 66), u);
                }
                var offset = ((y * Width) + x) * 3;
                pixels[offset] = Channel(color.R);
                pixels[offset + 1] = Channel(color.G);
                pixels[offset + 2] = Channel(color.B);
            }
        }
        return pixels;
    }

    private static Rgb Sky(double x, double y) {
        var color = Blend(new Rgb(83, 111, 143), new Rgb(242, 185, 144), y / 0.62);
        var dx = (x - 0.74) * Width / Height;
        var dy = y - 0.245;
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        color = Blend(color, new Rgb(253, 219, 172), Math.Clamp((0.23 - distance) / 0.23, 0, 1) * 0.3);
        return Blend(color, new Rgb(255, 234, 189), Math.Clamp((0.048 - distance) * Height, 0, 1));
    }

    private static Rgb Lake(double x, double y) {
        var depth = (y - 0.635) / 0.365;
        var color = Blend(new Rgb(137, 156, 159), new Rgb(48, 87, 102), depth);
        var ripple = Math.Sin((y * 720) + (Math.Sin(x * 17) * 1.5));
        var reflectionWidth = 0.025 + (depth * 0.11);
        var reflection = Math.Max(0, 1 - (Math.Abs(x - 0.74) / reflectionWidth));
        color = Blend(color, new Rgb(244, 198, 152), reflection * (0.3 + (0.3 * ripple)));
        return Blend(color, new Rgb(196, 206, 201), Math.Max(0, ripple) * 0.07);
    }

    private static double InterpolateRidge((double X, double Y)[] ridge, double x) {
        for (var index = 1; index < ridge.Length; index++) {
            if (x <= ridge[index].X) {
                var start = ridge[index - 1];
                var end = ridge[index];
                return start.Y + ((end.Y - start.Y) * (x - start.X) / (end.X - start.X));
            }
        }
        return ridge[^1].Y;
    }

    private static Rgb Blend(Rgb first, Rgb second, double amount) {
        amount = Math.Clamp(amount, 0, 1);
        return new Rgb(
            first.R + ((second.R - first.R) * amount),
            first.G + ((second.G - first.G) * amount),
            first.B + ((second.B - first.B) * amount));
    }

    private static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);

    private readonly record struct Rgb(double R, double G, double B);
}
