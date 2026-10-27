using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BundledClassicContainerValidationTests {
    [Theory]
    [InlineData(CanvasSide.Bottom, 30d, 30d, 1060d, 580d, 30d, 530d, 1000d, 50d)]
    [InlineData(CanvasSide.Top, 30d, 50d, 1060d, 580d, 30d, 0d, 1000d, 50d)]
    [InlineData(CanvasSide.Left, 100d, 30d, 1130d, 560d, 0d, 30d, 100d, 500d)]
    [InlineData(CanvasSide.Right, 30d, 30d, 1130d, 560d, 1030d, 30d, 100d, 500d)]
    public void Four_sides_use_the_photo_axis_for_thickness_and_leave_corners_to_the_canvas(
        CanvasSide side, double photoX, double photoY, double canvasWidth, double canvasHeight,
        double barX, double barY, double barWidth, double barHeight) {
        var context = Context();
        var fixture = BundledClassicContainerFixture.Create(Metadata(), context, side);
        var plan = Builder().Build(fixture.Document, context);
        var placement = Assert.Single(plan.Layout.Placements);

        Assert.Equal(new DuRect(photoX, photoY, 1000, 500), plan.Layout.Photo);
        Assert.Equal(new DuRect(0, 0, canvasWidth, canvasHeight), plan.Layout.Canvas);
        Assert.Equal(new DuRect(barX, barY, barWidth, barHeight), placement.Bounds);
        Assert.Equal(placement.Bounds, placement.Clip);
        Assert.Equal(placement.Bounds, placement.Root.Bounds);
        Assert.Equal("frame." + side.ToString().ToLowerInvariant(), placement.Id);
        Assert.Equal(new RasterImageSize((int)(canvasWidth * 2), (int)(canvasHeight * 2)), plan.Layout.CanvasPixelSize);

        var lens = Find(placement.Root, "lens-model");
        var camera = Find(placement.Root, "camera-model");
        var parameters = Find(placement.Root, "shooting-metadata");
        Assert.Equal(placement.Bounds.X, lens.Bounds.X, 6);
        Assert.Equal(lens.Bounds.X, camera.Bounds.X, 6);
        Assert.True(lens.Bounds.Y < camera.Bounds.Y);
        Assert.Equal(placement.Bounds.Right, parameters.Bounds.Right, 6);
        Assert.Equal(Find(placement.Root, "shooting-params").Bounds.X, Find(placement.Root, "shoot-time").Bounds.X, 6);
    }

    [Fact]
    public void Real_faces_and_du_sizes_preserve_the_bundled_text_hierarchy() {
        var context = Context();
        var fixture = BundledClassicContainerFixture.Create(Metadata(), context);
        var plan = Builder().Build(fixture.Document, context);
        var root = Assert.Single(plan.Layout.Placements).Root;
        var texts = Texts(plan);
        var fonts = new FontRegistry();
        var bold = fonts.ResolveRequired("font.montserrat.bold");
        var regular = fonts.ResolveRequired("font.montserrat.regular");

        Assert.Equal(4, texts.Length);
        Assert.Equal("NIKKOR Z 50mm f/1.8 S", fixture.Texts["lens-model"]);
        Assert.Equal("Nikon Zf", fixture.Texts["camera-model"]);
        Assert.Equal("2026-08-11 09:30", fixture.Texts["shoot-time"]);
        Assert.NotEqual(bold.FreeTypeFaceIndex, regular.FreeTypeFaceIndex);
        foreach (var id in new[] { "lens-model", "shooting-params" }) {
            var text = Assert.Single(texts, text => text.Text == fixture.Texts[id]);
            Assert.Equal(32, text.FontSizePx, 6);
            Assert.Equal(bold.AbsolutePath, text.FontPath);
            Assert.Equal(bold.FreeTypeFaceIndex, text.FontFaceIndex);
        }
        foreach (var id in new[] { "camera-model", "shoot-time" }) {
            var text = Assert.Single(texts, text => text.Text == fixture.Texts[id]);
            Assert.Equal(80d / 3d, text.FontSizePx, 6);
            Assert.Equal(regular.AbsolutePath, text.FontPath);
            Assert.Equal(regular.FreeTypeFaceIndex, text.FontFaceIndex);
        }
        Assert.All(texts, text => {
            Assert.False(text.SyntheticBold);
            Assert.False(text.SyntheticItalic);
        });
        Assert.Equal(0, Find(root, "camera-model").Bounds.Y - Find(root, "lens-model").Bounds.Bottom, 6);
        Assert.Equal(2, Find(root, "shoot-time").Bounds.Y - Find(root, "shooting-params").Bounds.Bottom, 6);
    }

    [Fact]
    public void Dual_logos_keep_the_physical_order_connector_and_twelve_du_item_gaps() {
        var context = Context();
        var fixture = BundledClassicContainerFixture.Create(Metadata(), context, secondaryLogoAssetId: "brand.sony.alpha");
        var plan = Builder().Build(fixture.Document, context);
        var group = Find(Assert.Single(plan.Layout.Placements).Root, "classic-right-group");
        var ids = new[] { "secondary-logo", "logo-connector", "primary-logo", "metadata-divider", "shooting-metadata" };

        Assert.Equal(ids, group.Children.Select(box => box.NodeId));
        for (var index = 1; index < group.Children.Count; index++) {
            Assert.Equal(12, group.Children[index].Bounds.X - group.Children[index - 1].Bounds.Right, 6);
        }
        var logos = Items(plan).OfType<NativeLogoInfoBarItem>().ToArray();
        Assert.Equal(["brand.sony.alpha", "brand.nikon"], logos.Select(logo => logo.Logo.AssetId));
        var connector = Assert.Single(Texts(plan), text => text.Text == "×");
        Assert.False(connector.SyntheticBold);
        Assert.False(connector.SyntheticItalic);
        Assert.True(connector.FontSizePx > 0);
        Assert.True(connector.Bounds.X < logos.Single(logo => logo.Logo.AssetId == "brand.nikon").Bounds.X);
        var separator = Find(group, "metadata-divider");
        Assert.True(separator.Bounds.Width > 0);
        Assert.True(separator.Bounds.Height < group.Bounds.Height);
        Assert.Equal(group.Bounds.Y + group.Bounds.Height / 2, separator.Bounds.Y + separator.Bounds.Height / 2, 6);
    }

    [Fact]
    public void Logo_none_removes_the_logo_separator_and_connector_without_a_phantom_gap() {
        var context = Context();
        var normalFixture = BundledClassicContainerFixture.Create(Metadata(), context);
        var noneFixture = BundledClassicContainerFixture.Create(Metadata(), context, showPrimaryLogo: false);
        var normal = Builder().Build(normalFixture.Document, context);
        var none = Builder().Build(noneFixture.Document, context);
        var group = Find(Assert.Single(none.Layout.Placements).Root, "classic-right-group");
        var parameters = Assert.Single(group.Children);

        Assert.Equal("shooting-metadata", parameters.NodeId);
        Assert.Equal(parameters.Bounds.X, group.Bounds.X, 6);
        Assert.Equal(parameters.Bounds.Width, group.Bounds.Width, 6);
        Assert.Empty(Items(none).OfType<NativeLogoInfoBarItem>());
        Assert.DoesNotContain(Boxes(group), box => box.NodeId is "primary-logo" or "metadata-divider" or "logo-connector");
        Assert.DoesNotContain(Texts(none), text => text.Text == "×");
        Assert.Equal(Texts(normal).Select(text => text.Text), Texts(none).Select(text => text.Text));
        Assert.Equal(Find(Assert.Single(normal.Layout.Placements).Root, "shooting-metadata").Bounds.X, parameters.Bounds.X, 6);
    }

    [Fact]
    public void Missing_text_keeps_the_existing_rows_and_does_not_move_remaining_content() {
        var context = Context();
        var fullFixture = BundledClassicContainerFixture.Create(Metadata(), context);
        var missingFixture = BundledClassicContainerFixture.Create(Metadata(), context,
            emptyTextIds: new HashSet<string>(["lens-model", "shoot-time"], StringComparer.Ordinal));
        var full = Builder().Build(fullFixture.Document, context);
        var missing = Builder().Build(missingFixture.Document, context);
        var fullRoot = Assert.Single(full.Layout.Placements).Root;
        var missingRoot = Assert.Single(missing.Layout.Placements).Root;

        Assert.Equal(2, Texts(missing).Length);
        Assert.DoesNotContain(Texts(missing), text => text.Text == fullFixture.Texts["lens-model"] || text.Text == fullFixture.Texts["shoot-time"]);
        foreach (var id in new[] { "lens-model", "shoot-time" }) {
            Assert.True(Find(missingRoot, id).Bounds.Height > 0);
        }
        foreach (var id in new[] { "camera-model", "shooting-params", "primary-logo", "metadata-divider" }) {
            Assert.Equal(Find(fullRoot, id).Bounds, Find(missingRoot, id).Bounds);
        }
        Assert.Equal(Find(fullRoot, "classic-left-group").Bounds.Height, Find(missingRoot, "classic-left-group").Bounds.Height, 6);
        Assert.Equal(Find(fullRoot, "shooting-metadata").Bounds.Height, Find(missingRoot, "shooting-metadata").Bounds.Height, 6);
    }

    [Fact]
    public void All_missing_metadata_keeps_the_frame_logo_and_compact_row_envelope() {
        var context = Context();
        var fullFixture = BundledClassicContainerFixture.Create(Metadata(), context);
        var missingFixture = BundledClassicContainerFixture.Create(new ImageMetadata(), context);
        var full = Builder().Build(fullFixture.Document, context);
        var missing = Builder().Build(missingFixture.Document, context);

        Assert.Empty(Texts(missing));
        Assert.Single(Items(missing).OfType<NativeLogoInfoBarItem>());
        Assert.Equal(full.Layout.Canvas, missing.Layout.Canvas);
        Assert.Equal(full.Layout.Photo, missing.Layout.Photo);
        var fullRoot = Assert.Single(full.Layout.Placements).Root;
        var missingRoot = Assert.Single(missing.Layout.Placements).Root;
        foreach (var id in new[] { "primary-logo", "metadata-divider" }) {
            Assert.Equal(Find(fullRoot, id).Bounds.Y, Find(missingRoot, id).Bounds.Y, 6);
            Assert.Equal(Find(fullRoot, id).Bounds.Height, Find(missingRoot, id).Bounds.Height, 6);
        }
        Assert.True(Find(missingRoot, "classic-left-group").Bounds.Height > 0);
    }

    [Theory]
    [InlineData(CanvasSide.Left)]
    [InlineData(CanvasSide.Right)]
    public void Narrow_side_clips_at_the_placement_without_shrinking_or_rotating_text(CanvasSide side) {
        var context = Context();
        var baselineFixture = BundledClassicContainerFixture.Create(Metadata(), context);
        var sideFixture = BundledClassicContainerFixture.Create(Metadata(), context, side);
        var baseline = Builder().Build(baselineFixture.Document, context);
        var narrowed = Builder().Build(sideFixture.Document, context);
        var placement = Assert.Single(narrowed.Layout.Placements);
        var lens = Find(placement.Root, "lens-model");
        var camera = Find(placement.Root, "camera-model");
        var parameters = Find(placement.Root, "shooting-metadata");

        Assert.True(lens.Bounds.Width > placement.Bounds.Width);
        Assert.True(lens.VisibleBounds.Width < lens.Bounds.Width);
        Assert.Equal(placement.Bounds.X, lens.Bounds.X, 6);
        Assert.Equal(placement.Bounds.Right, parameters.Bounds.Right, 6);
        Assert.True(camera.Bounds.Y > lens.Bounds.Y);
        foreach (var text in Texts(narrowed)) {
            var original = Assert.Single(Texts(baseline), item => item.Text == text.Text);
            Assert.Equal(original.FontSizePx, text.FontSizePx, 6);
            Assert.Equal(original.FontFaceIndex, text.FontFaceIndex);
            Assert.Equal(original.Bounds.Width, text.Bounds.Width, 6);
            Assert.Equal(original.Bounds.Height, text.Bounds.Height, 6);
            Assert.Equal(placement.Clip.X * context.PixelsPerDu, text.ClipBounds.X, 6);
            Assert.Equal(placement.Clip.Width * context.PixelsPerDu, text.ClipBounds.Width, 6);
        }
    }

    private static ContainerOutputContext Context() => new(new RasterImageSize(2000, 1000), new RasterImageSize(2000, 1000));

    private static ContainerNativePlanBuilder Builder() => new(new ContainerPlacementResolver(new ContainerLayoutEngine()),
        new FontRegistry(), new LogoRegistry(), new NativeTextMeasurementService());

    private static IEnumerable<NativeInfoBarItem> Items(ContainerNativePlan plan) =>
        plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items);

    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) => Items(plan).OfType<NativeTextInfoBarItem>().ToArray();

    private static LayoutBox Find(LayoutBox root, string id) => Boxes(root).Single(box => box.NodeId == id);

    private static IEnumerable<LayoutBox> Boxes(LayoutBox root) {
        yield return root;
        foreach (var child in root.Children.SelectMany(Boxes)) {
            yield return child;
        }
    }

    private static ImageMetadata Metadata() => new() {
        CameraMake = "NIKON CORPORATION", CameraModel = "Nikon Zf", LensModel = "NIKKOR Z 50mm f/1.8 S",
        FocalLengthMillimeters = 50, Aperture = 2.8, ShutterSpeedSeconds = 1m / 125m, Iso = 400,
        DateTimeOriginal = new DateTime(2026, 8, 11, 9, 30, 15, DateTimeKind.Unspecified),
    };
}
