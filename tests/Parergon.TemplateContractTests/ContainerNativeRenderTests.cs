using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContainerNativeRenderTests
{
    private static readonly ArgbColor    White     = new(255, 255, 255, 255);
    private static readonly ArgbColor    Black     = new(255, 20, 28, 35);
    private static readonly Lazy<string> Artifacts = new(CreateArtifactDirectory);

    [Theory]
    [InlineData(Parergon.App.Models.Templates.Documents.TextAlignment.Left)]
    [InlineData(Parergon.App.Models.Templates.Documents.TextAlignment.Center)]
    [InlineData(Parergon.App.Models.Templates.Documents.TextAlignment.Right)]
    public Task Paragraph_alignment_moves_each_rendered_line_inside_the_same_box_and_matches_export(
        Parergon.App.Models.Templates.Documents.TextAlignment alignment)
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var root = new LayoutContainer("root")
            {
                CrossAlignment = LayoutAlignment.Start,
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("text"))
                    {
                        Width = LayoutAxisSize.Fill(), Height = LayoutAxisSize.Fixed(80),
                    }
                ],
            };
            var document = OverlayDocument(root,
                new Dictionary<string, ContainerLeafPaint>
                {
                    ["text"] = Text("WATERMARK\nHI", 24) with { Alignment = alignment },
                });
            var placement = Assert.IsType<OverlayContainerPlacement>(Assert.Single(document.Layout.Placements));
            document = document with
            {
                Layout = document.Layout with
                {
                    Placements = [placement with { Width = LayoutAxisSize.Fixed(400) }]
                },
                Decorations = new Dictionary<string, ContainerDecoration> { ["root"] = new(White) },
            };
            var source = CreateSource("alignment-" + alignment, 1000, 600);
            var plan   = CreateBuilder().Build(document, Context(1000, 600));
            var box    = Find(Assert.Single(plan.Layout.Placements).Root, "text").Bounds;
            Assert.Equal(0, box.X);
            Assert.Equal(400, box.Width);
            var runs = plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>()
                .ToArray();
            var       renderer = CreateRenderer();
            using var preview  = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            var       first    = InkExtent(runs[0]);
            var       second   = InkExtent(runs[1]);
            var edgeDifference = alignment switch
            {
                Parergon.App.Models.Templates.Documents.TextAlignment.Left => first.Left - second.Left,
                Parergon.App.Models.Templates.Documents.TextAlignment.Center => (first.Left + first.Right -
                    second.Left - second.Right) / 2d,
                _ => first.Right - second.Right,
            };
            Assert.InRange(Math.Abs(edgeDifference), 0, 2);
            var path = Path.Combine(Artifacts.Value, "paragraph-" + alignment + ".png");
            renderer.Export(plan, source, new(path, NativeImageFormat.Png));
            using var exported = DecodeBitmap(path);
            Assert.Equal(Pixels(preview), Pixels(exported));

            (int Left, int Right) InkExtent(NativeTextInfoBarItem run)
            {
                var pixels = Pixels(preview);
                var left   = preview.PixelSize.Width;
                var right  = -1;
                for (var y = Math.Max(0, (int)Math.Floor(run.Bounds.Y));
                     y < Math.Ceiling(run.Bounds.Y + run.Bounds.Height);
                     y++)
                {
                    for (var x = 0; x < 400; x++)
                    {
                        var offset = (y * preview.PixelSize.Width + x) * 4;
                        if (pixels[offset] < 60 && pixels[offset + 1] < 60 && pixels[offset + 2] < 60)
                        {
                            left  = Math.Min(left, x);
                            right = Math.Max(right, x);
                        }
                    }
                }

                Assert.True(right >= left, "Every text line must contain rendered dark ink.");
                return (left, right);
            }
        });
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("impression")]
    [InlineData("overlay")]
    public Task Three_structures_render_real_text_and_logos_with_identical_preview_and_export_pixels(string name)
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var source  = CreateSource(name + "-source", 1200, 800);
            var builder = CreateBuilder();
            var document = name switch
            {
                "classic" => Classic(),
                "impression" => Impression(),
                _ => Overlay()
            };
            var plan       = builder.Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));
            var renderer   = CreateRenderer();
            var outputPath = Path.Combine(Artifacts.Value, name + ".png");
            var output     = new NativeOutputImage(outputPath, NativeImageFormat.Png);

            Assert.Same(plan.Composition, renderer.CreateExportRequest(plan, source, output).Composition);
            using var preview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            preview.Save(Path.Combine(Artifacts.Value, name + "-preview.png"), PngBitmapEncoderOptions.Default);
            renderer.Export(plan, source, output);
            using var exported = DecodeBitmap(outputPath);

            Assert.Equal(new PixelSize(plan.Layout.CanvasPixelSize.Width, plan.Layout.CanvasPixelSize.Height),
                preview.PixelSize);
            Assert.Equal(preview.PixelSize, exported.PixelSize);
            Assert.Equal(Pixels(preview), Pixels(exported));
            Assert.NotEmpty(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>());
            if (name != "overlay")
            {
                Assert.NotEmpty(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                    .OfType<NativeLogoInfoBarItem>());
            }

            if (name == "impression")
            {
                Assert.True(plan.Layout.Canvas.Width > plan.Layout.Photo.Width);
                Assert.Equal(plan.Layout.Photo.Height, plan.Layout.Canvas.Height);
                var root = Assert.Single(plan.Layout.Placements).Root;
                foreach (var label in new[] { "aperture-label", "shutter-label", "iso-label" })
                {
                    AssertFourBorderPixels(preview, Find(root, label).Bounds, plan.OutputContext.PixelsPerDu);
                }
            }

            if (name == "overlay")
            {
                Assert.Equal(source.PixelSize, plan.Layout.CanvasPixelSize);
            }
        });
    }

    [Fact]
    public void Registered_graphics_are_contained_inside_the_design_box_without_changing_its_layout_size()
    {
        var design = new DuSize(120, 60);
        var document = OverlayDocument(
            new LayoutContainer("root")
            {
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("logo"))
                    {
                        Width  = LayoutAxisSize.Fixed(design.Width),
                        Height = LayoutAxisSize.Fixed(design.Height),
                    }
                ],
            },
            new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["logo"] = new ContainerGraphicPaint("brand.nikon", design),
            });
        var plan = CreateBuilder().Build(document, Context(1000, 600));
        var box  = Find(Assert.Single(plan.Layout.Placements).Root, "logo").Bounds;
        var logo = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeLogoInfoBarItem>());
        var k = plan.OutputContext.PixelsPerDu;

        Assert.Equal(design.Width, box.Width);
        Assert.Equal(design.Height, box.Height);
        Assert.Equal((double)logo.Logo.IntrinsicSize.WidthPx / (double)logo.Logo.IntrinsicSize.HeightPx,
            logo.Bounds.Width / logo.Bounds.Height, 8);
        Assert.True(logo.Bounds.Width <= box.Width * k);
        Assert.True(logo.Bounds.Height <= box.Height * k);
        Assert.Equal((box.X + box.Width / 2) * k, logo.Bounds.X + logo.Bounds.Width / 2, 8);
        Assert.Equal((box.Y + box.Height / 2) * k, logo.Bounds.Y + logo.Bounds.Height / 2, 8);
    }

    [Fact]
    public Task Half_transparent_inner_stroke_does_not_double_blend_at_corners_and_is_drawn_before_child_content()
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var strokeColor = new ArgbColor(128, 255, 0, 0);
            var childColor  = new ArgbColor(255, 0, 80, 255);
            var root = new LayoutContainer("root")
            {
                Padding        = DuInsets.Uniform(16),
                CrossAlignment = LayoutAlignment.Start,
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("child"))
                    {
                        Width = LayoutAxisSize.Fixed(20), Height = LayoutAxisSize.Fixed(10),
                    }
                ],
            };
            var document =
                OverlayDocument(root,
                        new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
                        {
                            ["child"] = new ContainerRectanglePaint(new DuSize(20, 10), childColor),
                        }) with
                    {
                        Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
                        {
                            ["root"] = new(White, strokeColor, 10),
                        },
                    };
            var source = CreateSource("stroke-source", 1000, 600);
            var plan = CreateBuilder().Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));
            var items = Assert.Single(plan.Composition.InfoBarPlacements).Items;
            var stroke = Assert.Single(items.OfType<NativeDividerInfoBarItem>(),
                item => item.Decoration?.StrokeColor == strokeColor);
            Assert.Equal(10, stroke.Decoration!.StrokeWidthPx);
            var lastStrokeIndex = items.Select((item, index) => (item, index))
                .Single(pair => ReferenceEquals(pair.item, stroke)).index;
            var childIndex = items.Select((item, index) => (item, index))
                .Single(pair => pair.item is NativeDividerInfoBarItem divider && divider.Color == childColor).index;
            Assert.True(lastStrokeIndex < childIndex);

            using var preview = CreateRenderer().RenderPreview(plan, source, TestContext.Current.CancellationToken);
            var       corner  = Pixel(preview, 2, 2);
            var       edge    = Pixel(preview, 50, 2);
            Assert.Equal(edge, corner);
            Assert.InRange(corner.Red, 254, 255);
            // The compositor blends in linear light: one half-red layer over
            // white encodes near 187 in sRGB, while two layers fall near 137.
            Assert.InRange(corner.Green, 186, 189);
            Assert.Equal(corner.Green, corner.Blue);
            Assert.Equal(new Rgba(0, 80, 255, 255), Pixel(preview, 18, 18));
            preview.Save(Path.Combine(Artifacts.Value, "inner-stroke.png"), PngBitmapEncoderOptions.Default);
        });
    }

    [Fact]
    public Task Fractional_container_edges_keep_all_four_inner_stroke_sides_after_native_clipping()
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var label = new LayoutContainer("label") { EmptyBehavior = LayoutEmptyBehavior.Keep };
            var root = new LayoutContainer("root")
            {
                CrossAlignment = LayoutAlignment.Start,
                Children =
                [
                    new LayoutChildSlot(label)
                    {
                        Width = LayoutAxisSize.Fixed(21.5), Height = LayoutAxisSize.Fixed(32.7),
                    }
                ],
            };
            var document = OverlayDocument(root, new Dictionary<string, ContainerLeafPaint>()) with
            {
                Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
                {
                    ["label"] = new(White, Black, 1),
                },
            };
            var overlay = Assert.IsType<OverlayContainerPlacement>(Assert.Single(document.Layout.Placements));
            document = document with
            {
                Layout = document.Layout with { Placements = [overlay with { OffsetX = 0.3, OffsetY = 0.7 }], }
            };
            var source = CreateSource("fractional-stroke-source", 1000, 600);
            var plan = CreateBuilder().Build(document, new ContainerOutputContext(source.PixelSize, source.PixelSize));
            using var preview = CreateRenderer().RenderPreview(plan, source, TestContext.Current.CancellationToken);
            var bounds = Find(Assert.Single(plan.Layout.Placements).Root, "label").Bounds;
            AssertFourBorderPixels(preview, bounds, plan.OutputContext.PixelsPerDu);
        });
    }

    [Fact]
    public Task Text_can_overflow_its_own_box_but_still_obeys_a_clip_container()
    {
        return AvaloniaTestRuntime.RunAsync(() =>
        {
            var textSlot = new LayoutChildSlot(new LayoutLeaf("text"))
            {
                Width = LayoutAxisSize.Fixed(10), Height = LayoutAxisSize.Fixed(60),
            };
            var leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = Text("WATERMARK", 30),
            };
            var visible =
                OverlayDocument(
                    new LayoutContainer("root")
                    {
                        Overflow       = LayoutOverflow.Visible,
                        CrossAlignment = LayoutAlignment.Start,
                        Children       = [textSlot],
                    }, leaves);
            var clipped = visible with
            {
                Layout = visible.Layout with
                {
                    InfoBars =
                    [
                        new LayoutInfoBar("bar",
                            new LayoutContainer("root")
                            {
                                Overflow       = LayoutOverflow.Visible,
                                CrossAlignment = LayoutAlignment.Start,
                                Children =
                                [
                                    new LayoutChildSlot(new LayoutContainer("clip")
                                    {
                                        Overflow       = LayoutOverflow.Clip,
                                        CrossAlignment = LayoutAlignment.Start,
                                        Children       = [textSlot],
                                    })
                                    {
                                        Width = LayoutAxisSize.Fixed(10), Height = LayoutAxisSize.Fixed(60)
                                    }
                                ],
                            })
                    ],
                }
            };
            var source   = CreateSource("clip-source", 1000, 600);
            var context  = new ContainerOutputContext(source.PixelSize, source.PixelSize);
            var renderer = CreateRenderer();
            using var overflowing = renderer.RenderPreview(CreateBuilder().Build(visible, context), source,
                TestContext.Current.CancellationToken);
            using var restricted = renderer.RenderPreview(CreateBuilder().Build(clipped, context), source,
                TestContext.Current.CancellationToken);

            Assert.True(CountDarkPixels(overflowing, 20, 0, 75, 75) > 0);
            Assert.Equal(0, CountDarkPixels(restricted, 20, 0, 75, 75));
        });
    }

    [Theory]
    [InlineData(ContainerFontSizeUnit.Pt, 100d, 100d)]
    [InlineData(ContainerFontSizeUnit.Du, 28.8d, 14.4d)]
    public void Native_font_sizes_preserve_pt_and_scale_du_with_the_target_photo(
        ContainerFontSizeUnit unit, double fullSize, double halfSize)
    {
        var document = TextDocument(new ContainerFontSize(24, unit));
        var builder = CreateBuilder();
        var sourceSize = new RasterImageSize(1200, 800);
        var full = builder.Build(document, new ContainerOutputContext(sourceSize, sourceSize, 300));
        var half = builder.Build(document, new ContainerOutputContext(sourceSize, new RasterImageSize(600, 400), 300));

        Assert.Equal(fullSize, NativeText(full).FontSizePx, 8);
        Assert.Equal(halfSize, NativeText(half).FontSizePx, 8);
        Assert.Equal(new RasterImageSize(600, 400), half.Layout.CanvasPixelSize);
    }

    [Fact]
    public void Participating_pt_text_requires_ppi_while_a_disabled_subtree_does_not_evaluate_it()
    {
        var document = TextDocument(new ContainerFontSize(24, ContainerFontSizeUnit.Pt));
        var error = Assert.Throws<ContainerLayoutException>(() => CreateBuilder().Build(document, Context(1000, 600)));
        Assert.False(string.IsNullOrWhiteSpace(error.Path));
        var disabled = document with
        {
            Layout = document.Layout with
            {
                InfoBars =
                [
                    new LayoutInfoBar("bar",
                        new LayoutContainer("root")
                        {
                            Children = [new LayoutChildSlot(new LayoutLeaf("text") { Enabled = false })],
                        })
                ],
            }
        };

        var plan = CreateBuilder().Build(disabled, Context(1000, 600));
        Assert.Empty(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>());
    }

    [Theory]
    [InlineData(2d, 0d)]
    [InlineData(0d, 0.1d)]
    public void Rounded_and_subpixel_decoration_uses_the_native_shape_primitive(double radius, double strokeWidth)
    {
        var document = TextDocument(new ContainerFontSize(18, ContainerFontSizeUnit.Du)) with
        {
            Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
            {
                ["root"] = new(White, Black, strokeWidth, radius),
            },
        };

        var plan = CreateBuilder().Build(document, Context(1000, 600));
        var decoration = Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeDividerInfoBarItem>());
        Assert.Equal(radius, decoration.Decoration!.CornerRadiusPx);
        Assert.Equal(strokeWidth, decoration.Decoration.StrokeWidthPx);
    }

    [Fact]
    public void Missing_glyphs_in_the_requested_font_fail_with_the_node_path_instead_of_drawing_notdef()
    {
        var document = TextDocument(new ContainerFontSize(18, ContainerFontSizeUnit.Du)) with
        {
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = Text("中文", 18),
            },
        };
        var error = Assert.Throws<ContainerLayoutException>(() => CreateBuilder().Build(document, Context(1000, 600)));
        Assert.Contains("text", error.Path, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    [Fact]
    public void Collapsed_blank_text_skips_font_and_ppi_resolution_but_kept_blank_text_requires_ppi()
    {
        var blank = TextDocument(new ContainerFontSize(24, ContainerFontSizeUnit.Pt)) with
        {
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = new ContainerTextPaint(" \t ", "font.not-registered",
                    new ContainerFontSize(24, ContainerFontSizeUnit.Pt), Black),
            },
        };
        var collapsed = CreateBuilder().Build(blank, Context(1000, 600));
        Assert.Empty(collapsed.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
            .OfType<NativeTextInfoBarItem>());

        var kept = blank with
        {
            Layout = blank.Layout with
            {
                InfoBars =
                [
                    new LayoutInfoBar("bar",
                        new LayoutContainer("root")
                        {
                            Children =
                            [
                                new LayoutChildSlot(new LayoutLeaf("text")
                                {
                                    EmptyBehavior = LayoutEmptyBehavior.Keep
                                })
                            ],
                        })
                ],
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = new ContainerTextPaint(" \t ", "font.montserrat.regular",
                    new ContainerFontSize(24, ContainerFontSizeUnit.Pt), Black),
            },
        };
        var error = Assert.Throws<ContainerLayoutException>(() => CreateBuilder().Build(kept, Context(1000, 600)));
        Assert.Contains("PPI", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static ContainerPaintDocument Classic()
    {
        var textGroup = Vertical("text-group", 4, Leaf("title"), Leaf("camera"));
        var metadata  = Vertical("metadata", 4, Leaf("settings"), Leaf("date"));
        var logoGroup = new LayoutContainer("logo-group")
        {
            Gap = 12,
            Children =
            [
                Leaf("logo") with { Width = LayoutAxisSize.Fixed(56), Height = LayoutAxisSize.Fixed(56) },
                new(metadata)
            ],
        };
        return new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars =
                [
                    new("bar",
                        new LayoutContainer("root")
                        {
                            Gap      = 18,
                            Children = [new(textGroup) { Width = LayoutAxisSize.Fill() }, new(logoGroup)],
                        })
                ],
                Placements =
                [
                    new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Fixed(120))
                    {
                        Inset = DuInsets.Uniform(18)
                    }
                ],
                Frame = new ContainerFrame { Bottom = ContainerFrameEdge.InfoBar("bottom") },
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["title"]    = Text("NIKON Z 8", 28),
                ["camera"]   = Text("NIKKOR Z 24-70mm f/2.8 S", 14),
                ["settings"] = Text("f/2.8   1/250s   ISO 100", 14),
                ["date"]     = Text("2026.10.26", 12),
                ["logo"]     = new ContainerGraphicPaint("brand.nikon", new DuSize(56, 56)),
            },
            SurfaceColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal) { ["bottom"] = White },
        };
    }

    private static ContainerPaintDocument Impression()
    {
        string[] keys        = ["aperture", "shutter", "iso"];
        var      cells       = new List<LayoutChildSlot>();
        var      decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal);
        for (var row = 0; row < keys.Length; row++)
        {
            var key = keys[row];
            var label = new LayoutContainer(key + "-label")
            {
                Padding = DuInsets.Uniform(5), Children = [Leaf(key + "-text")]
            };
            cells.Add(new(label) { Row = row, Column = 0 });
            cells.Add(Leaf(key + "-value") with { Row = row, Column = 1 });
            decorations.Add(key + "-label", new(White, Black, 1));
        }

        var grid = new LayoutContainer("parameters")
        {
            Kind     = LayoutContainerKind.Grid,
            Gap      = 10,
            Columns  = [LayoutAxisSize.Content(), LayoutAxisSize.Content()],
            Rows     = [LayoutAxisSize.Content(), LayoutAxisSize.Content(), LayoutAxisSize.Content()],
            Children = cells,
        };
        return new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars =
                [
                    new("bar", Vertical("root", 14,
                            Leaf("logo") with { Width = LayoutAxisSize.Fixed(110), Height = LayoutAxisSize.Fixed(55) },
                            Leaf("title"), new(grid)) with
                        {
                            Padding = DuInsets.Uniform(8)
                        })
                ],
                Placements =
                [
                    new FrameContainerPlacement("left", "bar", LayoutAxisSize.Content(max: 420))
                    {
                        Inset = DuInsets.Uniform(18)
                    }
                ],
                Frame = new ContainerFrame { Left = ContainerFrameEdge.InfoBar("left") },
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["logo"]           = new ContainerGraphicPaint("brand.nikon", new DuSize(110, 55)),
                ["title"]          = Text("ACROSS THE MOUNTAINS", 17),
                ["aperture-text"]  = Text("F", 14),
                ["aperture-value"] = Text("2.8", 18),
                ["shutter-text"]   = Text("S", 14),
                ["shutter-value"]  = Text("1/250s", 18),
                ["iso-text"]       = Text("ISO", 14),
                ["iso-value"]      = Text("100", 18),
            },
            Decorations   = decorations,
            SurfaceColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal) { ["left"] = White },
        };
    }

    private static ContainerPaintDocument Overlay() => new()
    {
        Layout = new ContainerLayoutDocument
        {
            InfoBars = [new("bar", Vertical("root", 5, Leaf("camera"), Leaf("lens"), Leaf("settings")))],
            Placements =
            [
                new OverlayContainerPlacement("overlay", "bar")
                {
                    Anchor = OverlayAnchor.BottomRight, OffsetX = -24, OffsetY = -24, Inset = DuInsets.Uniform(10),
                }
            ],
        },
        Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
        {
            ["camera"]   = Text("FUJIFILM X-T5", 24, White),
            ["lens"]     = Text("XF 23mm F1.4 R LM WR", 14, White),
            ["settings"] = Text("f/1.4   1/500s   ISO 125", 14, White),
        },
        Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
        {
            ["root"] = new(new ArgbColor(210, 25, 36, 42)),
        },
    };

    private static ContainerPaintDocument TextDocument(ContainerFontSize size) => OverlayDocument(
        new LayoutContainer("root") { Children = [Leaf("text")] },
        new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
        {
            ["text"] = new ContainerTextPaint("Container text", "font.montserrat.regular", size, Black),
        });

    private static ContainerPaintDocument
        OverlayDocument(LayoutContainer root, IReadOnlyDictionary<string, ContainerLeafPaint> leaves) => new()
    {
        Layout = new ContainerLayoutDocument
        {
            InfoBars = [new("bar", root)],
            Placements =
            [
                new OverlayContainerPlacement("overlay", "bar")
                {
                    Width  = LayoutAxisSize.Fixed(100),
                    Height = LayoutAxisSize.Fixed(80),
                    Anchor = OverlayAnchor.TopLeft,
                }
            ],
        },
        Leaves = leaves,
    };

    private static ContainerTextPaint Text(string text, double size, ArgbColor? color = null) =>
        new(text, "font.montserrat.regular", new ContainerFontSize(size, ContainerFontSizeUnit.Du), color ?? Black);

    private static LayoutChildSlot Leaf(string id) => new(new LayoutLeaf(id));

    private static LayoutContainer Vertical(string id, double gap, params LayoutChildSlot[] children) => new(id)
    {
        Direction = LayoutStackDirection.Vertical, Gap = gap, Children = children,
    };

    private static ContainerOutputContext Context(int width, int height) =>
        new(new RasterImageSize(width, height), new RasterImageSize(width, height));

    private static ContainerNativePlanBuilder CreateBuilder() => new(
        new ContainerPlacementResolver(new ContainerLayoutEngine()),
        new FontRegistry(), new LogoRegistry(), new NativeTextMeasurementService());

    private static ContainerNativeRenderer CreateRenderer()
    {
        var serializer = new NativeRenderContractSerializer();
        return new(serializer, new NativeImageExportWriter(serializer));
    }

    private static NativeTextInfoBarItem NativeText(ContainerNativePlan plan) =>
        Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>());

    private static LayoutBox Find(LayoutBox root, string id)
    {
        if (root.NodeId == id)
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            var found = FindOrNull(child, id);
            if (found is not null)
            {
                return found;
            }
        }

        throw new InvalidOperationException("Missing fixture node " + id);
    }

    private static LayoutBox? FindOrNull(LayoutBox root, string id) => root.NodeId == id
        ? root
        : root.Children.Select(child => FindOrNull(child, id)).FirstOrDefault(child => child is not null);

    private static LoadedImage CreateSource(string name, int width, int height)
    {
        var path = Path.Combine(Artifacts.Value, name + ".png");
        using (var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888,
                   AlphaFormat.Premul))
        {
            using (var frame = bitmap.Lock())
            {
                var row = new byte[width * 4];
                for (var y = 0; y < height; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var offset   = x * 4;
                        var hillside = y > height * 0.66 + Math.Sin(x * 0.009) * height * 0.07;
                        row[offset]     = (byte)(hillside ? 62 : 110 + y * 60 / height);
                        row[offset + 1] = (byte)(hillside ? 83 : 132 + y * 45 / height);
                        row[offset + 2] = (byte)(hillside ? 70 : 105 + x * 55 / width);
                        row[offset + 3] = 255;
                    }

                    Marshal.Copy(row, 0, IntPtr.Add(frame.Address, y * frame.RowBytes), row.Length);
                }
            }

            bitmap.Save(path, PngBitmapEncoderOptions.Default);
        }

        return new ImageService(new NormalMetadata()).Open(path);
    }

    private sealed class NormalMetadata : IImageMetadataSource
    {
        public ImageMetadata Read(ImageMetadataReadRequest request) => new() { Orientation = 1 };
    }

    private static string CreateArtifactDirectory()
    {
        var requested = Environment.GetEnvironmentVariable("PARERGON_CONTAINER_RENDER_ARTIFACT_DIR");
        var root      = string.IsNullOrWhiteSpace(requested) ? Path.GetTempPath() : requested;
        return Directory.CreateDirectory(Path.Combine(root, "container-render-" + Guid.NewGuid().ToString("N")))
            .FullName;
    }

    private static WriteableBitmap DecodeBitmap(string path)
    {
        var size      = ImageDimensionReader.Read(File.ReadAllBytes(path), ImageFileFormat.Png);
        var pathBytes = Encoding.UTF8.GetBytes(path);
        var pin       = GCHandle.Alloc(pathBytes, GCHandleType.Pinned);
        try
        {
            var request = new NativeThumbnailRequestRaw
            {
                SourceImageFormat  = NativePreviewSourceImageFormat.Png,
                Orientation        = NativePreviewImageOrientation.Normal,
                ColorConfiguration = NativePreviewColorConfiguration.SourceIccToSrgb,
                TargetLongEdge     = checked((uint)Math.Max(size.Width, size.Height)),
                SourcePathUtf8     = pin.AddrOfPinnedObject(),
                SourcePathSize     = checked((ulong)pathBytes.Length),
            };
            using var frame = ManagedNativePreviewFrameFactory.CreateThumbnailFrameFromFile(in request);
            return NativePreviewFrameBitmapBridge.Create(frame);
        }
        finally
        {
            pin.Free();
        }
    }

    private static byte[] Pixels(WriteableBitmap bitmap)
    {
        using var frame     = bitmap.Lock();
        var       rowLength = bitmap.PixelSize.Width * 4;
        var       result    = new byte[rowLength * bitmap.PixelSize.Height];
        for (var row = 0; row < bitmap.PixelSize.Height; row++)
        {
            Marshal.Copy(IntPtr.Add(frame.Address, row * frame.RowBytes), result, row * rowLength, rowLength);
        }

        return result;
    }

    private readonly record struct Rgba(byte Red, byte Green, byte Blue, byte Alpha);

    private static void AssertFourBorderPixels(WriteableBitmap bitmap, DuRect box, double scale)
    {
        var left    = (int)Math.Ceiling(box.X * scale);
        var top     = (int)Math.Ceiling(box.Y * scale);
        var right   = (int)Math.Floor(box.Right * scale);
        var bottom  = (int)Math.Floor(box.Bottom * scale);
        var centerX = (left + right - 1) / 2;
        var centerY = (top + bottom - 1) / 2;
        var samples = new[]
        {
            (X: left, Y: centerY, Coverage: Overlap(left, box.X * scale, (box.X + 1) * scale)),
            (X: right - 1, Y: centerY, Coverage: Overlap(right - 1, (box.Right - 1) * scale, box.Right * scale)),
            (X: centerX, Y: top, Coverage: Overlap(top, box.Y * scale, (box.Y + 1) * scale)),
            (X: centerX, Y: bottom - 1,
                Coverage: Overlap(bottom - 1, (box.Bottom - 1) * scale, box.Bottom * scale)),
        };
        foreach (var (x, y, coverage) in samples)
        {
            var color = Pixel(bitmap, x, y);
            Assert.True(coverage > 0, "The selected edge pixel must intersect the declared stroke.");
            Assert.InRange((int)color.Red, Blend(Black.Red, coverage) - 2, Blend(Black.Red, coverage) + 2);
            Assert.InRange((int)color.Green, Blend(Black.Green, coverage) - 2, Blend(Black.Green, coverage) + 2);
            Assert.InRange((int)color.Blue, Blend(Black.Blue, coverage) - 2, Blend(Black.Blue, coverage) + 2);
        }

        static double Overlap(int pixel, double start, double end) =>
            Math.Max(0, Math.Min(pixel + 1, end) - Math.Max(pixel, start));

        static int Blend(byte channel, double coverage)
        {
            var encoded = channel / 255d;
            var linear  = encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);
            var mixed   = linear * coverage + 1 - coverage;
            return (int)Math.Round(
                255 * (mixed <= 0.0031308 ? 12.92 * mixed : 1.055 * Math.Pow(mixed, 1 / 2.4) - 0.055));
        }
    }

    private static Rgba Pixel(WriteableBitmap bitmap, int x, int y)
    {
        using var frame = bitmap.Lock();
        var       pixel = new byte[4];
        Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes + x * 4), pixel, 0, 4);
        return new(pixel[2], pixel[1], pixel[0], pixel[3]);
    }

    private static int CountDarkPixels(WriteableBitmap bitmap, int x, int y, int width, int height)
    {
        var bytes = Pixels(bitmap);
        var count = 0;
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                var offset = (row * bitmap.PixelSize.Width + column) * 4;
                if (bytes[offset] < 60 && bytes[offset + 1] < 60 && bytes[offset + 2] < 60)
                {
                    count++;
                }
            }
        }

        return count;
    }

    [Fact]
    public Task Cross_and_dot_connectors_render_with_tinting_and_anti_aliased_round_shapes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var crossRoot = new LayoutContainer("cross-root")
            {
                Direction      = LayoutStackDirection.Horizontal,
                CrossAlignment = LayoutAlignment.Center,
                Gap            = 8,
                Separator      = new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Cross, ShortSideRatio = 0.5 },
                Children =
                [
                    new LayoutChildSlot(new LayoutLeaf("first"))
                    {
                        Width = LayoutAxisSize.Fixed(20), Height = LayoutAxisSize.Fixed(40),
                    },
                    new LayoutChildSlot(new LayoutLeaf("second"))
                    {
                        Width = LayoutAxisSize.Fixed(20), Height = LayoutAxisSize.Fixed(40),
                    },
                ],
            };
            var tint = new ArgbColor(180, 220, 40, 40);
            var crossDocument = OverlayDocument(crossRoot,
                new Dictionary<string, ContainerLeafPaint>
                {
                    ["first"]  = new ContainerRectanglePaint(new DuSize(20, 40), Black),
                    ["second"] = new ContainerRectanglePaint(new DuSize(20, 40), Black),
                }) with
            {
                Decorations     = new Dictionary<string, ContainerDecoration> { ["cross-root"] = new(White) },
                SeparatorColors = new Dictionary<string, ArgbColor> { ["cross-root"] = tint },
                SeparatorKinds  = new Dictionary<string, LayoutSeparatorKind> { ["cross-root"] = LayoutSeparatorKind.Cross },
            };
            var source   = CreateSource("connector-render", 800, 600);
            var renderer = CreateRenderer();
            var crossPlan = CreateBuilder().Build(crossDocument, Context(800, 600));
            var crossLogo = Assert.Single(crossPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items)
                .OfType<NativeLogoInfoBarItem>());
            Assert.Equal("connector.cross", crossLogo.Logo.AssetId);
            Assert.Equal(new ArgbColor(255, 220, 40, 40), crossLogo.Logo.TintColor);
            Assert.Equal(180d / 255d, crossLogo.Logo.Opacity!.Value, 3);
            using (var crossPreview = renderer.RenderPreview(crossPlan, source, TestContext.Current.CancellationToken))
            {
                // 确认跨两个色块中央区域的 SVG cross 确实被着色为偏红像素而非纯黑或空白。
                var cx = (int)Math.Round(crossLogo.Bounds.X + crossLogo.Bounds.Width / 2);
                var cy = (int)Math.Round(crossLogo.Bounds.Y + crossLogo.Bounds.Height / 2);
                var centerPixel = Pixel(crossPreview, cx, cy);
                Assert.True(centerPixel.Red > centerPixel.Blue + 30,
                    $"Expected tinted cross pixel to be reddish, got {centerPixel}");
            }

            var dotRoot = crossRoot with
            {
                Id        = "dot-root",
                Separator = new LayoutSeparator(0) { Kind = LayoutSeparatorKind.Dot, ShortSideRatio = 0.25 },
            };
            var dotDocument = OverlayDocument(dotRoot,
                new Dictionary<string, ContainerLeafPaint>
                {
                    ["first"]  = new ContainerRectanglePaint(new DuSize(20, 40), Black),
                    ["second"] = new ContainerRectanglePaint(new DuSize(20, 40), Black),
                }) with
            {
                Decorations     = new Dictionary<string, ContainerDecoration> { ["dot-root"] = new(White) },
                SeparatorColors = new Dictionary<string, ArgbColor> { ["dot-root"] = new ArgbColor(255, 20, 120, 220) },
                SeparatorKinds  = new Dictionary<string, LayoutSeparatorKind> { ["dot-root"] = LayoutSeparatorKind.Dot },
            };
            var dotPlan = CreateBuilder().Build(dotDocument, Context(800, 600));
            var dotItem = Assert.Single(dotPlan.Composition.InfoBarPlacements.SelectMany(p => p.Items)
                .OfType<NativeDividerInfoBarItem>(), item => item.Color.Blue == 220);
            Assert.NotNull(dotItem.Decoration);
            Assert.True(dotItem.Decoration!.CornerRadiusPx > 0);
            using var dotPreview = renderer.RenderPreview(dotPlan, source, TestContext.Current.CancellationToken);
            var dx = (int)Math.Round(dotItem.Bounds.X + dotItem.Bounds.Width / 2);
            var dy = (int)Math.Round(dotItem.Bounds.Y + dotItem.Bounds.Height / 2);
            var dotCenter = Pixel(dotPreview, dx, dy);
            Assert.True(dotCenter.Blue > dotCenter.Red + 80, $"Expected blue dot center, got {dotCenter}");
            return Task.CompletedTask;
        });
}
