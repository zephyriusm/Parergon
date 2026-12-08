using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Xunit;
using ArgbColor = Parergon.App.Models.Templates.ArgbColor;
using FrameSideType = Parergon.App.Models.Templates.FrameSideType;
using PixelRect = Parergon.App.Models.Rendering.PixelRect;
namespace Parergon.TemplateContractTests;

public sealed class GalleryMigrationBehaviorTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("zh-CN")]
    public void Published_text_field_offers_manufacturer_metadata_without_the_retired_content_picker(string culture)
    {
        var localization = new LocalizationService(culture, preferencePath: null);
        var editor = new GalleryFieldEditorViewModel(new GalleryEditableField(
                new NodeCapabilityTarget { NodeId = "caption" },
                new CapabilityRule
                {
                    Target   = new NodeCapabilityTarget { NodeId = "caption" },
                    Property = "text.content",
                    Mode     = CapabilityMode.Editable,
                }),
            new GalleryValue<DesignTextContent>(new DesignTextContent
            {
                Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraMake }],
            }), _ => Task.CompletedTask, _ => Task.CompletedTask, localization);

        var manufacturer = Assert.Single(editor.MetadataOptions, item => item.Value == MetadataFieldNames.CameraMake);
        Assert.Equal(localization.Get("Gallery_Metadata_camera_make"), manufacturer.Label);
        Assert.Equal(MetadataFieldNames.CameraMake, editor.SelectedMetadata!.Value);
        editor.SelectedMetadata = editor.MetadataOptions.Single(item => item.Value == MetadataFieldNames.CameraModel);
        Assert.True(editor.IsDirty);
        var candidate = Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;
        Assert.Equal(MetadataFieldNames.CameraModel,
            Assert.IsType<MetadataBinding>(Assert.Single(candidate.Segments)).Field);
    }

    [Fact]
    public Task Fixed_library_card_reuses_its_registered_bitmap_and_releases_it_on_disposal() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var original  = StudioTestFixtures.Document(builtIn: true);
            var entry     = new StudioLibraryEntryViewModel(original, new LibraryThumbnailService());
            var thumbnail = entry.Thumbnail;
            Assert.NotNull(thumbnail);
            Assert.Same(thumbnail, entry.Thumbnail);

            // A renamed entry captures another immutable document; an existing card
            // keeps its own registered asset and does not acquire mutable design state.
            using var renamed = new StudioLibraryEntryViewModel(original with { Name = "Renamed card" },
                new LibraryThumbnailService());
            Assert.Equal("Renamed card", renamed.Name);
            Assert.NotNull(renamed.Thumbnail);
            Assert.Equal(original.TemplateId, renamed.Document.TemplateId);
            Assert.Same(thumbnail, entry.Thumbnail);

            entry.Dispose();
            Assert.Null(entry.Thumbnail);
            entry.Dispose();
            Assert.Null(entry.Thumbnail);
        });

    [Fact]
    public Task Switching_photos_cancels_plan_hints_and_ignores_the_previous_photos_late_result() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new HintFixture();
            await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var first  = fixture.AddPhoto("first");
            var second = fixture.AddPhoto("second");
            fixture.Session.SelectedImage = first;
            fixture.Gallery.RequestPreview(fixture.Source(first));
            await fixture.Gallery.PreviewWork;
            var oldHint = Assert.Single(fixture.Hints.Calls);
            Assert.Equal(first.PhotoId, oldHint.Request.Text);

            fixture.Session.SelectedImage = second;
            Assert.True(oldHint.Cancellation.IsCancellationRequested);
            Assert.False(fixture.Gallery.HasFontFallbackHints);
            fixture.Gallery.RequestPreview(fixture.Source(second));
            await fixture.Gallery.PreviewWork;
            var currentHint = fixture.Hints.Calls[1];
            Assert.Equal(second.PhotoId, currentHint.Request.Text);
            var currentPlan   = fixture.Gallery.PreviewPlan;
            var currentBitmap = fixture.Session.PreviewBitmap;

            // The provider deliberately ignores cancellation and returns after the photo switch.
            await CompleteHintAsync(oldHint, "Fallback from the previous photo");
            Assert.False(fixture.Gallery.HasFontFallbackHints);
            Assert.Equal("", fixture.Gallery.FontFallbackHints);
            await CompleteHintAsync(currentHint, "Current photo fallback");
            Assert.Equal("Current photo fallback", fixture.Gallery.FontFallbackHints);
            Assert.True(fixture.Gallery.HasFontFallbackHints);
            Assert.Same(currentPlan, fixture.Gallery.PreviewPlan);
            Assert.Same(currentBitmap, fixture.Session.PreviewBitmap);
            Assert.Same(second, fixture.Session.SelectedImage);
        });

    [Fact]
    public Task Refreshing_a_preview_clears_its_hint_and_disposal_rejects_the_pending_result() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new HintFixture();
            await fixture.Gallery.InitializeAsync(TestContext.Current.CancellationToken);
            var photo = fixture.AddPhoto("one");
            fixture.Session.SelectedImage = photo;
            var source = fixture.Source(photo);
            fixture.Gallery.RequestPreview(source);
            await fixture.Gallery.PreviewWork;
            await CompleteHintAsync(Assert.Single(fixture.Hints.Calls), "Visible fallback");
            Assert.Equal("Visible fallback", fixture.Gallery.FontFallbackHints);

            fixture.Gallery.RefreshPreviewCommand.Execute(null);
            await fixture.Gallery.PreviewWork;
            Assert.Equal("", fixture.Gallery.FontFallbackHints);
            Assert.False(fixture.Gallery.HasFontFallbackHints);
            var pending = fixture.Hints.Calls[1];
            Assert.False(pending.Cancellation.IsCancellationRequested);

            fixture.Gallery.Dispose();
            Assert.True(pending.Cancellation.IsCancellationRequested);
            await CompleteHintAsync(pending, "Late fallback after disposal");
            Assert.Equal("", fixture.Gallery.FontFallbackHints);
            Assert.False(fixture.Gallery.HasFontFallbackHints);
            Assert.Null(fixture.Gallery.PreviewPlan);
            Assert.Null(fixture.Session.PreviewBitmap);
            fixture.Gallery.RequestPreview(source);
            Assert.Equal(2, fixture.Hints.Calls.Count);
        });

    private static async Task CompleteHintAsync(HintCall call, string message)
    {
        call.Completion.SetResult(message);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
        }, DispatcherPriority.Background);
    }

    private sealed class HintFixture : IDisposable
    {
        private readonly ServiceProvider         _services;
        private readonly TemplateLibraryDocument _document = StudioTestFixtures.Document();
        private readonly GalleryInstanceService  _instances;

        public HintFixture()
        {
            var fonts = new FontRegistry();
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(fonts)
                .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(_document))
                .AddSingleton<IGalleryTemplateRenderService>(new HintPreviewRenderer(fonts))
                .AddSingleton<IFontFallbackHintService>(Hints)
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .BuildServiceProvider();
            Gallery    = _services.GetRequiredService<GalleryWorkspaceViewModel>();
            _instances = _services.GetRequiredService<GalleryInstanceService>();
        }

        public ControlledHints Hints
        {
            get;
        } = new();

        public GalleryWorkspaceViewModel Gallery
        {
            get;
        }

        public GalleryPhotoSessionViewModel Session => Gallery.Session;

        public ImageItemViewModel AddPhoto(string name)
        {
            var size = new RasterImageSize(1000, 600);
            var path = Path.GetFullPath(Path.Combine("build", "unavailable-test-photos", Guid.NewGuid().ToString("N"),
                name + ".jpg"));
            var photo = new ImageItemViewModel(new ImageProbe(path, new ImageFileVersion(1, 1), path,
                ImageFileFormat.Jpeg, size, size, 1), 192) { IsSelected = true };
            photo.WatermarkInstance = _instances.Apply(_document, photo.PhotoId);
            Session.Images.Add(photo);
            return photo;
        }

        public LoadedImage Source(ImageItemViewModel photo) => new(photo.SourcePath, photo.Format,
            photo.EncodedPixelSize,
            null, new ImageMetadata { Orientation = 1 });

        public void Dispose()
        {
            Gallery.Dispose();
            foreach (var call in Hints.Calls)
            {
                call.Completion.TrySetCanceled();
            }

            _services.Dispose();
        }
    }

    private sealed class ControlledHints : IFontFallbackHintService
    {
        public List<HintCall> Calls
        {
            get;
        } = [];

        public Task<string?> GetResolvedHintAsync(FontFallbackHintRequest request,
            CancellationToken cancellationToken = default)
        {
            var call = new HintCall(request, cancellationToken);
            Calls.Add(call);
            return call.Completion.Task;
        }
    }

    private sealed record HintCall(FontFallbackHintRequest Request, CancellationToken Cancellation)
    {
        // Complete on the UI dispatcher to observe the publication without timing-based sleeps.
        public TaskCompletionSource<string?> Completion
        {
            get;
        } = new();
    }

    private sealed class HintPreviewRenderer(FontRegistry fonts) : IGalleryTemplateRenderService
    {
        public Task<GalleryPhotoValidationResult> ValidateAsync(GalleryPhotoRenderInput input,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GalleryPhotoValidationResult>(null!);

        public Task<TemplatePreviewResult> PreviewAsync(GalleryPhotoRenderInput input, int previewLongEdge = 1280,
            CancellationToken cancellationToken = default)
        {
            if (previewLongEdge == 192)
            {
                return Task.FromCanceled<TemplatePreviewResult>(new CancellationToken(canceled: true));
            }

            var size   = new RasterImageSize(1000, 600);
            var output = new ContainerOutputContext(size, size, input.OutputPpi);
            var rect   = new DuRect(0, 0, output.PhotoSizeDu.Width, output.PhotoSizeDu.Height);
            var layout = new ContainerCompositionLayout(rect, rect, [], size);
            var none   = new NativeResolvedFrameSide(FrameSideType.None, PixelRect.Empty, null, null);
            var nativeLayout = new NativeResolvedLayout(size, new PixelRect(0, 0, size.Width, size.Height),
                new(none, none, none, none), []);
            var font   = fonts.ResolveForText("font.montserrat.regular", "Photo").Resource;
            var bounds = new ContentPixelRect(0, 0, 100, 30);
            var text = new NativeTextInfoBarItem("caption", bounds, bounds, input.PhotoId, font.AbsolutePath,
                ArgbColor.Parse("#FF000000"), 24, font.FreeTypeFaceIndex, FontFallbacks: new([], []));
            var plan = new ContainerNativePlan(output, layout,
                new NativeCompositionPlan(nativeLayout, [new("bottom", null, [text])]));
            var bitmap = new WriteableBitmap(new PixelSize(100, 60), new Vector(96, 96), PixelFormat.Bgra8888,
                AlphaFormat.Premul);
            var source = new LoadedImage(input.SourcePath, ImageFileFormat.Jpeg, size, null,
                new ImageMetadata { Orientation = 1 });
            return Task.FromResult(new TemplatePreviewResult(bitmap, plan, source));
        }

        public Task<ExportResult> ExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs, string destinationFolder,
            OutputFormatMode formatMode, int jpegQuality, IProgress<ExportProgress>? progress = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExportResult(inputs.Count, inputs.Count, 0, false, []));
    }
}
