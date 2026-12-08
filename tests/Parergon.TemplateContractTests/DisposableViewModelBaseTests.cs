using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Settings;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class DisposableViewModelBaseTests
{
    [Fact]
    public void Dispose_sets_IsDisposed_before_calling_OnDisposing_and_is_idempotent()
    {
        var vm = new ProbeDisposableViewModel();

        Assert.False(vm.CurrentIsDisposed);

        vm.Dispose();
        vm.Dispose();

        Assert.True(vm.CurrentIsDisposed);
        Assert.Equal(1, vm.DisposingCallCount);
        Assert.True(vm.WasDisposedInsideOnDisposing);
    }

    [Fact]
    public async Task Concurrent_Dispose_calls_execute_OnDisposing_strictly_once()
    {
        var vm       = new ProbeDisposableViewModel();
        var startBar = new Barrier(8);

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() =>
            {
                startBar.SignalAndWait(TestContext.Current.CancellationToken);
                vm.Dispose();
            }, TestContext.Current.CancellationToken))
            .ToArray();

        await Task.WhenAll(tasks);

        Assert.True(vm.CurrentIsDisposed);
        Assert.Equal(1, vm.DisposingCallCount);
        Assert.True(vm.WasDisposedInsideOnDisposing);
    }

    [Fact]
    public void Migrated_representative_ViewModels_support_idempotent_double_Dispose()
    {
        var settings = new SettingsViewModel();
        settings.Dispose();
        settings.Dispose();

        var browser = new TemplateLibraryBrowserViewModel(
            new ObservableCollection<StudioLibraryEntryViewModel>(),
            LocalizationService.English);
        var galleryLibrary = new GalleryTemplateLibraryViewModel(
            browser,
            LocalizationService.English,
            _ =>
            {
            });
        galleryLibrary.Dispose();
        galleryLibrary.Dispose();
        browser.Dispose();
        browser.Dispose();

        var path = Path.GetFullPath(Path.Combine("build", "disposable-vm-probe", "photo.jpg"));
        var size = new RasterImageSize(100, 100);
        var image = new ImageItemViewModel(
            new ImageProbe(path, new ImageFileVersion(1, 1), path, ImageFileFormat.Jpeg, size, size, 1),
            100);
        image.Dispose();
        image.Dispose();

        using var services = new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton<ITemplateLibraryRepository>(new ControlledStudioRepository(StudioTestFixtures.Document()))
            .AddSingleton(new ApplicationConfigurationService(null, null))
            .BuildServiceProvider();

        var workspace = services.GetRequiredService<WorkspaceViewModel>();
        workspace.Dispose();
        workspace.Dispose();
    }

    private sealed class ProbeDisposableViewModel : DisposableViewModelBase
    {
        private int _callCount;

        public bool CurrentIsDisposed => IsDisposed;

        public int DisposingCallCount => Volatile.Read(ref _callCount);

        public bool WasDisposedInsideOnDisposing
        {
            get;
            private set;
        }

        protected override void OnDisposing()
        {
            WasDisposedInsideOnDisposing = IsDisposed;
            Interlocked.Increment(ref _callCount);
        }
    }
}
