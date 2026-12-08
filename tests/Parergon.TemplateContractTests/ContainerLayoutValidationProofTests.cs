using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;
using ArgbColor = Parergon.App.Models.Templates.ArgbColor;

namespace Parergon.TemplateContractTests;

public sealed class ContainerLayoutValidationProofTests
{
    private static readonly ArgbColor Black = new(255, 0, 0, 0);

    [Fact]
    public void Validated_proof_types_have_no_public_constructors()
    {
        Assert.Empty(typeof(ValidatedLayoutTree).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(ValidatedLayoutDocument).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(ValidatedPaintDocument).GetConstructors(BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact]
    public void PlacementResolver_validates_document_and_each_info_bar_once_even_for_reused_info_bar()
    {
        var root = new LayoutContainer("root")
        {
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("leaf"))
                {
                    Width = LayoutAxisSize.Fixed(40), Height = LayoutAxisSize.Fixed(20),
                },
            ],
        };
        var document = new ContainerLayoutDocument
        {
            InfoBars = [new LayoutInfoBar("bar", root)],
            Placements =
            [
                new FrameContainerPlacement("top", "bar", LayoutAxisSize.Fixed(20)),
                new FrameContainerPlacement("bottom", "bar", LayoutAxisSize.Fixed(20)),
                new OverlayContainerPlacement("overlay", "bar")
                {
                    Width = LayoutAxisSize.Fixed(60), Height = LayoutAxisSize.Fixed(30),
                },
            ],
            Frame = new ContainerFrame
            {
                Top = ContainerFrameEdge.InfoBar("top"), Bottom = ContainerFrameEdge.InfoBar("bottom"),
            },
        };

        var       resolver = new ContainerPlacementResolver(new ContainerLayoutEngine());
        using var scope    = ContainerLayoutValidationObserver.BeginScope();
        var layout = resolver.Resolve(document, new RasterImageSize(1000, 600),
            new FixedLeafMeasurer(new DuSize(40, 20)));

        Assert.Equal(3, layout.Placements.Count);
        Assert.Equal(1, scope.DocumentValidations);
        Assert.Equal(1, scope.TreeValidations);
    }

    [Fact]
    public void PlanBuilder_with_text_fitting_validates_layout_and_paint_targets_once_across_all_fitting_passes()
    {
        var document = CreateOverlayTextDocument(
            "iPhone 15 Pro Max back triple camera 6.86mm f/1.78",
            boxWidth: 40);
        var builder = new ContainerNativePlanBuilder(
            new ContainerPlacementResolver(new ContainerLayoutEngine()),
            new FontRegistry(),
            new LogoRegistry(),
            new CountingTextMeasurement()) { FitsText = true, };

        using var scope = ContainerLayoutValidationObserver.BeginScope();
        var       plan  = builder.Build(document, DefaultOutput());

        Assert.Equal(1, scope.DocumentValidations);
        Assert.Equal(1, scope.TreeValidations);
        Assert.Equal(1, scope.PaintTargetValidations);

        var rendered = Assert.Single(
            plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>());
        Assert.DoesNotContain("back triple camera", rendered.Text, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("…", rendered.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void InspectFit_measures_fitting_document_once_and_validates_overflowing_document_once()
    {
        var measurer = new CountingTextMeasurement();
        var builder = new ContainerNativePlanBuilder(
            new ContainerPlacementResolver(new ContainerLayoutEngine()),
            new FontRegistry(),
            new LogoRegistry(),
            measurer);
        var output = DefaultOutput();

        var       fittingDoc = CreateOverlayTextDocument("OK", boxWidth: 200);
        using var scope      = ContainerLayoutValidationObserver.BeginScope();
        var       okReport   = builder.InspectFit(fittingDoc, output);

        Assert.True(okReport.Fits);
        Assert.Equal(0, okReport.OverflowDu);
        Assert.Equal(1, okReport.TextScale);
        Assert.False(okReport.Simplified);
        Assert.False(okReport.Truncated);
        Assert.Equal(1, measurer.Calls);
        Assert.Equal(1, scope.DocumentValidations);
        Assert.Equal(1, scope.TreeValidations);
        Assert.Equal(0, scope.PaintTargetValidations);

        scope.Reset();
        measurer.Reset();
        var overflowDoc = CreateOverlayTextDocument(
            "iPhone 15 Pro Max back triple camera 6.86mm f/1.78",
            boxWidth: 60);
        var overflowReport = builder.InspectFit(overflowDoc, output);

        Assert.False(overflowReport.Fits);
        Assert.True(overflowReport.OverflowDu > 0);
        Assert.Equal(ContainerNativePlanBuilder.MinimumTextScale, overflowReport.TextScale);
        Assert.True(overflowReport.Simplified);
        Assert.True(overflowReport.Truncated);
        Assert.Equal(1, scope.DocumentValidations);
        Assert.Equal(1, scope.TreeValidations);
        Assert.Equal(0, scope.PaintTargetValidations);
    }

    [Fact]
    public void ValidatedPaintDocument_rejects_mismatched_layout_reference_invalid_paint_targets_and_negative_radius()
    {
        var document        = CreateOverlayTextDocument("Hello", boxWidth: 200);
        var validatedLayout = ValidatedLayoutDocument.Validate(document.Layout);

        var mismatched = document with { Layout = document.Layout with { } };
        Assert.Throws<ArgumentException>(() => ValidatedPaintDocument.Validate(mismatched, validatedLayout));

        var badLeaf = document with
        {
            Leaves = new Dictionary<string, ContainerLeafPaint>(document.Leaves, StringComparer.Ordinal)
            {
                ["missing-leaf"] = document.Leaves["text"],
            },
        };
        var leafError = Assert.Throws<ContainerLayoutException>(() =>
            ValidatedPaintDocument.Validate(badLeaf, validatedLayout));
        Assert.StartsWith("paint.leaves[missing-leaf]", leafError.Path, StringComparison.Ordinal);

        var badDecoration = document with
        {
            Decorations = new Dictionary<string, ContainerDecoration>(StringComparer.Ordinal)
            {
                ["text"] = new(Black),
            },
        };
        var decorationError = Assert.Throws<ContainerLayoutException>(() =>
            ValidatedPaintDocument.Validate(badDecoration, validatedLayout));
        Assert.StartsWith("paint.decorations[text]", decorationError.Path, StringComparison.Ordinal);

        var badSeparator = document with
        {
            SeparatorColors = new Dictionary<string, ArgbColor>(StringComparer.Ordinal) { ["root"] = Black, },
        };
        var separatorError = Assert.Throws<ContainerLayoutException>(() =>
            ValidatedPaintDocument.Validate(badSeparator, validatedLayout));
        Assert.StartsWith("paint.separators[root]", separatorError.Path, StringComparison.Ordinal);

        var negativeRadius = document with { PhotoCornerRadiusDu = -1 };
        var radiusError = Assert.Throws<ContainerLayoutException>(() =>
            ValidatedPaintDocument.Validate(negativeRadius, validatedLayout));
        Assert.Equal("photo.cornerRadius", radiusError.Path);
    }

    [Fact]
    public Task TemplatePreviewService_BuildPlan_with_auto_contrast_validates_layout_once_across_both_passes()
    {
        return AvaloniaTestRuntime.RunAsync(async () =>
        {
            var tempRoot = Path.Combine(
                Path.GetTempPath(),
                "Parergon.ValidationProof",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                await using var services = new ServiceCollection()
                    .AddWatermarkApplication()
                    .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                    .AddSingleton(new ApplicationConfigurationService(null, null))
                    .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(tempRoot, "library") })
                    .BuildServiceProvider();

                var repository = services.GetRequiredService<ITemplateLibraryRepository>();
                var template = await repository.LoadAsync("builtin.classic-camera",
                    TestContext.Current.CancellationToken);

                var photoPath = Path.Combine(tempRoot, "sample.png");
                CreateSolidPng(photoPath, 200, 120, new ArgbColor(255, 240, 240, 240));
                var rawSource = services.GetRequiredService<ImageService>().Open(photoPath);
                var source = rawSource.WithMetadata(new ImageMetadataOverride
                {
                    HasCamera   = true,
                    CameraMake  = "Sony",
                    CameraModel = "ILCE-7M4",
                    HasLens     = true,
                    LensModel   = "FE 50mm F1.4 GM",
                }.ApplyTo(rawSource.Metadata));
                var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
                var output   = new ContainerOutputContext(oriented, oriented, outputPpi: 300);
                var previews = services.GetRequiredService<TemplatePreviewService>();

                using var scope = ContainerLayoutValidationObserver.BeginScope();
                var plan = previews.BuildPlan(template.CurrentRevision.Snapshot, source, output,
                    TestContext.Current.CancellationToken);

                Assert.NotNull(plan);
                Assert.Equal(1, scope.DocumentValidations);
                Assert.Equal(template.CurrentRevision.Snapshot.Definition.InfoBars.Length, scope.TreeValidations);
                Assert.Equal(2, scope.PaintTargetValidations);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        });
    }

    private static ContainerOutputContext DefaultOutput() =>
        new(new RasterImageSize(1000, 600), new RasterImageSize(1000, 600));

    private static ContainerPaintDocument CreateOverlayTextDocument(string text, double boxWidth)
    {
        var root = new LayoutContainer("root")
        {
            CrossAlignment = LayoutAlignment.Start,
            Children =
            [
                new LayoutChildSlot(new LayoutLeaf("text")),
            ],
        };
        return new ContainerPaintDocument
        {
            Layout = new ContainerLayoutDocument
            {
                InfoBars = [new LayoutInfoBar("bar", root)],
                Placements =
                [
                    new OverlayContainerPlacement("overlay", "bar")
                    {
                        Anchor = OverlayAnchor.TopLeft,
                        Width  = LayoutAxisSize.Fixed(boxWidth),
                        Height = LayoutAxisSize.Fixed(40),
                    },
                ],
            },
            Leaves = new Dictionary<string, ContainerLeafPaint>(StringComparer.Ordinal)
            {
                ["text"] = new ContainerTextPaint(text, "font.montserrat.regular",
                    new ContainerFontSize(20, ContainerFontSizeUnit.Du), Black),
            },
        };
    }

    private static void CreateSolidPng(string path, int width, int height, ArgbColor color)
    {
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var frame = bitmap.Lock())
        {
            var row = new byte[width * 4];
            for (var x = 0; x < width; x++)
            {
                row[x * 4]     = color.Blue;
                row[x * 4 + 1] = color.Green;
                row[x * 4 + 2] = color.Red;
                row[x * 4 + 3] = color.Alpha;
            }

            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
            }
        }

        bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    private sealed class FixedLeafMeasurer(DuSize size) : ILayoutLeafMeasurer
    {
        public LayoutLeafMeasurement Measure(LayoutLeaf leaf) => new(size);
    }

    private sealed class CountingTextMeasurement : ITextMeasurementService
    {
        public int Calls
        {
            get;
            private set;
        }

        public void Reset() => Calls = 0;

        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null)
        {
            Calls++;
            var advance = text.Length * fontSizePx * 0.5;
            return new TextMeasurement(advance, fontSizePx * 0.8, -fontSizePx * 0.2, fontSizePx, (uint)text.Length,
                new TextInkBounds(true, 0, -fontSizePx * 0.8, advance, fontSizePx * 0.2));
        }
    }
}
