using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Services;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageImportSelectionTests {
    static ImageImportSelectionTests() {
        var synchronizationContext = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        } finally {
            SynchronizationContext.SetSynchronizationContext(synchronizationContext);
        }
    }

    [Fact]
    public async Task Import_selects_first_image_of_latest_batch_and_disables_preview_import_until_collection_is_empty() {
        using var services = new ServiceCollection()
            .AddWatermarkApplication()
            .BuildServiceProvider();
        var viewModel = services.GetRequiredService<GalleryPhotoSessionViewModel>();
        var firstPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
        var secondPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "DJI.jpg");
        var thirdPath = Path.Combine(AppContext.BaseDirectory, "fixtures", "raster-logos", "apple.png");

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
}
