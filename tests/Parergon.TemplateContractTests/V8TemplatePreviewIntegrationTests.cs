using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Xunit;
using ArgbColor = Parergon.App.Models.Templates.ArgbColor;

namespace Parergon.TemplateContractTests;

public sealed class V8TemplatePreviewIntegrationTests {
    [Theory]
    [InlineData("DSC_0411-3.jpg")]
    [InlineData("_DSC9219-2.png")]
    public Task Formal_v8_template_renders_real_metadata_and_keeps_full_geometry_while_displaying_a_proxy(string file) =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new Fixture();
            var document = await fixture.BuiltInAsync();
            var result = await fixture.Services.GetRequiredService<ITemplatePreviewService>().RenderAsync(
                document.CurrentRevision.Snapshot, Photo(file), 300, 1000, TestContext.Current.CancellationToken);
            using var bitmap = result.Bitmap;
            var oriented = PreviewImageGeometry.GetOrientedPixelSize(result.Source);
            Assert.Equal(oriented, result.Plan.OutputContext.OrientedSourceSize);
            Assert.Equal(oriented, result.Plan.OutputContext.TargetPhotoSize);
            Assert.Equal(oriented.Width, result.Plan.Composition.Layout.ImageBounds.Width);
            Assert.Equal(oriented.Height, result.Plan.Composition.Layout.ImageBounds.Height);
            Assert.Equal(1000, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
            Assert.True(result.Source.Metadata.CameraModel is not null, string.Join(Environment.NewLine, result.Source.Metadata.Warnings));
            var texts = Texts(result.Plan);
            Assert.Contains(texts, text => text.Text.Length > 0);
            Assert.All(texts, text => { Assert.False(text.SyntheticItalic); Assert.False(text.SyntheticBold); });
            Assert.Equal(8, document.CurrentRevision.Snapshot.Definition.FormatVersion);
            bitmap.Save(Path.Combine(fixture.Artifacts, Path.GetFileNameWithoutExtension(file) + "-v8-preview.png"), PngBitmapEncoderOptions.Default);
        });

    [Fact]
    public Task Edited_structure_saved_and_reopened_produces_identical_native_composition_and_export_pixels() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new Fixture();
            var original = await fixture.BuiltInAsync();
            var studio = fixture.Services.GetRequiredService<StudioWorkspaceViewModel>();
            studio.OpenDraft(StudioDraft.FromLibrary(original));
            studio.SelectedNode = studio.RootNodes[0];
            studio.AddTextCommand.Execute(null);
            var id = studio.SelectedNode!.NodeId;
            studio.NodeEditor!.LiteralText = "V8 ROUND TRIP";
            Assert.True(studio.TryApplyInputs());
            studio.SaveAsCommand.Execute(null);
            studio.SaveName = "V8 real-photo acceptance";
            await studio.ConfirmNameCommand.ExecuteAsync(null);
            Assert.False(studio.HasError, studio.ErrorMessage);
            var saved = await fixture.Repository.LoadAsync(studio.ActiveDraft!.SaveTarget!.TemplateId, TestContext.Current.CancellationToken);
            studio.CloseDraftCommand.Execute(null);
            studio.OpenDraft(StudioDraft.FromLibrary(saved));
            Assert.Equal(id, Find(studio.ActiveDraft!.WorkingDefinition.InfoBars[0].Root, id).NodeId);
            var source = fixture.Services.GetRequiredService<ImageService>().Open(Photo("DSC_0411-3.jpg"));
            var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
            // Explicitly select a smaller output photo; display and export still use this same captured plan.
            var target = new RasterImageSize(1200, Math.Max(1, (int)Math.Round(oriented.Height * 1200d / oriented.Width)));
            var context = new ContainerOutputContext(oriented, target, 300);
            var service = fixture.Services.GetRequiredService<TemplatePreviewService>();
            var serializer = fixture.Services.GetRequiredService<TemplateDocumentSerializer>();
            var before = service.BuildPlan(saved.CurrentRevision.Snapshot, source, context, TestContext.Current.CancellationToken);
            var after = service.BuildPlan(serializer.CreateSnapshot(studio.ActiveDraft.WorkingDefinition, studio.ActiveDraft.WorkingCapabilities),
                source, context, TestContext.Current.CancellationToken);
            var native = fixture.Services.GetRequiredService<NativeRenderContractSerializer>();
            Assert.Equal(native.SerializeCompositionUtf8(before.Composition), native.SerializeCompositionUtf8(after.Composition));
            Assert.Contains(Texts(after), text => text.Text == "V8 ROUND TRIP");
            var renderer = fixture.Services.GetRequiredService<ContainerNativeRenderer>();
            using var preview = renderer.RenderPreview(after, source, TestContext.Current.CancellationToken);
            var output = Path.Combine(fixture.Artifacts, "v8-roundtrip-export.png");
            renderer.Export(after, source, new NativeOutputImage(output, NativeImageFormat.Png));
            using var exported = new Bitmap(output);
            Assert.Equal(preview.PixelSize, exported.PixelSize);
            AssertPixelsClose(preview, exported);
            preview.Save(Path.Combine(fixture.Artifacts, "v8-roundtrip-preview.png"), PngBitmapEncoderOptions.Default);
        });

    [Fact]
    public Task Automatic_contrast_uses_the_photo_and_each_surface_without_container_decoration_feedback() =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var source = fixture.SolidSource("dark-source.png", new ArgbColor(255, 0, 0, 0));
            var document = StudioTestFixtures.Document().CurrentRevision.Snapshot;
            var root = (ContainerNode)document.Definition.InfoBars[0].Root;
            var text = new TextNode {
                NodeId = "contrast-text", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "AUTO" }] },
                TextStyle = new TextStyle { Foreground = StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground { Reference = ContrastReference.PlacementBackground }) },
            };
            var bar = document.Definition.InfoBars[0] with {
                Background = new SolidBackground { Color = "#FFFFFFFF" },
                Root = root with {
                    Background = new SolidBackground { Color = "#FF000000" },
                    Children = [new ChildSlot { Node = text }],
                },
            };
            var definition = document.Definition with { InfoBars = [bar] };
            var serializer = fixture.Services.GetRequiredService<TemplateDocumentSerializer>();
            var policy = new TemplateCapabilities { FormatVersion = 2, Rules = [] };
            var service = fixture.Services.GetRequiredService<TemplatePreviewService>();
            var context = new ContainerOutputContext(source.PixelSize, source.PixelSize);
            var placementPlan = service.BuildPlan(serializer.CreateSnapshot(definition, policy), source, context, TestContext.Current.CancellationToken);
            Assert.Equal(new ArgbColor(255, 0, 0, 0), Assert.Single(Texts(placementPlan)).Color);
            text = text with { TextStyle = new TextStyle {
                Foreground = StyleValue<ForegroundSpec>.Explicit(new AutoContrastForeground { Reference = ContrastReference.Photo }),
            }};
            definition = definition with { InfoBars = [bar with { Root = root with { Children = [new ChildSlot { Node = text }] } }] };
            var photoPlan = service.BuildPlan(serializer.CreateSnapshot(definition, policy), source, context, TestContext.Current.CancellationToken);
            Assert.Equal(new ArgbColor(255, 255, 255, 255), Assert.Single(Texts(photoPlan)).Color);
        });

    [Fact]
    public Task Pt_requires_output_ppi_and_proxy_scaling_never_changes_layout_or_saved_intent() => AvaloniaTestRuntime.RunAsync(async () => {
        using var fixture = new Fixture();
        var source = fixture.SolidSource("ppi-source.png", new ArgbColor(255, 100, 130, 170));
        var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var definition = snapshot.Definition with {
            RootTextStyle = snapshot.Definition.RootTextStyle with {
                FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 24, Unit = FontSizeUnit.Pt }),
            },
        };
        var root = (ContainerNode)definition.InfoBars[0].Root;
        definition = definition with { InfoBars = [definition.InfoBars[0] with { Root = root with {
            Children = [new ChildSlot { Node = new TextNode { NodeId = "ppi", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "24 pt" }] } } }],
        }}] };
        var serializer = fixture.Services.GetRequiredService<TemplateDocumentSerializer>();
        snapshot = serializer.CreateSnapshot(definition, new TemplateCapabilities { FormatVersion = 2, Rules = [] });
        var service = fixture.Services.GetRequiredService<TemplatePreviewService>();
        Assert.Throws<ContainerLayoutException>(() => service.BuildPlan(snapshot, source, new ContainerOutputContext(source.PixelSize, source.PixelSize), TestContext.Current.CancellationToken));
        var result = await service.RenderAsync(snapshot, source.SourcePath, 300, 300, TestContext.Current.CancellationToken);
        using var display = result.Bitmap;
        Assert.Equal(100, Assert.Single(Texts(result.Plan)).FontSizePx, 6);
        Assert.Equal(300, Math.Max(display.PixelSize.Width, display.PixelSize.Height));
        Assert.Equal(FontSizeUnit.Pt, snapshot.Definition.RootTextStyle.FontSize!.Value!.Unit);
        Assert.Equal(24, snapshot.Definition.RootTextStyle.FontSize.Value.Value);
    });

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public Task Swapped_exif_axes_use_the_same_oriented_dimensions_for_preview_and_export(int orientation) =>
        AvaloniaTestRuntime.RunAsync(() => {
            using var fixture = new Fixture();
            var original = fixture.Services.GetRequiredService<ImageService>().Open(Photo("DSC_0411-3.jpg"));
            var source = original.WithMetadata(new ImageMetadata { Orientation = orientation, CameraModel = "Rotated photo" });
            var oriented = PreviewImageGeometry.GetOrientedPixelSize(source);
            Assert.Equal(original.PixelSize.Height, oriented.Width);
            var target = new RasterImageSize(400, (int)Math.Round(oriented.Height * 400d / oriented.Width));
            var plan = fixture.Services.GetRequiredService<TemplatePreviewService>().BuildPlan(
                StudioTestFixtures.Document().CurrentRevision.Snapshot, source, new ContainerOutputContext(oriented, target),
                TestContext.Current.CancellationToken);
            var renderer = fixture.Services.GetRequiredService<ContainerNativeRenderer>();
            var output = new NativeOutputImage(Path.Combine(fixture.Artifacts, $"oriented-{orientation}.png"), NativeImageFormat.Png);
            Assert.Equal(oriented, renderer.CreateExportRequest(plan, source, output).Input.PixelSize);
            using var preview = renderer.RenderPreview(plan, source, TestContext.Current.CancellationToken);
            renderer.Export(plan, source, output);
            using var exported = new Bitmap(output.Path);
            Assert.Equal(preview.PixelSize, exported.PixelSize);
            AssertPixelsClose(preview, exported);
        });

    [Fact]
    public Task Rounded_display_photo_clamps_its_maximum_corner_radius_after_integer_rounding() => AvaloniaTestRuntime.RunAsync(() => {
        using var fixture = new Fixture();
        var source = fixture.SolidSource("radius-source.png", new ArgbColor(255, 50, 90, 140));
        var snapshot = StudioTestFixtures.Document().CurrentRevision.Snapshot;
        var serializer = fixture.Services.GetRequiredService<TemplateDocumentSerializer>();
        var definition = snapshot.Definition with { Canvas = snapshot.Definition.Canvas with { PhotoCornerRadius = 300 } };
        snapshot = serializer.CreateSnapshot(definition, snapshot.Capabilities);
        var plan = fixture.Services.GetRequiredService<TemplatePreviewService>().BuildPlan(snapshot, source,
            new ContainerOutputContext(source.PixelSize, source.PixelSize), TestContext.Current.CancellationToken);
        using var preview = fixture.Services.GetRequiredService<ContainerNativeRenderer>().RenderPreview(plan, source, 102,
            TestContext.Current.CancellationToken);
        Assert.Equal(102, Math.Max(preview.PixelSize.Width, preview.PixelSize.Height));
    });

    [Fact]
    public Task Metadata_backend_failure_cannot_be_silently_hidden_as_missing_content_or_orientation() => AvaloniaTestRuntime.RunAsync(() => {
        using var fixture = new Fixture();
        var source = fixture.SolidSource("metadata-error.png", new ArgbColor(255, 50, 90, 140))
            .WithMetadata(new ImageMetadata { ReadError = "Backend unavailable" });
        var error = Assert.Throws<ContainerLayoutException>(() => fixture.Services.GetRequiredService<TemplatePreviewService>().BuildPlan(
            StudioTestFixtures.Document().CurrentRevision.Snapshot, source, new ContainerOutputContext(source.PixelSize, source.PixelSize),
            TestContext.Current.CancellationToken));
        Assert.Contains("source.metadata", error.Message);
        Assert.Contains("Backend unavailable", error.Message);
    });

    private static string Photo(string name) => Path.Combine(AppContext.BaseDirectory, "photos", name);
    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) => plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>().ToArray();
    private static DesignNode Find(DesignNode node, string id) => node.NodeId == id ? node : node is ContainerNode container
        ? container.Children.Select(slot => { try { return Find(slot.Node, id); } catch (KeyNotFoundException) { return null; } }).FirstOrDefault(found => found is not null)
            ?? throw new KeyNotFoundException(id) : throw new KeyNotFoundException(id);

    private static void AssertPixelsClose(WriteableBitmap expected, Bitmap actual) {
        using var frame = expected.Lock();
        var stride = expected.PixelSize.Width * 4;
        var bytes = new byte[stride * expected.PixelSize.Height];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { actual.CopyPixels(new Avalonia.PixelRect(0, 0, actual.PixelSize.Width, actual.PixelSize.Height), pin.AddrOfPinnedObject(), bytes.Length, stride); }
        finally { pin.Free(); }
        for (var y = 0; y < expected.PixelSize.Height; y += Math.Max(1, expected.PixelSize.Height / 31)) {
            for (var x = 0; x < expected.PixelSize.Width; x += Math.Max(1, expected.PixelSize.Width / 31)) {
                for (var channel = 0; channel < 4; channel++) {
                    Assert.InRange(Math.Abs(Marshal.ReadByte(frame.Address, y * frame.RowBytes + x * 4 + channel) - bytes[y * stride + x * 4 + channel]), 0, 2);
                }
            }
        }
    }

    private sealed class Fixture : IDisposable {
        private readonly string _temporaryParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.V8Preview"));
        private readonly string _root;
        public Fixture() {
            _root = Path.Combine(_temporaryParent, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            Artifacts = Environment.GetEnvironmentVariable("PARERGON_V8_PREVIEW_ARTIFACT_DIR") ?? _root;
            Directory.CreateDirectory(Artifacts);
            Services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(new TemplateExitPreferences(preferencePath: null))
                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_root, "library") })
                .BuildServiceProvider();
        }
        public ServiceProvider Services { get; }
        public string Artifacts { get; }
        public ITemplateLibraryRepository Repository => Services.GetRequiredService<ITemplateLibraryRepository>();
        public Task<TemplateLibraryDocument> BuiltInAsync() => Repository.LoadAsync("builtin.classic-camera-v8", TestContext.Current.CancellationToken);
        public LoadedImage SolidSource(string name, ArgbColor color) {
            var path = Path.Combine(_root, name);
            using var bitmap = new WriteableBitmap(new PixelSize(1000, 600), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var frame = bitmap.Lock()) {
                var row = new byte[4000];
                for (var x = 0; x < 1000; x++) { row[x * 4] = color.Blue; row[x * 4 + 1] = color.Green; row[x * 4 + 2] = color.Red; row[x * 4 + 3] = color.Alpha; }
                for (var y = 0; y < 600; y++) Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
            }
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
            return Services.GetRequiredService<ImageService>().Open(path);
        }
        public void Dispose() {
            Services.Dispose();
            var resolved = Path.GetFullPath(_root);
            if (resolved.StartsWith(_temporaryParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(resolved)) Directory.Delete(resolved, recursive: true);
        }
    }
}
