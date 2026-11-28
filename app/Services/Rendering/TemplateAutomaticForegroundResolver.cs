using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Rendering;

/// <summary>Scores declared reference boxes before any container decoration or content is painted.</summary>
internal static class TemplateAutomaticForegroundResolver
{
    internal const          int       ContrastSampleLongEdge = 256;
    private static readonly ArgbColor Dark                   = PerceptualColor.DefaultDarkForeground;
    private static readonly ArgbColor Light                  = PerceptualColor.DefaultLightForeground;
    private static readonly double    DarkY                  = PerceptualColor.ComputeApcaLuminance(Dark);
    private static readonly double    LightY                 = PerceptualColor.ComputeApcaLuminance(Light);

    public static ContainerPaintDocument Resolve(TemplateEvaluationResult evaluated, ContainerNativePlan plan,
        LoadedImage source, ContainerNativeRenderer renderer, CancellationToken cancellationToken,
        int? previewLongEdgeHint = null)
    {
        using var        timing              = PreviewTimingOperation.MeasureCurrent("auto_contrast");
        var              preferredProxyLevel = previewLongEdgeHint is > 0
            ? renderer.SelectProxyLevel(plan, previewLongEdgeHint.Value)
            : (PreviewProxyLevel?)null;
        var              document               = evaluated.Document;
        var              colors                 = new Dictionary<string, ArgbColor>(StringComparer.Ordinal);
        var              decorationStrokeColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal);
        var              references             = new Dictionary<string, ArgbColor>(StringComparer.Ordinal);
        WriteableBitmap? photo                  = null;
        WriteableBitmap? background             = null;
        try
        {
            ArgbColor ResolveColor(TemplateAutomaticForeground request)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var placement = plan.Layout.Placements.Single(item => item.Id == request.InfoBarId);
                if (!placement.Bounds.HasArea || !placement.Clip.HasArea)
                {
                    return Dark;
                }

                var key = request.Reference == ContrastReference.Photo ? "photo" : "placement:" + request.InfoBarId;
                if (!references.TryGetValue(key, out var color))
                {
                    if (request.Reference == ContrastReference.Photo)
                    {
                        photo ??= renderer.RenderPreviewCore(PhotoBase(plan), source, ContrastSampleLongEdge,
                            preferredProxyLevel, recordDiagnostics: false, cancellationToken);
                        color =   Score(photo, new DuRect(0, 0, photo.PixelSize.Width, photo.PixelSize.Height));
                    }
                    else
                    {
                        background ??= renderer.RenderPreviewCore(PlacementBase(document, plan), source,
                            ContrastSampleLongEdge, preferredProxyLevel, recordDiagnostics: false, cancellationToken);
                        var rect   = placement.Bounds.Intersect(plan.Layout.Canvas);
                        var scaleX = (double)background.PixelSize.Width / plan.Layout.CanvasPixelSize.Width;
                        var scaleY = (double)background.PixelSize.Height / plan.Layout.CanvasPixelSize.Height;
                        var k      = plan.OutputContext.PixelsPerDu;
                        color = Score(background,
                            new DuRect(rect.X * k * scaleX, rect.Y * k * scaleY, rect.Width * k * scaleX,
                                rect.Height * k * scaleY));
                    }

                    references.Add(key, color);
                }

                return color;
            }

            foreach (var (appearance, request) in evaluated.AutomaticForegrounds)
            {
                colors.Add(appearance, ResolveColor(request));
            }

            foreach (var (appearance, request) in evaluated.AutomaticDecorationStrokes)
            {
                decorationStrokeColors.Add(appearance, ResolveColor(request));
            }
        }
        finally
        {
            photo?.Dispose();
            background?.Dispose();
        }

        return document with
        {
            Leaves = document.Leaves.ToDictionary(pair => pair.Key, pair => colors.TryGetValue(pair.Key, out var color)
                ? Recolor(pair.Value, color)
                : pair.Value, StringComparer.Ordinal),
            Decorations = document.Decorations.ToDictionary(pair => pair.Key,
                pair => decorationStrokeColors.TryGetValue(pair.Key, out var color) && pair.Value.Stroke is not null
                    ? pair.Value with { Stroke = color }
                    : pair.Value, StringComparer.Ordinal),
            SeparatorColors = document.SeparatorColors.ToDictionary(pair => pair.Key,
                pair => colors.GetValueOrDefault(pair.Key, pair.Value), StringComparer.Ordinal),
            GlyphSeparators = document.GlyphSeparators.ToDictionary(pair => pair.Key,
                pair => colors.TryGetValue(pair.Key, out var color) ? pair.Value with { Color = color } : pair.Value,
                StringComparer.Ordinal),
        };
    }

    private static ContainerLeafPaint Recolor(ContainerLeafPaint paint, ArgbColor color) => paint switch
    {
        ContainerTextPaint text => text with { Color = color },
        ContainerGraphicPaint graphic => graphic with { TintColor = color },
        ContainerRectanglePaint rectangle => rectangle with { Color = color },
        _ => paint,
    };

    private static ContainerNativePlan PhotoBase(ContainerNativePlan plan)
    {
        var size = plan.OutputContext.TargetPhotoSize;
        var none = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
        var layout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height),
            new NativeResolvedFrame(none, none, none, none), []);
        return plan with
        {
            Composition = new NativeCompositionPlan(layout, [],
                // White is used only while scoring transparent source samples.
                new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0, 0)
                {
                    SolidColor = new ArgbColor(255, 255, 255, 255)
                },
                new NativePhotoPlan(0))
        };
    }

    private static ContainerNativePlan PlacementBase(ContainerPaintDocument document, ContainerNativePlan plan)
    {
        var original = plan.Composition;
        var items    = new List<NativeInfoBarItem>();
        var k        = plan.OutputContext.PixelsPerDu;
        foreach (var placement in plan.Layout.Placements)
        {
            if (!document.SurfaceColors.TryGetValue(placement.Id, out var color)
                || color.Alpha == 0 || !placement.Bounds.HasArea)
            {
                continue;
            }

            var rect = placement.Bounds;
            var clip = rect.Intersect(plan.Layout.Canvas);
            if (!clip.HasArea)
            {
                continue;
            }

            items.Add(new NativeDividerInfoBarItem("base-" + items.Count,
                new ContentPixelRect(rect.X * k, rect.Y * k, rect.Width * k, rect.Height * k),
                new ContentPixelRect(clip.X * k, clip.Y * k, clip.Width * k, clip.Height * k), color,
                new NativeRectangleDecoration()));
        }

        const string baseId = "template-contrast-base";
        var          bounds = new PixelRect(0, 0, original.Layout.CanvasSize.Width, original.Layout.CanvasSize.Height);
        var layout = original.Layout with
        {
            Overlays = items.Count == 0 ? [] : [new NativeResolvedOverlay(baseId, bounds, baseId)],
        };
        return plan with
        {
            Composition = new NativeCompositionPlan(layout,
                items.Count == 0 ? [] : [new NativeInfoBarPlan(baseId, null, items)], original.Background,
                original.Photo)
        };
    }

    // The Native bridge returns premultiplied BGRA in sRGB. Coordinates here are physical pixels.
    internal static ArgbColor Score(WriteableBitmap bitmap, DuRect reference)
    {
        if (!reference.HasArea)
        {
            throw new ContainerLayoutException("foreground.reference", "The contrast reference has no area.");
        }

        using var pixels = bitmap.Lock();
        var       dark   = new double[64];
        var       light  = new double[64];
        for (var row = 0; row < 8; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                var x = Math.Clamp((int)Math.Floor(reference.X + reference.Width * (column + 0.5) / 8), 0,
                    pixels.Size.Width - 1);
                var y = Math.Clamp((int)Math.Floor(reference.Y + reference.Height * (row + 0.5) / 8), 0,
                    pixels.Size.Height - 1);
                var address = pixels.Address + y * pixels.RowBytes + x * 4;
                var alpha   = Marshal.ReadByte(address, 3);

                double ChannelSrgb(int channel)
                {
                    if (alpha == 0)
                    {
                        return 1d;
                    }

                    var byteValue = Marshal.ReadByte(address, channel);
                    if (alpha == 255)
                    {
                        return byteValue / 255d;
                    }

                    // 解预乘后在线性空间按白底合成，再转换回 sRGB 供 APCA 亮度公式使用。
                    var a       = alpha / 255d;
                    var encoded = Math.Clamp(byteValue / 255d / a, 0d, 1d);
                    var linear  = encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);
                    var blended = linear * a + 1d - a;
                    return blended <= 0.0031308 ? 12.92 * blended : 1.055 * Math.Pow(blended, 1d / 2.4) - 0.055;
                }

                var bgY   = PerceptualColor.ComputeApcaLuminance(ChannelSrgb(2), ChannelSrgb(1), ChannelSrgb(0));
                var index = row * 8 + column;
                dark[index]  = Math.Abs(PerceptualColor.ComputeApcaLc(DarkY, bgY));
                light[index] = Math.Abs(PerceptualColor.ComputeApcaLc(LightY, bgY));
            }
        }

        Array.Sort(dark);
        Array.Sort(light);
        return dark[6] >= light[6] ? Dark : Light;
    }
}
