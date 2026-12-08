using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageImportSelectionTests
{
    static ImageImportSelectionTests()
    {
        var synchronizationContext = SynchronizationContext.Current;
        try
        {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(synchronizationContext);
        }
    }

    [Fact]
    public async Task Import_selects_first_image_of_latest_batch_and_disables_preview_import_until_collection_is_empty()
    {
        using var services = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var viewModel  = services.GetRequiredService<GalleryPhotoSessionViewModel>();
        var firstPath  = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        var secondPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "DJI.jpg");
        var thirdPath  = Path.Combine(AppContext.BaseDirectory, "fixtures", "raster-logos", "apple.png");

        Assert.True(viewModel.CanImportFromPreview);

        await viewModel.AddImagesAsync([firstPath, secondPath]);

        Assert.Equal(2, viewModel.Images.Count);
        Assert.Same(viewModel.Images[0], viewModel.SelectedImage);
        Assert.Equal(firstPath, viewModel.SelectedImage!.SourcePath);
        Assert.Equal(1, viewModel.SelectedImageCount);
        Assert.False(viewModel.CanImportFromPreview);

        await viewModel.AddImagesAsync([thirdPath, secondPath]);

        Assert.Equal(3, viewModel.Images.Count);
        Assert.Same(viewModel.Images[2], viewModel.SelectedImage);
        Assert.Equal(thirdPath, viewModel.SelectedImage!.SourcePath);
        Assert.False(viewModel.CanImportFromPreview);

        viewModel.ClearImagesCommand.Execute(null);

        Assert.Null(viewModel.SelectedImage);
        Assert.True(viewModel.CanImportFromPreview);
    }

    [Fact]
    public Task Removing_selected_photos_preserves_other_photos_preview_and_original_files_and_releases_thumbnails() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            using var services  = CreateServices();
            var       session   = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            var       cache     = services.GetRequiredService<ThumbnailCache>();
            var       probe     = services.GetRequiredService<ImageProbeService>();
            var       photos    = PhotoPaths.Select(path => new ImageItemViewModel(probe.Probe(path), 100)).ToArray();
            var       originals = photos.Select(photo => File.ReadAllBytes(photo.SourcePath)).ToArray();
            foreach (var photo in photos)
            {
                session.Images.Add(photo);
                cache.Store(photo.ThumbnailKey, new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96),
                    PixelFormat.Bgra8888, AlphaFormat.Premul), ThumbnailPriority.Selected);
                photo.SetThumbnail(cache.TryAcquire(photo.ThumbnailKey)!);
            }

            session.SelectedImage = photos[1];
            photos[0].IsSelected  = true;
            photos[2].IsSelected  = true;

            session.RemoveSelectedImagesCommand.Execute(null);

            Assert.Same(photos[1], Assert.Single(session.Images));
            Assert.Same(photos[1], session.SelectedImage);
            Assert.True(photos[1].IsCurrent);
            Assert.False(photos[1].IsSelected);
            Assert.NotNull(photos[1].ThumbnailBitmap);
            Assert.Equal(0, session.SelectedImageCount);
            Assert.False(session.RemoveSelectedImagesCommand.CanExecute(null));
            foreach (var removed in new[] { photos[0], photos[2] })
            {
                Assert.Null(removed.ThumbnailBitmap);
                Assert.Null(cache.TryAcquire(removed.ThumbnailKey));
            }

            for (var index = 0; index < photos.Length; index++)
            {
                Assert.Equal(originals[index], File.ReadAllBytes(photos[index].SourcePath));
            }

            photos[0].IsSelected = false;
            Assert.Equal(0, session.SelectedImageCount);
        });

    [Theory]
    [InlineData(0, 0, 1, 2)]
    [InlineData(1, 1, 1, 2)]
    [InlineData(2, 1, 2, 0)]
    public Task Removing_the_current_photo_previews_the_next_remaining_photo_or_previous_at_the_end(
        int currentIndex, int firstRemovedIndex, int lastRemovedIndex, int expectedIndex) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var services = CreateServices();
            var       session  = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            await session.AddImagesAsync(PhotoPaths);
            var photos = session.Images.ToArray();
            foreach (var photo in photos)
            {
                photo.IsSelected = false;
            }

            session.SelectedImage = photos[currentIndex];
            for (var index = firstRemovedIndex; index <= lastRemovedIndex; index++)
            {
                photos[index].IsSelected = true;
            }

            session.RemoveSelectedImagesCommand.Execute(null);

            Assert.Same(photos[expectedIndex], session.SelectedImage);
            Assert.True(photos[expectedIndex].IsCurrent);
            Assert.False(photos[currentIndex].IsCurrent);
            Assert.Equal(0, session.SelectedImageCount);
            Assert.All(session.Images, photo => Assert.False(photo.IsSelected));
        });

    [Fact]
    public Task Removing_all_photos_restores_empty_state_and_allows_reimporting_the_same_files() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var services = CreateServices();
            var       session  = services.GetRequiredService<GalleryPhotoSessionViewModel>();
            await session.AddImagesAsync(PhotoPaths);
            session.ToggleSelectAllImagesCommand.Execute(null);

            session.RemoveSelectedImagesCommand.Execute(null);

            Assert.Empty(session.Images);
            Assert.Null(session.SelectedImage);
            Assert.Null(session.PreviewBitmap);
            Assert.False(session.HasSourceImage);
            Assert.True(session.IsPreviewEmpty);
            Assert.True(session.CanImportFromPreview);
            Assert.False(session.ToggleSelectAllImagesCommand.CanExecute(null));
            Assert.False(session.RemoveSelectedImagesCommand.CanExecute(null));
            session.RemoveSelectedImagesCommand.Execute(null);
            Assert.Empty(session.Images);

            await session.AddImagesAsync(PhotoPaths);
            Assert.Equal(3, session.Images.Count);
            Assert.Same(session.Images[0], session.SelectedImage);
            Assert.Equal(1, session.SelectedImageCount);
            Assert.True(session.RemoveSelectedImagesCommand.CanExecute(null));
        });

    private static string[] PhotoPaths =>
    [
        Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"),
        Path.Combine(AppContext.BaseDirectory, "fixtures", "DJI.jpg"),
        Path.Combine(AppContext.BaseDirectory, "fixtures", "raster-logos", "apple.png"),
    ];

    private static ServiceProvider CreateServices() => new ServiceCollection().AddWatermarkApplication()
        .AddSingleton(new ApplicationConfigurationService(null, null))
        .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
        .BuildServiceProvider();
}
