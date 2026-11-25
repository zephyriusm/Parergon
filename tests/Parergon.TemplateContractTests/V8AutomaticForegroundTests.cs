using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class V8AutomaticForegroundTests
{
    [Theory]
    [InlineData("#FFFFFFFF", false, "#FF18181B")]
    [InlineData("#FF000000", false, "#FFF8FAFC")]
    [InlineData("#FF2563EB", false, "#FFF8FAFC")]
    [InlineData("#FFFFFFFF", true, "#FFFF0000")]
    [InlineData("#FF000000", true, "#FFFF0000")]
    public Task Actual_placement_background_resolves_contrast_but_explicit_color_keeps_priority_in_preview_and_export(
        string background, bool explicitColor, string expected) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new() { Orientation = 1 });
        var original =
            V8PipelineTestFixtures.Snapshot(new DesignTextContent
            {
                Segments = [new LiteralSegment { Value = "Contrast" }]
            });
        var bar  = original.Definition.InfoBars[0];
        var root = Assert.IsType<ContainerNode>(bar.Root);
        var slot = Assert.Single(root.Children);
        var text = Assert.IsType<TextNode>(slot.Node);
        ForegroundSpec foreground = explicitColor
            ? new SolidForeground { Color            = expected }
            : new AutoContrastForeground { Reference = ContrastReference.PlacementBackground };
        var definition = original.Definition with
        {
            InfoBars =
            [
                bar with
                {
                    Background = new SolidBackground { Color = background },
                    Root = root with
                    {
                        Children =
                        [
                            slot with
                            {
                                Node = text with
                                {
                                    TextStyle = new TextStyle
                                    {
                                        Foreground =
                                            StyleValue<ForegroundSpec>.Explicit(foreground),
                                    }
                                }
                            }
                        ]
                    },
                }
            ]
        };
        var snapshot = new TemplateDocumentSerializer().CreateSnapshot(definition);
        var plan     = V8PipelineTestFixtures.Plan(services, source, snapshot);
        var painted = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(item => item.Items)
            .OfType<NativeTextInfoBarItem>());
        Assert.Equal(ArgbColor.Parse(expected), painted.Color);
        var renderer = services.GetRequiredService<ContainerNativeRenderer>();
        var folder   = Directory.CreateTempSubdirectory("ParergonV8Contrast-").FullName;
        var output   = new NativeOutputImage(Path.Combine(folder, "contrast.png"), NativeImageFormat.Png);
        var contract = renderer.CreateExportRequest(plan, source, output);
        Assert.Same(plan.Composition, contract.Composition);
        using var preview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
        renderer.Export(plan, source, output);
        using var exported = new Bitmap(output.Path);
        Assert.Equal(preview.PixelSize, exported.PixelSize);
        Assert.Equal(Pixels(preview), Pixels(exported));
        Assert.Equal(JsonSerializer.Serialize(original.Definition.RootTextStyle, TemplateDocumentSerializer.Options),
            JsonSerializer.Serialize(snapshot.Definition.RootTextStyle, TemplateDocumentSerializer.Options));
    });

    private static byte[] Pixels(Bitmap bitmap)
    {
        var bytes = new byte[bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4];
        var pin   = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                pin.AddrOfPinnedObject(), bytes.Length, bitmap.PixelSize.Width * 4);
        }
        finally
        {
            pin.Free();
        }

        return bytes;
    }
}
