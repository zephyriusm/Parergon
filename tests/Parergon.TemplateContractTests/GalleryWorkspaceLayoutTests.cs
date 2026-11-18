using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryWorkspaceLayoutTests {
    [Theory]
    [InlineData("en-US", 1280, 800)]
    [InlineData("zh-CN", 1280, 800)]
    [InlineData("en-US", 980, 620)]
    [InlineData("zh-CN", 980, 620)]
    public Task Real_photo_workspaces_keep_navigation_panels_and_actions_inside_the_window(string culture, int width, int height) =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new Fixture(culture, width, height);
            var statuses = new List<string>();
            fixture.Workspace.Gallery.Session.PropertyChanged += (_, e) => {
                if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.StatusMessage)) {
                    statuses.Add(fixture.Workspace.Gallery.Session.StatusMessage);
                }
            };
            await fixture.PreparePhotoAsync();
            Assert.Contains(culture == "zh-CN" ? "正在生成预览…" : "Generating preview…", statuses);
            Assert.DoesNotContain(statuses, status => status.Contains(
                culture == "zh-CN" ? "请选择模板" : "choose a template", StringComparison.OrdinalIgnoreCase));
            Assert.False(fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!
                .FindControl<TextBlock>("GalleryPreviewStatus")!.IsVisible);
            fixture.Capture("gallery");
            AssertHeader(fixture);
            AssertGalleryLayout(fixture);

            var originalPhoto = fixture.Workspace.Gallery.Session.SelectedImage!;
            var originalInstance = originalPhoto.WatermarkInstance;
            if (culture == "zh-CN" && width == 1280) {
                var gallery = fixture.Workspace.Gallery;
                var export = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!.FindControl<Button>("GalleryExportButton")!;
                Assert.Same(gallery.Session.ExportSelectedCommand, export.Command);
                var exportCommand = Assert.IsAssignableFrom<IAsyncRelayCommand>(export.Command);
                var observedCancelAction = false;
                void OnExportStateChanged(object? sender, PropertyChangedEventArgs e) {
                    if (e.PropertyName == nameof(GalleryPhotoSessionViewModel.IsExporting) && gallery.Session.IsExporting) {
                        observedCancelAction = ReferenceEquals(gallery.Session.CancelExportCommand, gallery.ExportActionCommand);
                    }
                }
                var destination = fixture.Workspace.Gallery.Session.OutputEditor.DestinationFolder;
                var previousFiles = Directory.GetFiles(destination, "sample_watermarked*.png");
                gallery.Session.PropertyChanged += OnExportStateChanged;
                try {
                    var exporting = exportCommand.ExecuteAsync(null);
                    if (gallery.Session.IsExporting) {
                        fixture.Arrange();
                        Assert.Same(gallery.Session.CancelExportCommand, export.Command);
                        Assert.Equal(2, fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!.FindControl<TabControl>("GalleryInspectorTabs")!.SelectedIndex);
                        AssertGalleryLayout(fixture);
                    }
                    await exporting;
                } finally { gallery.Session.PropertyChanged -= OnExportStateChanged; }
                Assert.True(observedCancelAction, "The existing export action did not switch to cancellation while exporting.");
                Assert.Same(gallery.Session.ExportSelectedCommand, export.Command);
                var exportedPath = Assert.Single(Directory.GetFiles(destination, "sample_watermarked*.png").Except(previousFiles));
                using var exported = new Bitmap(exportedPath);
                var size = fixture.Workspace.Gallery.PreviewPlan!.Layout.CanvasPixelSize;
                Assert.Equal(new PixelSize(size.Width, size.Height), exported.PixelSize);
                Assert.Same(originalInstance, originalPhoto.WatermarkInstance);
            }
            fixture.Workspace.Gallery.SelectTemplateForPreview(fixture.Workspace.Gallery.SelectedTemplate!);
            await fixture.Workspace.Gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            fixture.Arrange();
            var galleryView = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var previewViewport = galleryView.FindControl<Grid>("PreviewViewport")!;
            Assert.DoesNotContain(previewViewport.GetVisualDescendants().OfType<Border>(),
                border => border.Classes.Contains("gallery-preview-notice"));
            Assert.Same(originalInstance, originalPhoto.WatermarkInstance);
            fixture.Capture("gallery-live");
            if (culture == "zh-CN" && width == 1280) {
                var session = fixture.Workspace.Gallery.Session;
                var size = new RasterImageSize(1536, 1024);
                var extra = new ImageItemViewModel(new ImageProbe(fixture.Sample.FilePath, new(1, 2), "batch.png", ImageFileFormat.Png, size, size, 1), 100);
                session.Images.Add(extra);
                session.SelectPhoto(originalPhoto, PhotoSelectionMode.Single);
                session.SelectPhoto(extra, PhotoSelectionMode.Toggle);
                Assert.True(fixture.Workspace.Gallery.IsBatchEditing);
                fixture.Workspace.Gallery.SelectedInspectorTabIndex = 0;
                fixture.Arrange();
                var hint = galleryView.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "GalleryBatchEditHint");
                Assert.True(hint.IsVisible);
                fixture.Capture("gallery-batch");
                session.Images.Remove(extra);
                session.SelectPhoto(originalPhoto, PhotoSelectionMode.Single);
            }
            fixture.Workspace.OpenSelectedTemplateInStudioCommand.Execute(null);
            Assert.True(fixture.Workspace.IsStudioActive);
            await fixture.Workspace.Studio.SetPreviewPhotoAsync(fixture.Sample.FilePath, TestContext.Current.CancellationToken);
            Assert.False(fixture.Workspace.Studio.HasPreviewError, fixture.Workspace.Studio.PreviewError);
            Assert.True(fixture.Workspace.Studio.HasPreviewBitmap);
            fixture.Arrange();
            fixture.Capture("studio");
            AssertHeader(fixture);

            var studioView = fixture.Window.FindControl<StudioView>("StudioWorkspaceView")!;
            var studioToolbar = Assert.Single(studioView.GetVisualDescendants().OfType<Border>(),
                border => border.Classes.Contains("workspace-toolbar"));
            Assert.Equal(44d, studioToolbar.Bounds.Height, 1);
            foreach (var buttonName in new[] { "StudioTemplatesButton", "StudioNewButton", "StudioCloseDraftButton", "StudioSaveButton", "StudioMoreActionsButton" }) {
                AssertInside(studioView.FindControl<Button>(buttonName)!, studioToolbar);
            }
            var studioPreviewToolbar = studioView.FindControl<Button>("StudioChoosePreviewPhotoButton")!.Parent!;
            foreach (var buttonName in new[] { "StudioChoosePreviewPhotoButton", "StudioRefreshPreviewButton", "StudioApplyToGalleryButton" }) {
                AssertInside(studioView.FindControl<Button>(buttonName)!, (Control)studioPreviewToolbar);
            }

            fixture.Workspace.ShowGalleryCommand.Execute(null);
            fixture.Arrange();
            Assert.True(fixture.Workspace.IsGalleryActive);
            Assert.Same(originalPhoto, fixture.Workspace.Gallery.Session.SelectedImage);
            Assert.Same(originalInstance, originalPhoto.WatermarkInstance);
            Assert.NotNull(fixture.Workspace.Studio.ActiveDraft);
            AssertGalleryLayout(fixture);
        });

    private static void AssertHeader(Fixture fixture) {
        var content = (Control)fixture.Window.Content!;
        var header = fixture.Window.FindControl<Grid>("WorkspaceHeader")!;
        var galleryTab = fixture.Window.FindControl<RadioButton>("GalleryWorkspaceTab")!;
        var studioTab = fixture.Window.FindControl<RadioButton>("StudioWorkspaceTab")!;
        var statusBar = fixture.Window.FindControl<Border>("WorkspaceStatusBar")!;
        Assert.Equal(74d, header.Bounds.Height, 1);
        AssertInside(header, content);
        AssertInside(galleryTab, header);
        AssertInside(studioTab, header);
        var galleryBounds = BoundsIn(galleryTab, header);
        var studioBounds = BoundsIn(studioTab, header);
        Assert.True(galleryBounds.Top >= 31);
        Assert.True(studioBounds.Top >= 31);
        Assert.True(galleryBounds.Left < studioBounds.Left);
        Assert.True(studioBounds.Right < header.Bounds.Width / 2);
        Assert.Equal(fixture.Workspace.IsGalleryActive, galleryTab.IsChecked == true);
        Assert.Equal(fixture.Workspace.IsStudioActive, studioTab.IsChecked == true);
        Assert.Equal(27d, statusBar.Bounds.Height, 1);
        AssertInside(statusBar, content);
    }

    private static void AssertGalleryLayout(Fixture fixture) {
        var gallery = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
        var toolbar = gallery.FindControl<Border>("GalleryContextToolbar")!;
        Assert.Equal(44d, toolbar.Bounds.Height, 1);
        AssertInside(toolbar, gallery);

        var grid = gallery.FindControl<Grid>("GalleryWorkspaceGrid")!;
        Assert.Equal(240d, grid.ColumnDefinitions[0].ActualWidth, 1);
        Assert.Equal(300d, grid.ColumnDefinitions[4].ActualWidth, 1);
        Assert.True(grid.ColumnDefinitions[2].ActualWidth >= 320);
        Assert.Equal(2, grid.Children.OfType<GridSplitter>().Count());
        var photos = Assert.Single(grid.Children.OfType<Border>(), border => border.Classes.Contains("filmstrip"));
        var inspector = Assert.Single(grid.Children.OfType<Border>(), border => border.Classes.Contains("inspector"));
        var library = Assert.Single(gallery.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("template-browser"));
        var preview = gallery.FindControl<Grid>("PreviewViewport")!;
        var photosBounds = BoundsIn(photos, grid);
        var libraryBounds = BoundsIn(library, grid);
        var inspectorBounds = BoundsIn(inspector, grid);
        var previewBounds = BoundsIn(preview, grid);
        // Photos on the left, preview above the style strip in the middle, inspector on the right.
        Assert.True(photosBounds.Right <= previewBounds.Left);
        Assert.True(photosBounds.Right <= libraryBounds.Left);
        Assert.True(libraryBounds.Top >= previewBounds.Bottom);
        Assert.True(libraryBounds.Right <= inspectorBounds.Left);
        Assert.Equal(160d, library.Bounds.Height, 1);
        Assert.Equal(photosBounds.Bottom, libraryBounds.Bottom, 1);
        Assert.Equal(inspectorBounds.Bottom, libraryBounds.Bottom, 1);
        foreach (var region in new Control[] { grid, photos, library, inspector, preview }) AssertInside(region, gallery);

        Assert.DoesNotContain(gallery.GetVisualDescendants().OfType<Border>(), border => border.Classes.Contains("bottom-bar"));
        Assert.Null(gallery.FindControl<Button>("GalleryV8ApplyTemplateButton"));
        var export = gallery.FindControl<Button>("GalleryExportButton")!;
        Assert.Contains("primary", export.Classes);
        Assert.Same(fixture.Workspace.Gallery.ExportActionCommand, export.Command);
        AssertInside(export, toolbar);
        AssertInside((Control)export.Content!, export);
        Assert.Equal(toolbar.Bounds.Width - toolbar.Padding.Right, BoundsIn(export, toolbar).Right, 1);
        var customize = Assert.Single(library.GetVisualDescendants().OfType<Button>(), button => button.Name == "GalleryCustomizeInStudioButton");
        Assert.Same(fixture.Workspace.OpenSelectedTemplateInStudioCommand, customize.Command);
        var workspace = fixture.Workspace.Gallery;
        // History and photo stepping sit in the toolbar, left of the export button.
        foreach (var (name, command) in new (string, System.Windows.Input.ICommand)[] {
            ("GalleryUndoButton", workspace.UndoCommand), ("GalleryRedoButton", workspace.RedoCommand),
            ("GalleryRestorePhotoButton", workspace.RestorePhotoCommand),
            ("GalleryPreviousPhotoButton", workspace.Session.SelectPreviousPhotoCommand), ("GalleryNextPhotoButton", workspace.Session.SelectNextPhotoCommand) }) {
            var button = gallery.FindControl<Button>(name)!;
            Assert.Same(command, button.Command);
            AssertInside(button, toolbar);
            Assert.True(BoundsIn(button, toolbar).Right <= BoundsIn(export, toolbar).Left);
        }
        foreach (var name in new[] { "GalleryMoreActionsButton", "GallerySyncSelectedButton" }) {
            Assert.Null(gallery.FindControl<Button>(name));
        }
    }

    private static Rect BoundsIn(Control control, Visual parent) => new(
        control.TranslatePoint(default, parent) ?? throw new InvalidOperationException("The layout control is detached."), control.Bounds.Size);

    private static void AssertInside(Control control, Control container) {
        var bounds = BoundsIn(control, container);
        Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{control.Name ?? control.GetType().Name} has no layout area.");
        Assert.True(bounds.Left >= -1 && bounds.Top >= -1
            && bounds.Right <= container.Bounds.Width + 1 && bounds.Bottom <= container.Bounds.Height + 1,
            $"{control.Name ?? control.GetType().Name} {bounds} overflows {container.Name ?? container.GetType().Name} {container.Bounds.Size}.");
    }

    internal sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        private readonly string _culture;
        private readonly int _width;
        private readonly int _height;
        private readonly string _directory;

        public Fixture(string culture, int width, int height, string? outputDirectory = null) {
            _culture = culture;
            _width = width;
            _height = height;
            _directory = outputDirectory ?? Environment.GetEnvironmentVariable("PARERGON_GALLERY_UI_REVIEW_DIRECTORY")
                ?? Path.Combine(RepositoryRoot(), "build", "gallery-simplified-review");
            Directory.CreateDirectory(_directory);
            Sample = new TemplatePreviewRegistry().TryGetSample("v8.classic-camera")
                ?? throw new InvalidOperationException("The bundled Classic Camera photo sample is missing.");
            var localization = new LocalizationService(culture, preferencePath: null);
            localization.Initialize();
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton<IImageMetadataSource>(new SampleMetadataSource(Sample.Registration.Metadata))
                .AddSingleton(new ApplicationConfigurationService(null, null))

                .AddSingleton(new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(_directory, "absent-library-" + Guid.NewGuid().ToString("N")) })
                .BuildServiceProvider();
            Workspace = _services.GetRequiredService<WorkspaceViewModel>();
            Window = new MainWindow(localization) { DataContext = Workspace, Width = width, Height = height };
            Arrange();
        }

        public MainWindow Window { get; }
        public WorkspaceViewModel Workspace { get; }
        public TemplatePreviewSample Sample { get; }

        public async Task PreparePhotoAsync() {
            var gallery = Workspace.Gallery;
            await gallery.InitializeAsync(TestContext.Current.CancellationToken);
            await gallery.Session.AddImagesAsync([Sample.FilePath]);
            var photo = Assert.Single(gallery.Session.Images);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (!gallery.Session.HasSourceImage || photo.Metadata.CameraModel is null) {
                Assert.True(DateTime.UtcNow < deadline, "The fixed-metadata sample failed to load: " + gallery.Session.StatusMessage);
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
            photo.IsSelected = true;
            gallery.SelectedTemplate = gallery.LibraryEntries.Single(entry => entry.TemplateId == "builtin.classic-camera-v8");
            Assert.False(gallery.HasError, gallery.Error);
            Assert.NotNull(gallery.ActiveInstance);
            Arrange();
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(gallery.HasPreviewError, gallery.PreviewError);
            Assert.True(gallery.Session.HasPreviewBitmap);
            gallery.Session.OutputEditor.DestinationFolder = _directory;
            Arrange();
        }

        public void Arrange() {
            var size = new Size(_width, _height);
            Window.Measure(size);
            Window.Arrange(new Rect(default, size));
            Window.UpdateLayout();
            var content = (Control)Window.Content!;
            foreach (var child in content.GetVisualDescendants().OfType<Layoutable>()) {
                child.InvalidateMeasure();
                child.InvalidateArrange();
            }
            content.InvalidateMeasure();
            content.InvalidateArrange();
            content.Measure(size);
            content.Arrange(new Rect(default, size));
            content.UpdateLayout();
        }

        /// <summary>Saves one control (such as an open flyout panel) at its own size, in both themes.</summary>
        public void CaptureControl(Control control, string name) {
            var application = Application.Current!;
            var original = application.RequestedThemeVariant;
            try {
                foreach (var (variant, suffix) in new[] { (ThemeVariant.Light, ""), (ThemeVariant.Dark, "-dark") }) {
                    application.RequestedThemeVariant = variant;
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    control.Measure(Size.Infinity);
                    control.Arrange(new Rect(control.DesiredSize));
                    var size = new PixelSize(Math.Max(1, (int)Math.Ceiling(control.Bounds.Width)), Math.Max(1, (int)Math.Ceiling(control.Bounds.Height)));
                    using var bitmap = new RenderTargetBitmap(size);
                    bitmap.Render(control);
                    bitmap.Save(Path.Combine(_directory, $"{name}-{_culture}{suffix}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally {
                application.RequestedThemeVariant = original;
            }
        }

        public void Capture(string workspace) {
            var application = Application.Current!;
            var original = application.RequestedThemeVariant;
            try {
                foreach (var (variant, suffix) in new[] { (ThemeVariant.Light, ""), (ThemeVariant.Dark, "-dark") }) {
                    application.RequestedThemeVariant = variant;
                    Arrange();
                    using var bitmap = new RenderTargetBitmap(new PixelSize(_width, _height));
                    bitmap.Render((Visual)Window.Content!);
                    bitmap.Save(Path.Combine(_directory, $"{workspace}-{_culture}-{_width}x{_height}{suffix}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally {
                application.RequestedThemeVariant = original;
                Arrange();
            }
        }

        public void Dispose() {
            Window.DataContext = null;
            Window.Close();
            _services.Dispose();
        }

        private static string RepositoryRoot() {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) {
                if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx"))) return directory.FullName;
            }
            return Directory.GetCurrentDirectory();
        }
    }

    private sealed class SampleMetadataSource(ImageMetadata metadata) : IImageMetadataSource {
        public ImageMetadata Read(ImageMetadataReadRequest request) => metadata;
    }
}
