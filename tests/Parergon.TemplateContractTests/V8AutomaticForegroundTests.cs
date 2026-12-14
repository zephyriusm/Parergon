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
            Background = new SolidBackground { Color = background },
            InfoBars =
            [
                bar with
                {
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

    [Theory]
    [InlineData("#FFFFFFFF", false, "#FF18181B")]
    [InlineData("#FF000000", false, "#FFF8FAFC")]
    [InlineData("#FF0B1930", false, "#FFF8FAFC")]
    [InlineData("#FFFFFFFF", true, "#FFFF0000")]
    [InlineData("#FF0B1930", true, "#FFFF0000")]
    public Task Outlined_label_border_matches_resolved_automatic_foreground_and_explicit_color_in_preview_and_export(
        string background, bool explicitColor, string expected) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new() { Orientation = 1, Iso = 100 });
        var original = V8PipelineTestFixtures.Snapshot(new DesignTextContent
        {
            Segments = [new MetadataBinding { Field = MetadataFieldNames.ExposureIso }]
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
            Background = new SolidBackground { Color = background },
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children =
                        [
                            slot with
                            {
                                Node = text with
                                {
                                    Label = new TextLabel { Box = TextLabelBox.Outline },
                                    TextStyle = new TextStyle
                                    {
                                        Foreground = StyleValue<ForegroundSpec>.Explicit(foreground),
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
        var items    = plan.Composition.InfoBarPlacements.SelectMany(item => item.Items).ToArray();
        var texts    = items.OfType<NativeTextInfoBarItem>().ToArray();
        var caption  = texts.Single(item => item.Text == "ISO");
        var value    = texts.Single(item => item.Text == "100");
        var border   = Assert.Single(items.OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: > 0 });
        var expectedColor = ArgbColor.Parse(expected);
        Assert.Equal(expectedColor, caption.Color);
        Assert.Equal(expectedColor, value.Color);
        Assert.Equal(expectedColor, border.Decoration!.StrokeColor);

        var renderer = services.GetRequiredService<ContainerNativeRenderer>();
        var folder   = Directory.CreateTempSubdirectory("ParergonV8LabelContrast-").FullName;
        var output   = new NativeOutputImage(Path.Combine(folder, "label-contrast.png"), NativeImageFormat.Png);
        using var preview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
        renderer.Export(plan, source, output);
        using var exported = new Bitmap(output.Path);
        Assert.Equal(preview.PixelSize, exported.PixelSize);
        Assert.Equal(Pixels(preview), Pixels(exported));
    });

    [Theory]
    [InlineData("#FFFFFFFF", "#FF18181B")]
    [InlineData("#FF0B1930", "#FFF8FAFC")]
    public void Container_border_resolves_automatic_foreground_without_colliding_with_separator_or_explicit_colors(
        string background, string expectedAutoColor)
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new() { Orientation = 1 });
        var original = V8PipelineTestFixtures.Snapshot(new DesignTextContent
        {
            Segments = [new LiteralSegment { Value = "A" }]
        });
        var bar  = original.Definition.InfoBars[0];
        var root = Assert.IsType<ContainerNode>(bar.Root);
        var autoChild = new TextNode
        {
            NodeId    = "t1",
            Content   = new DesignTextContent { Segments = [new LiteralSegment { Value = "A" }] },
            TextStyle = new TextStyle
            {
                Foreground = StyleValue<ForegroundSpec>.Explicit(
                    new AutoContrastForeground { Reference = ContrastReference.PlacementBackground })
            }
        };
        var secondChild = autoChild with { NodeId = "t2", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "B" }] } };

        // 自动边框 + 固定分隔符（同容器节点共享 ID 时，固定分隔符不能被边框的自动前景色覆盖）。
        var autoBorderDefinition = original.Definition with
        {
            Background = new SolidBackground { Color = background },
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Border = new ContainerBorder
                        {
                            Width      = 2,
                            Foreground = new AutoContrastForeground { Reference = ContrastReference.PlacementBackground },
                        },
                        Layout = new StackLayout
                        {
                            Direction = StackDirection.Horizontal,
                            Gap       = 12,
                            Separator = new LineSeparator
                            {
                                Width      = 1,
                                Length     = new RelativeLength(0.7, LengthReference.ParentHeight),
                                Foreground = new SolidForeground { Color = "#FFFF3300" },
                            }
                        },
                        Children = [new ChildSlot { Node = autoChild }, new ChildSlot { Node = secondChild }],
                    }
                }
            ]
        };
        var serializer = new TemplateDocumentSerializer();
        var autoBorderPlan = V8PipelineTestFixtures.Plan(services, source, serializer.CreateSnapshot(autoBorderDefinition));
        var autoItems      = autoBorderPlan.Composition.InfoBarPlacements.SelectMany(item => item.Items).ToArray();
        var expectedAuto   = ArgbColor.Parse(expectedAutoColor);
        var autoStroke     = Assert.Single(autoItems.OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: > 0 });
        var solidSeparator = Assert.Single(autoItems.OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: 0 } && item.Bounds.Width < 20);
        Assert.Equal(expectedAuto, autoStroke.Decoration!.StrokeColor);
        Assert.All(autoItems.OfType<NativeTextInfoBarItem>(), text => Assert.Equal(expectedAuto, text.Color));
        Assert.Equal(ArgbColor.Parse("#FFFF3300"), solidSeparator.Color);

        // 固定边框 + 自动分隔符（同容器节点共享 ID 时，固定边框不能被分隔符的自动前景色覆盖）。
        var solidBorderDefinition = autoBorderDefinition with
        {
            InfoBars =
            [
                autoBorderDefinition.InfoBars[0] with
                {
                    Root = ((ContainerNode)autoBorderDefinition.InfoBars[0].Root) with
                    {
                        Border = new ContainerBorder
                        {
                            Width      = 2,
                            Foreground = new SolidForeground { Color = "#FF00AAFF" },
                        },
                        Layout = new StackLayout
                        {
                            Direction = StackDirection.Horizontal,
                            Gap       = 12,
                            Separator = new LineSeparator
                            {
                                Width      = 1,
                                Length     = new RelativeLength(0.7, LengthReference.ParentHeight),
                                Foreground = new AutoContrastForeground { Reference = ContrastReference.PlacementBackground },
                            }
                        },
                    }
                }
            ]
        };
        var solidBorderPlan = V8PipelineTestFixtures.Plan(services, source, serializer.CreateSnapshot(solidBorderDefinition));
        var solidItems      = solidBorderPlan.Composition.InfoBarPlacements.SelectMany(item => item.Items).ToArray();
        var solidStroke     = Assert.Single(solidItems.OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: > 0 });
        var autoSeparator = Assert.Single(solidItems.OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: 0 } && item.Bounds.Width < 20);
        Assert.Equal(ArgbColor.Parse("#FF00AAFF"), solidStroke.Decoration!.StrokeColor);
        Assert.Equal(expectedAuto, autoSeparator.Color);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(6.0)]
    public void Classic_camera_container_border_keeps_all_four_edges_inside_clip_even_when_gap_exceeds_inset_height(
        double borderWidth)
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new()
        {
            Orientation            = 1,
            CameraMake             = "SONY",
            CameraModel            = "ILCE-7M4",
            LensModel              = "24-70mm F2.8 DG DN | Art 019",
            FocalLengthMillimeters = 50,
            Aperture               = 2.8,
            ShutterSpeedSeconds    = 0.01m,
            Iso                    = 100,
        });
        var serializer = new TemplateDocumentSerializer();
        var classic = serializer.DeserializeDefinition(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json")));
        var bar  = (FrameInfoBar)classic.InfoBars[0];
        var root = (ContainerNode)bar.Root;
        var identity = (ContainerNode)root.Children[0].Node;
        var updated = classic with
        {
            Frame = classic.Frame with
            {
                Bottom = new InfoBarFrameEdge
                {
                    Bar = bar with
                    {
                        Root = root with
                        {
                            Children =
                            [
                                root.Children[0] with
                                {
                                    Node = identity with
                                    {
                                        Padding = new Insets { Left = 8, Right = 8, Top = 4, Bottom = 4 },
                                        Border = new ContainerBorder
                                        {
                                            Width      = borderWidth,
                                            Foreground = new AutoContrastForeground
                                            {
                                                Reference = ContrastReference.PlacementBackground
                                            },
                                        },
                                    }
                                },
                                .. root.Children.Skip(1)
                            ]
                        }
                    }
                }
            }
        };

        var plan   = V8PipelineTestFixtures.Plan(services, source, serializer.CreateSnapshot(updated));
        var k      = plan.OutputContext.PixelsPerDu;
        var stroke = Assert.Single(
            plan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: > 0 });
        Assert.Equal(borderWidth * k, stroke.Decoration!.StrokeWidthPx, 4);
        Assert.True(stroke.Bounds.X >= stroke.ClipBounds.X - 1e-6);
        Assert.True(stroke.Bounds.Y >= stroke.ClipBounds.Y - 1e-6);
        Assert.True(stroke.Bounds.X + stroke.Bounds.Width <= stroke.ClipBounds.X + stroke.ClipBounds.Width + 1e-6);
        Assert.True(stroke.Bounds.Y + stroke.Bounds.Height <= stroke.ClipBounds.Y + stroke.ClipBounds.Height + 1e-6);

        var region = Assert.Single(Parergon.App.Services.Rendering.GalleryPreviewObjectLocator.GetRegions(
            plan, new NodeCapabilityTarget { NodeId = "classic-identity" }));
        Assert.Equal(stroke.Bounds.X, region.X * k, 4);
        Assert.Equal(stroke.Bounds.Y, region.Y * k, 4);
        Assert.Equal(stroke.Bounds.Width, region.Width * k, 4);
        Assert.Equal(stroke.Bounds.Height, region.Height * k, 4);
    }

    [Fact]
    public void Container_border_pushes_adjacent_zero_gap_sibling_apart_and_renders_unclipped_in_zero_inset_bar()
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new()
        {
            Orientation            = 1,
            CameraMake             = "SONY",
            CameraModel            = "ILCE-7M4",
            LensModel              = "24-70mm F2.8 DG DN | Art 019",
            FocalLengthMillimeters = 50,
            Aperture               = 2.8,
            ShutterSpeedSeconds    = 0.01m,
            Iso                    = 100,
        });
        var serializer = new TemplateDocumentSerializer();
        var classic = serializer.DeserializeDefinition(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json")));
        var bar  = (FrameInfoBar)classic.InfoBars[0];
        var root = (ContainerNode)bar.Root;
        var identity = (ContainerNode)root.Children[0].Node;
        var updated = classic with
        {
            Frame = classic.Frame with
            {
                Top = new NoFrameEdge(),
                Right = new NoFrameEdge(),
                Left = new NoFrameEdge(),
                Bottom = new InfoBarFrameEdge
                {
                    Bar = bar with
                    {
                        Inset = new Insets(),
                        Root = root with
                        {
                            Layout = new StackLayout
                            {
                                Direction  = StackDirection.Horizontal,
                                Gap        = 0,
                                MainAlign  = MainAlignment.Start,
                                CrossAlign = CrossAlignment.Center,
                            },
                            Children =
                            [
                                root.Children[0] with
                                {
                                    Node = identity with
                                    {
                                        Padding = new Insets(),
                                        Border = new ContainerBorder
                                        {
                                            Width      = 2,
                                            Foreground = new SolidForeground { Color = "#FF111111" },
                                        },
                                    }
                                },
                                .. root.Children.Skip(1)
                            ]
                        }
                    }
                }
            }
        };

        var plan   = V8PipelineTestFixtures.Plan(services, source, serializer.CreateSnapshot(updated));
        var k      = plan.OutputContext.PixelsPerDu;
        var stroke = Assert.Single(
            plan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeDividerInfoBarItem>(),
            item => item.Decoration is { StrokeWidthPx: > 0 });
        Assert.True(stroke.Bounds.X >= stroke.ClipBounds.X - 1e-6);
        Assert.True(stroke.Bounds.Y >= stroke.ClipBounds.Y - 1e-6);
        Assert.True(stroke.Bounds.X + stroke.Bounds.Width <= stroke.ClipBounds.X + stroke.ClipBounds.Width + 1e-6);
        Assert.True(stroke.Bounds.Y + stroke.Bounds.Height <= stroke.ClipBounds.Y + stroke.ClipBounds.Height + 1e-6);

        var leftRegion = Assert.Single(Parergon.App.Services.Rendering.GalleryPreviewObjectLocator.GetRegions(
            plan, new NodeCapabilityTarget { NodeId = "classic-identity" }));
        var siblingRegion = Assert.Single(Parergon.App.Services.Rendering.GalleryPreviewObjectLocator.GetRegions(
            plan, new NodeCapabilityTarget { NodeId = "classic-capture" }));
        // 即使水平间距为 0，左侧容器的 2du 线框也不会与右侧紧贴兄弟容器重叠。
        Assert.True(leftRegion.Right <= siblingRegion.X + 1e-6);
        Assert.Equal(stroke.Bounds.Width, leftRegion.Width * k, 4);
    }

    [Theory]
    [InlineData(250, 250, 250, "#FF18181B")]
    [InlineData(12, 16, 24, "#FFF8FAFC")]
    public Task Classic_camera_with_blurred_canvas_background_leaves_frame_and_infoBar_transparent_and_resolves_contrast(
        byte red, byte green, byte blue, string expectedForeground) => AvaloniaTestRuntime.RunAsync(() =>
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var       folder   = Directory.CreateTempSubdirectory("ParergonBlurredTransparent-").FullName;
        try
        {
            var photoPath = Path.Combine(folder, "solid.png");
            using (var bitmap = new WriteableBitmap(new PixelSize(240, 160), new Vector(96, 96),
                       Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul))
            {
                using var fb = bitmap.Lock();
                var       row = new byte[240 * 4];
                for (var x = 0; x < 240; x++)
                {
                    row[x * 4 + 0] = blue;
                    row[x * 4 + 1] = green;
                    row[x * 4 + 2] = red;
                    row[x * 4 + 3] = 255;
                }

                for (var y = 0; y < 160; y++)
                {
                    Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
                }

                bitmap.Save(photoPath, PngBitmapEncoderOptions.Default);
            }

            var source = services.GetRequiredService<ImageService>().Open(photoPath).WithMetadata(new()
            {
                Orientation            = 1,
                CameraMake             = "SONY",
                CameraModel            = "ILCE-7M4",
                LensModel              = "24-70mm F2.8 DG DN | Art 019",
                FocalLengthMillimeters = 50,
                Aperture               = 2.8,
                ShutterSpeedSeconds    = 0.01m,
                Iso                    = 100,
            });
            var serializer = new TemplateDocumentSerializer();
            var classic = serializer.DeserializeDefinition(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json")));
            var blurred = classic with { Background = new BlurredPhotoBackground { Blur = 50 } };
            var plan    = V8PipelineTestFixtures.Plan(services, source, serializer.CreateSnapshot(blurred));

            Assert.Equal(NativeBackgroundMode.Image, plan.Composition.Background.Mode);
            Assert.Equal(FrameSideType.None, plan.Composition.Layout.Frame.Top.Type);
            Assert.Equal(FrameSideType.None, plan.Composition.Layout.Frame.Right.Type);
            Assert.Equal(FrameSideType.None, plan.Composition.Layout.Frame.Bottom.Type);
            Assert.Equal(FrameSideType.None, plan.Composition.Layout.Frame.Left.Type);

            var placement = Assert.Single(plan.Layout.Placements);
            var items     = plan.Composition.InfoBarPlacements.SelectMany(p => p.Items).ToArray();
            var k         = plan.OutputContext.PixelsPerDu;
            // 信息栏自身不发射覆盖整条信息栏的纯色背景矩形。
            Assert.DoesNotContain(items.OfType<NativeDividerInfoBarItem>(), item =>
                Math.Abs(item.Bounds.Width - placement.Bounds.Width * k) < 1.0
                && Math.Abs(item.Bounds.Height - placement.Bounds.Height * k) < 1.0);

            var expectedColor = ArgbColor.Parse(expectedForeground);
            var texts         = items.OfType<NativeTextInfoBarItem>().ToArray();
            Assert.NotEmpty(texts);
            Assert.All(texts, item => Assert.Equal(expectedColor, item.Color));

            var       renderer = services.GetRequiredService<ContainerNativeRenderer>();
            using var preview  = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            Assert.True(preview.PixelSize.Width > 0 && preview.PixelSize.Height > 0);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    [Fact]
    public void Logo_color_policy_handles_fujifilm_ondark_sony_mono_canon_color_and_oppo_tint()
    {
        using var services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
        var serializer     = new TemplateDocumentSerializer();
        var baseSource = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        var cardFrame = serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "card_frame", "template.json")));
        var darkCardFrame = cardFrame with { Background = new SolidBackground { Color = "#FF101820" } };

        // 1. Fujifilm 在深色背景下自动切换至 onDark，并保持 PreserveColor = true
        var fujiSource = baseSource.WithMetadata(new() { Orientation = 1, CameraMake = "FUJIFILM" });
        var fujiPlan   = V8PipelineTestFixtures.Plan(services, fujiSource, serializer.CreateSnapshot(darkCardFrame));
        var fujiItem   = Assert.Single(fujiPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.Equal("brand.fujifilm.wordmark", fujiItem.Logo.AssetId);
        Assert.EndsWith("wordmark_on_dark.svg", fujiItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.True(fujiItem.Logo.PreserveColor);
        Assert.Null(fujiItem.Logo.TintColor);

        // 2. Sony 单色 wordmark 在深色背景下随自动前景色重着色为 #FFF8FAFC
        var sonySource = baseSource.WithMetadata(new() { Orientation = 1, CameraMake = "SONY" });
        var sonyPlan   = V8PipelineTestFixtures.Plan(services, sonySource, serializer.CreateSnapshot(darkCardFrame));
        var sonyItem   = Assert.Single(sonyPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.Equal("brand.sony.wordmark", sonyItem.Logo.AssetId);
        Assert.False(sonyItem.Logo.PreserveColor);
        Assert.Equal(ArgbColor.Parse("#FFF8FAFC"), sonyItem.Logo.TintColor);

        // 3. Canon 彩色标志在深色背景下保留原始品牌色（不着色）
        var canonSource = baseSource.WithMetadata(new() { Orientation = 1, CameraMake = "Canon" });
        var canonPlan   = V8PipelineTestFixtures.Plan(services, canonSource, serializer.CreateSnapshot(darkCardFrame));
        var canonItem   = Assert.Single(canonPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.Equal("brand.canon.wordmark", canonItem.Logo.AssetId);
        Assert.EndsWith("wordmark_color.svg", canonItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.True(canonItem.Logo.PreserveColor);
        Assert.Null(canonItem.Logo.TintColor);

        // 4. OPPO：tint=none 保留彩色，tint=foreground 使用单色副本并跟随自动前景色
        var oppoSource   = baseSource.WithMetadata(new() { Orientation = 1, CameraMake = "OPPO" });
        var oppoNonePlan = V8PipelineTestFixtures.Plan(services, oppoSource, serializer.CreateSnapshot(darkCardFrame));
        var oppoNoneItem = Assert.Single(oppoNonePlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.EndsWith("wordmark_color.svg", oppoNoneItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.True(oppoNoneItem.Logo.PreserveColor);
        Assert.Null(oppoNoneItem.Logo.TintColor);

        var classicCamera = serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "templates", "classic_camera", "template.json")));
        var root        = Assert.IsType<ContainerNode>(classicCamera.InfoBars[0].Root);
        var updatedRoot = RewriteFirstLogoTint(root, new ForegroundGraphicTint());
        var darkTintedClassic = classicCamera with
        {
            Background = new SolidBackground { Color = "#FF101820" },
            InfoBars   = classicCamera.InfoBars.SetItem(0, classicCamera.InfoBars[0] with { Root = updatedRoot }),
        };
        var darkTintedSnapshot = serializer.CreateSnapshot(darkTintedClassic);

        var oppoTintPlan = V8PipelineTestFixtures.Plan(services, oppoSource, darkTintedSnapshot);
        var oppoTintItem = Assert.Single(oppoTintPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.EndsWith("wordmark.svg", oppoTintItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.False(oppoTintItem.Logo.PreserveColor);
        Assert.Equal(ArgbColor.Parse("#FFF8FAFC"), oppoTintItem.Logo.TintColor);

        // 5. 无 mono 变体的彩色 Logo 在 tint=foreground 下保护品牌原色；有 onDark 变体（Fujifilm）在深底自动切换 onDark
        var canonTintPlan = V8PipelineTestFixtures.Plan(services, canonSource, darkTintedSnapshot);
        var canonTintItem = Assert.Single(canonTintPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.EndsWith("wordmark_color.svg", canonTintItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.True(canonTintItem.Logo.PreserveColor);
        Assert.Null(canonTintItem.Logo.TintColor);

        var fujiTintPlan = V8PipelineTestFixtures.Plan(services, fujiSource, darkTintedSnapshot);
        var fujiTintItem = Assert.Single(fujiTintPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items).OfType<NativeLogoInfoBarItem>());
        Assert.EndsWith("wordmark_on_dark.svg", fujiTintItem.Logo.ResourcePath, StringComparison.Ordinal);
        Assert.True(fujiTintItem.Logo.PreserveColor);
        Assert.Null(fujiTintItem.Logo.TintColor);
    }

    private static ContainerNode RewriteFirstLogoTint(ContainerNode container, GraphicTint tint)
    {
        var children = container.Children;
        for (var i = 0; i < children.Length; i++)
        {
            var slot = children[i];
            if (slot.Node is LogoNode logo)
            {
                return container with { Children = children.SetItem(i, slot with { Node = logo with { Tint = tint } }) };
            }

            if (slot.Node is ContainerNode childContainer)
            {
                var rewritten = RewriteFirstLogoTint(childContainer, tint);
                if (!ReferenceEquals(rewritten, childContainer))
                {
                    return container with { Children = children.SetItem(i, slot with { Node = rewritten }) };
                }
            }
        }

        return container;
    }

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
