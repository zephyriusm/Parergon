using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LogoContentAlignmentTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void Raster_measurement_handles_white_matte_and_transparent_white_artwork(
        bool transparent, bool whiteArtwork, bool jpeg)
    {
        var fixture = CreateRaster(20, 40, transparent, whiteArtwork, jpeg);
        var logo = fixture.ResolveRequired("fixture.logo");
        var original = File.ReadAllBytes(logo.AbsolutePath);

        var status = Measure(logo, out var top, out var bottom);

        Assert.Equal(0, status);
        Assert.InRange(top, 0.18d, 0.21d);
        Assert.InRange(bottom, 0.39d, 0.42d);
        Assert.Equal(original, File.ReadAllBytes(logo.AbsolutePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_sources_retain_the_complete_canvas(bool transparent)
    {
        var logo = CreateRaster(0, 0, transparent).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Colored_opaque_background_is_part_of_the_artwork()
    {
        var logo = CreateRaster(20, 40, background: SKColors.Gold).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    [Fact]
    public void Svg_measurement_keeps_white_artwork_on_a_transparent_background()
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoSvg-").FullName;
        File.WriteAllText(Path.Combine(directory, "图形.svg"),
            """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><rect x="20" y="20" width="60" height="20" fill="white"/></svg>""");
        var logo = CreateRegistry(directory, LogoFormat.Svg).ResolveRequired("fixture.logo");

        Assert.Equal(0, Measure(logo, out var top, out var bottom));
        Assert.InRange(top, 0.198d, 0.201d);
        Assert.InRange(bottom, 0.399d, 0.402d);
    }

    [Fact]
    public void Content_cache_ignores_tint_and_refreshes_when_the_source_changes()
    {
        var logo = CreateRaster(20, 40).ResolveRequired("fixture.logo");
        var reader = new LogoContentBoundsReader();
        var first = reader.Read(logo);
        Assert.Equal(new LogoVerticalContentBounds(0.2d, 0.4d), first);
        Assert.Equal(first, reader.Read(logo with
        {
            TintColor = new ArgbColor(255, 255, 255, 255),
            AutoForeground = true,
        }));

        var previousWrite = File.GetLastWriteTimeUtc(logo.AbsolutePath);
        WriteRaster(logo.AbsolutePath, 60, 80, false, false, false, SKColors.White);
        File.SetLastWriteTimeUtc(logo.AbsolutePath, previousWrite.AddSeconds(2));

        Assert.Equal(new LogoVerticalContentBounds(0.6d, 0.8d), reader.Read(logo));
    }

    [Fact]
    public void Unreadable_or_mismatched_sources_fall_back_to_canvas_center()
    {
        var logo = CreateRaster(20, 40).ResolveRequired("fixture.logo");
        var reader = new LogoContentBoundsReader();

        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with
            {
                IntrinsicSize = new LogoIntrinsicSize(50, 100)
            }));
        Assert.Equal(LogoVerticalContentBounds.Full,
            reader.Read(logo with
            {
                AbsolutePath = Path.Combine(Path.GetDirectoryName(logo.AbsolutePath)!, "missing.png")
            }));
    }

    [Theory]
    [InlineData(-1, 100d, 100d)]
    [InlineData(3, 100d, 100d)]
    [InlineData(0, 0d, 100d)]
    [InlineData(0, 100d, double.NaN)]
    public void Native_measurement_rejects_invalid_arguments(int format, double width, double height)
    {
        var status = NativeLogoMeasurementInterop.MeasureContentBounds("unused", (LogoFormat)format,
            width, height, out var top, out var bottom);

        Assert.Equal(1, status);
        Assert.Equal(0d, top);
        Assert.Equal(1d, bottom);
    }

    private static int Measure(ResolvedLogo logo, out double top, out double bottom) =>
        NativeLogoMeasurementInterop.MeasureContentBounds(logo.AbsolutePath, logo.Format,
            (double)logo.IntrinsicSize.WidthPx, (double)logo.IntrinsicSize.HeightPx, out top, out bottom);

    private static LogoRegistry CreateRaster(int top, int bottom, bool transparent = false,
        bool whiteArtwork = false, bool jpeg = false, SKColor? background = null)
    {
        var directory = Directory.CreateTempSubdirectory("ParergonLogoContent-").FullName;
        var path = Path.Combine(directory, jpeg ? "图形.jpg" : "图形.png");
        WriteRaster(path, top, bottom, transparent, whiteArtwork, jpeg,
            background ?? (transparent ? SKColors.Transparent : new SKColor(250, 250, 250)));
        return CreateRegistry(directory, jpeg ? LogoFormat.Jpeg : LogoFormat.Png);
    }

    private static void WriteRaster(string path, int top, int bottom, bool transparent,
        bool whiteArtwork, bool jpeg, SKColor background)
    {
        using var bitmap = new SKBitmap(100, 100, SKColorType.Rgba8888,
            transparent ? SKAlphaType.Unpremul : SKAlphaType.Opaque);
        bitmap.Erase(background);
        for (var y = top; y < bottom; y++)
        {
            for (var x = 20; x < 80; x++)
            {
                bitmap.SetPixel(x, y, whiteArtwork ? SKColors.White : SKColors.DarkRed);
            }
        }
        if (transparent)
        {
            // Hidden RGB and almost-transparent specks must not move the reference.
            bitmap.SetPixel(0, 99, new SKColor(0, 255, 0, 1));
        }
        using var data = bitmap.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    private static LogoRegistry CreateRegistry(string directory, LogoFormat format, bool includeSecond = false)
    {
        var file = format == LogoFormat.Svg ? "图形.svg" : format == LogoFormat.Jpeg ? "图形.jpg" : "图形.png";
        var entries = new List<object> {
            new { id = "fixture.logo", name = "Logo", variants = new { color = file } },
        };
        if (includeSecond)
        {
            entries.Add(new
            {
                id = "fixture.second",
                name = "Second",
                variants = new
                {
                    color = "second.png"
                }
            });
        }
        File.WriteAllText(Path.Combine(directory, "logos.json"), JsonSerializer.Serialize(new
        {
            version = 3,
            brands = new[] { new { id = "brand.fixture", name = "Fixture", logos = entries } },
        }));
        return new LogoRegistry(new LogoRegistryOptions(directory));
    }

}
