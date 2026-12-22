using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Xunit;
using Path = System.IO.Path;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class PhotoShadowAndGalleryFrameCardTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    private static string BundledDirectory => Path.Combine(AppContext.BaseDirectory, "templates");

    private TemplateLibraryDocument LoadBundled(string templateId)
    {
        var userDir = Path.Combine(Path.GetTempPath(), "Parergon.ShadowCardTests", Guid.NewGuid().ToString("N"));
        var catalog = new BundledTemplateLibraryRepository(
            new TemplateLibraryRepository(_serializer, new TemplateLibraryStoreOptions { DirectoryPath = userDir }),
            _serializer,
            new BundledTemplateLibraryOptions { DirectoryPath = BundledDirectory });
        return catalog.LoadAsync(templateId, CancellationToken.None).GetAwaiter().GetResult();
    }

    [Fact]
    public void Builtin_templates_default_to_zero_photo_shadow_and_zero_normalizes_without_changing_hash()
    {
        var classic    = LoadBundled("builtin.classic-camera");
        var definition = classic.CurrentRevision.Snapshot.Definition;
        Assert.Null(definition.Canvas.PhotoShadow);
        Assert.Equal(0d, definition.Canvas.EffectivePhotoShadow);

        var explicitZero = definition with { Canvas = definition.Canvas with { PhotoShadow = 0d } };
        var zeroSnapshot = _serializer.CreateSnapshot(explicitZero);
        Assert.Null(zeroSnapshot.Definition.Canvas.PhotoShadow);
        Assert.Equal(classic.CurrentRevision.Snapshot.ContentHash, zeroSnapshot.ContentHash);

        var withShadow     = definition with { Canvas = definition.Canvas with { PhotoShadow = 12d } };
        var shadowSnapshot = _serializer.CreateSnapshot(withShadow);
        Assert.Equal(12d, shadowSnapshot.Definition.Canvas.PhotoShadow);
        Assert.NotEqual(classic.CurrentRevision.Snapshot.ContentHash, shadowSnapshot.ContentHash);

        var compact   = _serializer.SerializeDefinition(withShadow);
        Assert.Contains("\"photoShadow\": 12", compact, StringComparison.Ordinal);
        var roundTrip = _serializer.DeserializeDefinition(compact);
        Assert.Equal(12d, roundTrip.Canvas.PhotoShadow);
        Assert.Equal(shadowSnapshot.ContentHash, _serializer.ComputeContentHash(roundTrip));

        // 零阴影写出时必须省略 photoShadow 字段。
        var compactZero = _serializer.SerializeDefinition(explicitZero);
        Assert.DoesNotContain("photoShadow", compactZero, StringComparison.Ordinal);

        // 负值被严格拒绝。
        var negative = definition with { Canvas = definition.Canvas with { PhotoShadow = -2d } };
        Assert.NotEmpty(new TemplateDocumentValidator().Validate(negative));
    }

    [Fact]
    public void Photo_shadow_resolution_maps_du_to_physical_radius_and_bounded_opacity()
    {
        Assert.Null(ContainerNativePlanBuilder.ResolvePhotoShadow(0d, 3d));

        var small = ContainerNativePlanBuilder.ResolvePhotoShadow(4d, 2d);
        var mid   = ContainerNativePlanBuilder.ResolvePhotoShadow(12d, 2d);
        var large = ContainerNativePlanBuilder.ResolvePhotoShadow(60d, 2d);
        Assert.NotNull(small);
        Assert.NotNull(mid);
        Assert.NotNull(large);
        Assert.Equal(8d, small!.BlurRadiusPx, 6);
        Assert.Equal(24d, mid!.BlurRadiusPx, 6);
        Assert.Equal(120d, large!.BlurRadiusPx, 6);
        Assert.True(small.Opacity > 0.32 && small.Opacity < mid.Opacity && mid.Opacity < large.Opacity);
        Assert.InRange(mid.Opacity, 0.58, 0.62);
        Assert.True(large.Opacity <= 0.70);
    }

    [Fact]
    public void Classic_camera_gallery_overrides_adjust_border_bar_radius_and_shadow_and_carry_to_studio_draft()
    {
        var service  = new GalleryInstanceService(_serializer);
        var classic  = LoadBundled("builtin.classic-camera");
        var instance = service.Apply(classic, "photo-classic");
        var target   = new TemplateCapabilityTarget();

        Assert.Equal(20d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "frame.borderThickness")).Value);
        Assert.Equal(80d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "frame.bottomBarThickness")).Value);
        Assert.Equal(4d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "canvas.photoCornerRadius")).Value);
        Assert.Equal(0d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "canvas.photoShadow")).Value);

        var candidate = service.CaptureCandidate(instance,
        [
            new(target, "frame.borderThickness", new GalleryValue<double>(30d)),
            new(target, "frame.bottomBarThickness", new GalleryValue<double>(96d)),
            new(target, "canvas.photoCornerRadius", new GalleryValue<double>(10d)),
            new(target, "canvas.photoShadow", new GalleryValue<double>(14d)),
        ]);
        service.Commit(instance, candidate);

        var materialized = service.Materialize(instance).Snapshot.Definition;
        Assert.Equal(30d, ((AbsoluteLength)((BorderFrameEdge)materialized.Frame.Top).Thickness).Value);
        Assert.Equal(30d, ((AbsoluteLength)((BorderFrameEdge)materialized.Frame.Right).Thickness).Value);
        Assert.Equal(30d, ((AbsoluteLength)((BorderFrameEdge)materialized.Frame.Left).Thickness).Value);
        var bottomBar = Assert.IsType<InfoBarFrameEdge>(materialized.Frame.Bottom).Bar;
        Assert.Equal(96d, ((AbsoluteLength)((FixedAxisSize)bottomBar.Thickness).Value).Value);
        Assert.Equal(10d, materialized.Canvas.PhotoCornerRadius);
        Assert.Equal(14d, materialized.Canvas.PhotoShadow);

        // 创建 Studio 草稿应完整继承临时调整结果，同时原内置模板保持不变。
        var draft = service.CreateDraft(instance);
        Assert.Equal(14d, draft.WorkingDefinition.Canvas.PhotoShadow);
        Assert.Equal(30d, ((AbsoluteLength)((BorderFrameEdge)draft.WorkingDefinition.Frame.Top).Thickness).Value);
        Assert.Null(classic.CurrentRevision.Snapshot.Definition.Canvas.PhotoShadow);
    }

    [Fact]
    public void Blur_frame_unequal_borders_scale_proportionally_and_reset_restores_exact_template()
    {
        var service  = new GalleryInstanceService(_serializer);
        var blur     = LoadBundled("builtin.blur-frame");
        var instance = service.Apply(blur, "photo-blur");
        var target   = new TemplateCapabilityTarget();

        Assert.Equal(48d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "frame.borderThickness")).Value);

        service.Commit(instance, service.CaptureCandidate(instance,
            [new(target, "frame.borderThickness", new GalleryValue<double>(24d))]));
        var scaled = service.Materialize(instance).Snapshot.Definition;
        Assert.Equal(14d, ((AbsoluteLength)((BorderFrameEdge)scaled.Frame.Top).Thickness).Value);
        Assert.Equal(24d, ((AbsoluteLength)((BorderFrameEdge)scaled.Frame.Left).Thickness).Value);
        Assert.Equal(24d, ((AbsoluteLength)((BorderFrameEdge)scaled.Frame.Right).Thickness).Value);

        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "frame.borderThickness")]));
        var restored = service.Materialize(instance).Snapshot.Definition;
        Assert.Equal(28d, ((AbsoluteLength)((BorderFrameEdge)restored.Frame.Top).Thickness).Value);
        Assert.Equal(48d, ((AbsoluteLength)((BorderFrameEdge)restored.Frame.Left).Thickness).Value);
        Assert.Equal(48d, ((AbsoluteLength)((BorderFrameEdge)restored.Frame.Right).Thickness).Value);
    }

    [Fact]
    public void Impression_frame_preserves_content_sized_bar_mode_when_adjusting_left_bar_minimum()
    {
        var service    = new GalleryInstanceService(_serializer);
        var impression = LoadBundled("builtin.impression-frame");
        var instance   = service.Apply(impression, "photo-impression");
        var target     = new TemplateCapabilityTarget();

        Assert.Equal(280d, Assert.IsType<GalleryValue<double>>(service.GetDeclaredValue(instance, target, "frame.leftBarThickness")).Value);
        service.Commit(instance, service.CaptureCandidate(instance,
            [new(target, "frame.leftBarThickness", new GalleryValue<double>(320d))]));

        var materialized = service.Materialize(instance).Snapshot.Definition;
        var leftBar      = Assert.IsType<InfoBarFrameEdge>(materialized.Frame.Left).Bar;
        var contentSize  = Assert.IsType<ContentAxisSize>(leftBar.Thickness);
        Assert.Equal(320d, ((AbsoluteLength)contentSize.Min).Value);
        Assert.Equal(1.05, materialized.Canvas.MinimumAspectRatio);
    }

    [Fact]
    public void Frame_appearance_card_reflects_template_structure_modified_state_and_filters_object_cards()
    {
        var localization = new LocalizationService("en-US", preferencePath: null);
        var service      = new GalleryInstanceService(_serializer);

        // Classic Camera：边框 20 · 底栏 80 · 圆角 4，对象卡片不包含画布/边框字段。
        var classic       = LoadBundled("builtin.classic-camera");
        var classicInst   = service.Apply(classic, "p1");
        var classicFields = service.GetFields(classicInst)
            .Select(f => new GalleryFieldEditorViewModel(f,
                service.GetDeclaredValue(classicInst, f.Target, f.Rule.Property),
                _ => Task.CompletedTask, _ => Task.CompletedTask, localization, definition: classicInst.Snapshot.Definition))
            .ToArray();

        var groups = GalleryObjectCardBuilder.Build(classicFields, classicInst.Snapshot.Definition,
            (own, target, rows) => new GalleryObjectCardViewModel(own, classicFields, classicInst.Snapshot.Definition,
                null, localization, null, _ => Task.CompletedTask, () => true, null, target, rows));
        Assert.DoesNotContain(groups.SelectMany(g => g.Cards), card => card.Target is TemplateCapabilityTarget);

        using var classicCard = new GalleryFrameAppearanceCardViewModel(
            classicFields, classicInst.Snapshot.Definition, localization, _ => Task.CompletedTask, () => true);
        Assert.False(classicCard.IsExpanded);
        Assert.False(classicCard.IsModified);
        Assert.True(classicCard.HasSizeRow);
        Assert.True(classicCard.HasBorderField);
        Assert.True(classicCard.HasPrimaryBarSlot);
        Assert.Equal(1, classicCard.PrimaryBarColumn);
        Assert.False(classicCard.PrimaryBarAllowZero);
        Assert.True(classicCard.CanEditShadow);
        Assert.Equal("Border 20 · Bottom bar 80 · Corner radius 4", classicCard.Summary);

        classicCard.ShadowField!.NumberText = "12";
        Assert.True(classicCard.IsModified);
        Assert.True(classicCard.ResetCommand.CanExecute(null));
        Assert.Equal("Border 20 · Bottom bar 80 · Corner radius 4 · Shadow 12", classicCard.Summary);

        // Overlay Frame：隐藏尺寸行并禁用阴影（无外边框）。
        var overlay       = LoadBundled("builtin.overlay-frame");
        var overlayInst   = service.Apply(overlay, "p2");
        var overlayFields = service.GetFields(overlayInst)
            .Select(f => new GalleryFieldEditorViewModel(f,
                service.GetDeclaredValue(overlayInst, f.Target, f.Rule.Property),
                _ => Task.CompletedTask, _ => Task.CompletedTask, localization, definition: overlayInst.Snapshot.Definition))
            .ToArray();
        using var overlayCard = new GalleryFrameAppearanceCardViewModel(
            overlayFields, overlayInst.Snapshot.Definition, localization, _ => Task.CompletedTask, () => true);
        Assert.False(overlayCard.HasSizeRow);
        Assert.False(overlayCard.CanEditShadow);
    }

    [Fact]
    public void Studio_layout_panel_edits_and_validates_photo_shadow_in_du()
    {
        var localization = new LocalizationService("en-US", preferencePath: null);
        var definition   = LoadBundled("builtin.classic-camera").CurrentRevision.Snapshot.Definition;
        var panel = new StudioLayoutPanelViewModel(
            definition,
            id => id,
            new StudioLayoutActions((_, _) => { }, () => { }, _ => { }, (_, _) => { }),
            (_, _, _) => { },
            inputs: null,
            localization,
            FrameSide.Bottom,
            overlayId: null,
            sameBorders: null);

        Assert.Equal("0", panel.PhotoShadow);
        panel.PhotoShadow = "16";
        var updated = panel.BuildCandidate(definition);
        Assert.Equal(16d, updated.Canvas.PhotoShadow);
        Assert.True(panel.TryRebase(updated));

        panel.PhotoShadow = "0";
        Assert.Null(panel.BuildCandidate(updated).Canvas.PhotoShadow);

        panel.PhotoShadow = "-3";
        var error = Assert.Throws<StudioInputException>(() => panel.BuildCandidate(definition));
        Assert.Equal("Studio_InvalidPhotoShadow", error.ResourceKey);
    }

    [Fact]
    public Task Classic_camera_native_render_casts_symmetric_four_way_shadow_in_border_without_altering_photo_interior() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var classic    = LoadBundled("builtin.classic-camera");
            var baseDef    = classic.CurrentRevision.Snapshot.Definition;
            var baseSnap   = _serializer.CreateSnapshot(baseDef);
            var shadowSnap = _serializer.CreateSnapshot(baseDef with
            {
                Canvas = baseDef.Canvas with { PhotoShadow = 14d },
            });

            using var services = new ServiceCollection()
                .AddWatermarkApplication()
                .AddSingleton<ApplicationConfigurationService>(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            var previewService = services.GetRequiredService<ITemplatePreviewService>();
            var photoPath      = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");

            var noShadowResult = await previewService.RenderAsync(
                baseSnap, photoPath, 300, 4000, TestContext.Current.CancellationToken);
            var shadowResult = await previewService.RenderAsync(
                shadowSnap, photoPath, 300, 4000, TestContext.Current.CancellationToken);
            var scaledShadowResult = await previewService.RenderAsync(
                shadowSnap, photoPath, 300, 1000, TestContext.Current.CancellationToken);
            using var noShadowBmp     = noShadowResult.Bitmap;
            using var shadowBmp       = shadowResult.Bitmap;
            using var scaledShadowBmp = scaledShadowResult.Bitmap;

            var bounds = shadowResult.Plan.Composition.Layout.ImageBounds;
            Assert.Equal(shadowResult.Plan.Composition.Layout.CanvasSize.Width, shadowBmp.PixelSize.Width);
            Assert.Equal(shadowResult.Plan.Composition.Layout.CanvasSize.Height, shadowBmp.PixelSize.Height);
            var midX   = bounds.X + bounds.Width / 2;
            var midY   = bounds.Y + bounds.Height / 2;

            // 紧贴照片四侧外缘 2px 处采样，验证纯白底变为对称柔和灰影且照片中心像素完全不变。
            var noShadowTop  = ReadBgra(noShadowBmp, midX, bounds.Y - 2);
            var shadowTop    = ReadBgra(shadowBmp, midX, bounds.Y - 2);
            var shadowBottom = ReadBgra(shadowBmp, midX, bounds.Y + bounds.Height + 1);
            var shadowLeft   = ReadBgra(shadowBmp, bounds.X - 2, midY);
            var shadowRight  = ReadBgra(shadowBmp, bounds.X + bounds.Width + 1, midY);

            Assert.Equal((255, 255, 255, 255), noShadowTop);
            Assert.True(shadowTop.R < 245 && shadowTop.R == shadowTop.G && shadowTop.G == shadowTop.B);
            Assert.InRange(Math.Abs(shadowTop.R - shadowBottom.R), 0, 1);
            Assert.InRange(Math.Abs(shadowTop.R - shadowLeft.R), 0, 1);
            Assert.InRange(Math.Abs(shadowTop.R - shadowRight.R), 0, 1);
            Assert.Equal(ReadBgra(noShadowBmp, midX, midY), ReadBgra(shadowBmp, midX, midY));

            // 同步验证缩略图尺度（长边 1000px）下阴影按比例缩放，紧贴照片外缘仍有柔和四向阴影。
            var projectedScaled = ContainerPreviewPlanProjector.ProjectFullCanvas(
                scaledShadowResult.Plan.Composition,
                1000,
                new RasterImageSize(bounds.Width, bounds.Height));
            var pBounds = projectedScaled.Layout.ImageBounds;
            var sMidX = pBounds.X + pBounds.Width / 2;
            var scaledTop = ReadBgra(scaledShadowBmp, sMidX, pBounds.Y - 2);
            var scaledBot = ReadBgra(scaledShadowBmp, sMidX, pBounds.Y + pBounds.Height + 1);
            Assert.True(scaledTop.R < 245 && scaledTop.R == scaledTop.G && scaledTop.G == scaledTop.B);
            Assert.InRange(Math.Abs(scaledTop.R - scaledBot.R), 0, 1);
        });

    [Fact]
    public Task Gallery_inspector_frame_appearance_card_sits_below_crop_card_aligns_two_columns_and_resets_cleanly() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 980, 700,
                Path.Combine("build", "gallery-frame-card-tests"));
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var gallery = fixture.Workspace.Gallery;

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            fixture.Arrange();

            var inspector     = view.FindControl<GalleryInspectorView>("GalleryInspector")!;
            var cropCard      = inspector.FindControl<Border>("GalleryCropSummaryCard")!;
            var frameCard     = inspector.FindControl<Border>("GalleryFrameAppearanceCard")!;
            var frameExpander = inspector.FindControl<Expander>("GalleryFrameAppearanceExpander")!;
            var modifiedDot   = inspector.FindControl<Ellipse>("GalleryFrameAppearanceModifiedMark")!;
            var resetButton   = inspector.FindControl<Button>("GalleryFrameAppearanceResetButton")!;

            Assert.True(frameCard.IsVisible);
            Assert.False(frameExpander.IsExpanded);
            Assert.False(modifiedDot.IsVisible);
            Assert.False(resetButton.IsVisible);
            Assert.True(frameCard.TranslatePoint(default, inspector)!.Value.Y
                        > cropCard.TranslatePoint(default, inspector)!.Value.Y);

            // 展开卡片，验证边框/底栏与圆角/阴影双列严格对齐。
            frameExpander.IsExpanded = true;
            fixture.Arrange();

            var borderInput = inspector.FindControl<UnitNumberField>("GalleryFrameBorderInput")!;
            var barInput    = inspector.FindControl<UnitNumberField>("GalleryFrameBarInput")!;
            var radiusInput = inspector.FindControl<UnitNumberField>("GalleryFrameCornerRadiusInput")!;
            var shadowInput = inspector.FindControl<UnitNumberField>("GalleryFrameShadowInput")!;

            Assert.True(borderInput.IsVisible);
            Assert.True(barInput.IsVisible);
            Assert.True(radiusInput.IsVisible);
            Assert.True(shadowInput.IsVisible);

            var radiusTop  = radiusInput.TranslatePoint(default, inspector)!.Value.Y;
            var shadowTop  = shadowInput.TranslatePoint(default, inspector)!.Value.Y;
            var barRight   = barInput.TranslatePoint(new Point(barInput.Bounds.Width, 0), inspector)!.Value.X;
            var shadowRight = shadowInput.TranslatePoint(new Point(shadowInput.Bounds.Width, 0), inspector)!.Value.X;
            Assert.Equal(radiusTop, shadowTop, 1.0);
            Assert.Equal(barRight, shadowRight, 1.0);

            // 修改阴影并等待提交：蓝点与右上角重置按钮亮起；点击重置后完整还原。
            gallery.FrameAppearanceCard!.ShadowField!.NumberText = "12";
            await gallery.FlushPendingEditsAsync();
            fixture.Arrange();

            Assert.True(gallery.FrameAppearanceCard!.IsModified);
            Assert.True(modifiedDot.IsVisible);
            Assert.True(resetButton.IsVisible);

            await gallery.FrameAppearanceCard.ResetCommand.ExecuteAsync(null);
            fixture.Arrange();

            Assert.False(gallery.FrameAppearanceCard!.IsModified);
            Assert.False(modifiedDot.IsVisible);
            Assert.False(resetButton.IsVisible);
            Assert.Equal("0", gallery.FrameAppearanceCard.ShadowField!.NumberText);
        });

    private static (byte R, byte G, byte B, byte A) ReadBgra(WriteableBitmap bitmap, int x, int y)
    {
        using var locked = bitmap.Lock();
        var row = new byte[locked.RowBytes];
        Marshal.Copy(locked.Address + y * locked.RowBytes, row, 0, row.Length);
        var offset = x * 4;
        return (row[offset + 2], row[offset + 1], row[offset], row[offset + 3]);
    }
}
