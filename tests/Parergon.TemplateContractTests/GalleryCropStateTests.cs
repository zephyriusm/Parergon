using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
using Xunit;
using PixelRect = Parergon.App.Models.Rendering.PixelRect;

namespace Parergon.TemplateContractTests;

public sealed class GalleryCropStateTests
{
    [Fact]
    public void ImageItemViewModel_crop_derived_properties_format_labels_and_cropped_size_accurately()
    {
        var landscape = CreatePhoto("landscape", new RasterImageSize(6000, 4000));
        Assert.False(landscape.HasCrop);
        Assert.False(landscape.IsAutoCenteredCrop);
        Assert.Equal(string.Empty, landscape.EffectiveCropRatioLabel);
        Assert.Equal(new RasterImageSize(6000, 4000), landscape.CroppedPixelSize);

        var region16x9 = PhotoCropGeometry.ComputeCenteredCrop(
            landscape.NormalizedPixelSize, CropAspectPreset.Ratio16x9, CropOrientationMode.Auto);
        landscape.Crop = new PhotoCropSpec(
            CropAspectPreset.Ratio16x9, CropOrientationMode.Auto, region16x9,
            CropReviewState.AutoCentered, CanvasAspectPadMode.None);

        Assert.True(landscape.HasCrop);
        Assert.True(landscape.IsAutoCenteredCrop);
        Assert.Equal("16:9", landscape.EffectiveCropRatioLabel);
        Assert.Equal(new RasterImageSize(6000, 3375), landscape.CroppedPixelSize);

        var regionPortrait = PhotoCropGeometry.ComputeCenteredCrop(
            landscape.NormalizedPixelSize, CropAspectPreset.Ratio16x9, CropOrientationMode.Portrait);
        landscape.Crop = landscape.Crop with
        {
            Orientation = CropOrientationMode.Portrait,
            Region = regionPortrait,
            ReviewState = CropReviewState.Manual,
        };

        Assert.False(landscape.IsAutoCenteredCrop);
        Assert.Equal("9:16", landscape.EffectiveCropRatioLabel);
        Assert.Equal(new RasterImageSize(2250, 4000), landscape.CroppedPixelSize);
    }

    [Fact]
    public Task Batch_crop_applies_to_all_checked_photos_regardless_of_template_and_tracks_review_count() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();

            var withTemplate    = fixture.AddPhoto("with-template", selected: true, applyTemplate: true);
            var withoutTemplate = fixture.AddPhoto("without-template", selected: true, applyTemplate: false);
            var uncheckedPhoto  = fixture.AddPhoto("unchecked", selected: false, applyTemplate: true);
            fixture.Session.SelectedImage = withTemplate;

            fixture.Gallery.ApplyCropPresetToSelectionCommand.Execute(CropAspectPreset.Ratio16x9);

            // 两条勾选照片（不论是否有模板）都应被裁切并标记为 AutoCentered；未勾选照片不受影响。
            Assert.Equal(CropAspectPreset.Ratio16x9, withTemplate.Crop.Preset);
            Assert.Equal(CropReviewState.AutoCentered, withTemplate.Crop.ReviewState);
            Assert.Equal(CropAspectPreset.Ratio16x9, withoutTemplate.Crop.Preset);
            Assert.Equal(CropReviewState.AutoCentered, withoutTemplate.Crop.ReviewState);
            Assert.False(uncheckedPhoto.HasCrop);
            Assert.Equal(2, fixture.Gallery.PendingAutoCenteredCropCount);
            Assert.True(fixture.Gallery.HasPendingAutoCenteredCrops);

            // 确认当前照并跳至下一张：计数减 1 且选中无模板照片。
            fixture.Gallery.MarkCropReviewedAndNextCommand.Execute(null);
            Assert.Equal(CropReviewState.Manual, withTemplate.Crop.ReviewState);
            Assert.Equal(1, fixture.Gallery.PendingAutoCenteredCropCount);
            Assert.Same(withoutTemplate, fixture.Session.SelectedImage);

            // 从第三张环形跳转至待审阅照片，应精准定位到 withoutTemplate。
            fixture.Session.SelectedImage = uncheckedPhoto;
            fixture.Gallery.JumpToNextAutoCenteredCommand.Execute(null);
            Assert.Same(withoutTemplate, fixture.Session.SelectedImage);

            // 从集合移除待审阅照片后，计数应实时归零。
            fixture.Session.Images.Remove(withoutTemplate);
            Assert.Equal(0, fixture.Gallery.PendingAutoCenteredCropCount);
            Assert.False(fixture.Gallery.HasPendingAutoCenteredCrops);
        });

    [Fact]
    public Task Single_photo_without_template_supports_crop_undo_redo_and_restore() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();

            var photo = fixture.AddPhoto("no-template", selected: true, applyTemplate: false);
            fixture.Session.SelectedImage = photo;

            // 单图套用直接记为 Manual，不产生待审阅积压。
            fixture.Gallery.ApplyCropPresetToSelectionCommand.Execute(CropAspectPreset.Ratio1x1);
            Assert.Equal(CropAspectPreset.Ratio1x1, photo.Crop.Preset);
            Assert.Equal(CropReviewState.Manual, photo.Crop.ReviewState);
            Assert.Equal(0, fixture.Gallery.PendingAutoCenteredCropCount);
            Assert.Equal("600 × 600", fixture.Gallery.CurrentPhotoDimensions);
            Assert.True(fixture.Gallery.UndoCommand.CanExecute(null));

            // 撤销应恢复原比例与原始尺寸。
            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Equal(PhotoCropSpec.None, photo.Crop);
            Assert.Equal("1000 × 600", fixture.Gallery.CurrentPhotoDimensions);

            // 重做应恢复 1:1 裁剪。
            fixture.Gallery.RedoCommand.Execute(null);
            Assert.Equal(CropAspectPreset.Ratio1x1, photo.Crop.Preset);
            Assert.Equal("600 × 600", fixture.Gallery.CurrentPhotoDimensions);

            // 还原照片初始状态（即使从未套用过模板）应回到未裁剪态。
            Assert.True(fixture.Gallery.RestorePhotoCommand.CanExecute(null));
            fixture.Gallery.RestorePhotoCommand.Execute(null);
            Assert.Equal(PhotoCropSpec.None, photo.Crop);
        });

    [Fact]
    public Task Live_crop_preview_does_not_push_undo_until_committed_once() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();

            var photo = fixture.AddPhoto("drag", selected: true, applyTemplate: true);
            fixture.Session.SelectedImage = photo;

            fixture.Gallery.ApplyCropPresetToSelectionCommand.Execute(CropAspectPreset.Ratio1x1);
            var beforeDrag = photo.Crop;

            // 模拟 60fps 连续拖拽 5 帧。
            for (var step = 1; step <= 5; step++)
            {
                var moved = PhotoCropGeometry.Translate(beforeDrag.Region, step * 0.02, 0);
                fixture.Gallery.PreviewCropRegionLive(moved);
            }

            var afterDrag = photo.Crop;
            Assert.NotEqual(beforeDrag.Region, afterDrag.Region);

            // 此时 Undo 栈顶仍只是套用 1:1 预设那一步；提交拖拽后才多出一步。
            fixture.Gallery.CommitInteractiveCropChange(photo, beforeDrag, afterDrag);
            Assert.Equal(afterDrag, photo.Crop);

            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Equal(beforeDrag, photo.Crop);

            fixture.Gallery.UndoCommand.Execute(null);
            Assert.Equal(PhotoCropSpec.None, photo.Crop);
        });

    [Fact]
    public Task Dual_preview_pipeline_routes_raw_preview_in_crop_mode_and_discards_stale_cross_mode_results() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();

            var photo = fixture.AddPhoto("dual", selected: true, applyTemplate: true);
            fixture.Session.SelectedImage = photo;
            fixture.Renderer.HoldPreviews = true;

            // 1. 成片态发起预览并挂起。
            fixture.Gallery.RequestPreview(fixture.Source(photo));
            var styledRequest = Assert.Single(fixture.Renderer.Previews);

            // 2. 在成片未返回前切入裁剪态，发起裸图预览。
            fixture.Gallery.SetCropMode(true);
            Assert.True(fixture.Gallery.IsCropMode);
            var rawRequest = Assert.Single(fixture.Renderer.RawPreviews);

            // 3. 此时挂起的成片预览迟到返回，应被陈旧检查丢弃，不得覆盖裁剪态。
            var staleStyled = fixture.Renderer.Complete(styledRequest);
            await Task.Delay(20);
            Assert.NotSame(staleStyled.Bitmap, fixture.Session.PreviewBitmap);

            // 4. 裸图预览返回并提交到 Session，尺寸为整图纠偏尺寸。
            var rawBitmap = fixture.Renderer.CompleteRaw(rawRequest);
            await fixture.Gallery.PreviewWork;
            Assert.Same(rawBitmap, fixture.Session.PreviewBitmap);
            Assert.Equal(new PixelSize(1000, 600), fixture.Session.PreviewCanvasPixelSize);

            // 5. 清空照片集合应自动退出裁剪态。
            fixture.Session.Images.Clear();
            Assert.False(fixture.Gallery.IsCropMode);
        });

    [Fact]
    public Task Untemplated_photo_can_enter_crop_mode_and_receive_raw_preview() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new Fixture();
            await fixture.InitializeAsync();

            var photo = fixture.AddPhoto("raw-only", selected: true, applyTemplate: false);
            fixture.Gallery.SelectedTemplate = null;
            fixture.Session.SelectedImage = photo;
            photo.WatermarkInstance = null;
            fixture.Renderer.HoldPreviews = true;

            fixture.Gallery.RequestPreview(fixture.Source(photo));
            Assert.Empty(fixture.Renderer.Previews);
            Assert.Empty(fixture.Renderer.RawPreviews);

            fixture.Gallery.SetCropMode(true);
            var rawRequest = Assert.Single(fixture.Renderer.RawPreviews);
            var rawBitmap  = fixture.Renderer.CompleteRaw(rawRequest);
            await fixture.Gallery.PreviewWork;
            Assert.Same(rawBitmap, fixture.Session.PreviewBitmap);

            // 退出裁剪态回到无模板成片态，应清空裸图预览而不是残留裸原图。
            fixture.Gallery.SetCropMode(false);
            Assert.Null(fixture.Session.PreviewBitmap);
        });

    [Fact]
    public Task FilmstripThumbnailControl_renders_in_styled_and_crop_modes_without_throwing() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var bitmap = new WriteableBitmap(new PixelSize(120, 80), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            var control = new FilmstripThumbnailControl
            {
                Source = bitmap,
                CropRegion = new NormalizedCropRect(0.1, 0.15, 0.6, 0.7),
                HasCrop = true,
                IsCropMode = false,
                Width = 120,
                Height = 80,
            };

            control.Measure(new Size(120, 80));
            control.Arrange(new Rect(0, 0, 120, 80));

            using var target = new RenderTargetBitmap(new PixelSize(120, 80), new Vector(96, 96));
            target.Render(control);

            control.IsCropMode = true;
            target.Render(control);
        });

    private static ImageItemViewModel CreatePhoto(string name, RasterImageSize size)
    {
        var path = Path.GetFullPath(Path.Combine("build", "unavailable-test-photos", Guid.NewGuid().ToString("N"),
            name + ".jpg"));
        return new ImageItemViewModel(
            new ImageProbe(path, new ImageFileVersion(1, 1), path, ImageFileFormat.Jpeg, size, size, 1), 192);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider         _services;
        private readonly TemplateLibraryDocument _document = StudioTestFixtures.Document();

        public Fixture()
        {
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(_document))
                .AddSingleton<IGalleryTemplateRenderService>(Renderer)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new Parergon.App.Services.Configuration.ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            Instances = _services.GetRequiredService<GalleryInstanceService>();
            Gallery   = _services.GetRequiredService<GalleryWorkspaceViewModel>();
        }

        public ControlledRenderer Renderer { get; } = new();

        public GalleryWorkspaceViewModel Gallery { get; }

        public GalleryPhotoSessionViewModel Session => Gallery.Session;

        public GalleryInstanceService Instances { get; }

        public Task InitializeAsync() => Gallery.InitializeAsync(TestContext.Current.CancellationToken);

        public ImageItemViewModel AddPhoto(string name, bool selected = true, bool applyTemplate = true)
        {
            var size  = new RasterImageSize(1000, 600);
            var photo = CreatePhoto(name, size);
            photo.IsSelected = selected;
            if (applyTemplate)
            {
                photo.WatermarkInstance = Instances.Apply(_document with { Name = "Template " + name }, photo.PhotoId);
            }

            Session.Images.Add(photo);
            return photo;
        }

        public LoadedImage Source(ImageItemViewModel photo) => new(
            photo.SourcePath,
            photo.Format,
            photo.EncodedPixelSize,
            null,
            new ImageMetadata { Orientation = 1, CameraModel = "Controlled camera" });

        public void Dispose()
        {
            Gallery.Dispose();
            Renderer.CancelPending();
            _services.Dispose();
        }
    }

    private sealed class ControlledRenderer : IGalleryTemplateRenderService
    {
        public List<PreviewRequest> Previews { get; } = [];

        public List<RawPreviewRequest> RawPreviews { get; } = [];

        public bool HoldPreviews { get; set; }

        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default)
        {
            if (previewLongEdge == 192 || !HoldPreviews)
            {
                return Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));
            }

            var request = new PreviewRequest(input, cancellationToken);
            Previews.Add(request);
            return request.Completion.Task;
        }

        public Task<TemplatePreviewResult.RawFrame> PreviewRawAsync(string sourcePath, LoadedImage? previewSource = null,
            ImageFileVersion? previewSourceVersion = null, int previewLongEdge = 1280, double renderScaling = 1d,
            CancellationToken cancellationToken = default)
        {
            if (!HoldPreviews)
            {
                return Task.FromCanceled<TemplatePreviewResult.RawFrame>(new CancellationToken(canceled: true));
            }

            var request = new RawPreviewRequest(sourcePath, previewLongEdge, cancellationToken);
            RawPreviews.Add(request);
            return request.Completion.Task;
        }

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));

        public TemplatePreviewResult Complete(PreviewRequest request)
        {
            var size   = new RasterImageSize(1000, 600);
            var output = new ContainerOutputContext(size, size, request.Input.OutputPpi);
            var rect   = new DuRect(0, 0, output.PhotoSizeDu.Width, output.PhotoSizeDu.Height);
            var layout = new ContainerCompositionLayout(rect, rect, [], size);
            var none = new NativeResolvedFrameSide(Parergon.App.Models.Templates.FrameSideType.None, PixelRect.Empty,
                null, null);
            var nativeLayout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height),
                new(none, none, none, none), []);
            var plan = new ContainerNativePlan(output, layout, new NativeCompositionPlan(nativeLayout, []));
            var bitmap = new WriteableBitmap(new PixelSize(100, 60), new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var source = new LoadedImage(request.Input.SourcePath, ImageFileFormat.Jpeg, size, null,
                new ImageMetadata { Orientation = 1 });
            var result = new TemplatePreviewResult(bitmap, plan, source);
            request.Completion.SetResult(result);
            return result;
        }

        public WriteableBitmap CompleteRaw(RawPreviewRequest request)
        {
            var size   = new RasterImageSize(1000, 600);
            var bitmap = new WriteableBitmap(new PixelSize(100, 60), new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var source = new LoadedImage(request.SourcePath, ImageFileFormat.Jpeg, size, null,
                new ImageMetadata { Orientation = 1 });
            request.Completion.SetResult(new TemplatePreviewResult.RawFrame(bitmap, source));
            return bitmap;
        }

        public void CancelPending()
        {
            foreach (var request in Previews)
            {
                request.Completion.TrySetCanceled(new CancellationToken(canceled: true));
            }

            foreach (var request in RawPreviews)
            {
                request.Completion.TrySetCanceled(new CancellationToken(canceled: true));
            }
        }
    }

    private sealed record PreviewRequest(GalleryPhotoRenderInput Input, CancellationToken Cancellation)
    {
        public TaskCompletionSource<TemplatePreviewResult> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record RawPreviewRequest(string SourcePath, int LongEdge, CancellationToken Cancellation)
    {
        public TaskCompletionSource<TemplatePreviewResult.RawFrame> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
