using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

// Its bounded waits observe dispatcher continuations; see the collection note.
[Collection(UiDispatcherTimingTestCollection.Name)]
public sealed class WorkspaceLibraryRefreshTests
{
    [Fact]
    public Task
        Publishing_while_gallery_refresh_is_running_retries_after_command_completion_without_reapplying_photos() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var source            = StudioTestFixtures.Document();
            var repository        = new PausedReadRepository(source);
            var staleRead         = repository.PauseRead(2);
            var latestRead        = repository.PauseRead(3);
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton<ITemplateLibraryRepository>(repository)
                .BuildServiceProvider();
            var workspace = services.GetRequiredService<WorkspaceViewModel>();
            await workspace.Gallery.InitializeAsync(cancellationToken);

            var size = new RasterImageSize(100, 100);
            var photo = new ImageItemViewModel(new ImageProbe("photo.jpg", new ImageFileVersion(1, 1), "photo.jpg",
                ImageFileFormat.Jpeg, size, size, 1), 100);
            var instance = services.GetRequiredService<GalleryInstanceService>().Apply(source, photo.PhotoId);
            photo.WatermarkInstance = instance;
            workspace.Gallery.Session.Images.Add(photo);
            workspace.Studio.OpenDraft(StudioDraft.FromLibrary(source));

            try
            {
                var firstRefresh = workspace.Gallery.RefreshLibraryCommand.ExecuteAsync(null);
                await staleRead.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                Assert.True(workspace.Gallery.IsBusy);

                workspace.Studio.SaveAsCommand.Execute(null);
                workspace.Studio.SaveName = "Published during a Gallery read";
                await workspace.Studio.ConfirmNameCommand.ExecuteAsync(null);
                Assert.False(workspace.Studio.HasError, workspace.Studio.ErrorMessage);
                Assert.True(workspace.IsGalleryActive);
                Assert.Equal(2, repository.ReadCalls);
                Assert.DoesNotContain(workspace.Gallery.LibraryEntries, entry => entry.Name == repository.Latest.Name);

                // The first read captured the old catalog before Studio published.
                // Its IsBusy=false event occurs while AsyncRelayCommand is still running.
                staleRead.Release.TrySetResult();
                await firstRefresh.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                await latestRead.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                Assert.Equal(3, repository.ReadCalls);
                Assert.True(workspace.Gallery.IsBusy);
                Assert.DoesNotContain(workspace.Gallery.LibraryEntries, entry => entry.Name == repository.Latest.Name);

                latestRead.Release.TrySetResult();
                await workspace.Gallery.RefreshLibraryCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(10),
                    cancellationToken);

                Assert.Equal(3, repository.ReadCalls);
                Assert.False(workspace.Gallery.IsBusy);
                Assert.False(workspace.Gallery.HasError, workspace.Gallery.Error);
                Assert.Contains(workspace.Gallery.LibraryEntries, entry =>
                    entry.TemplateId == repository.Latest.TemplateId
                    && entry.Name == "Published during a Gallery read");
                Assert.Same(instance, photo.WatermarkInstance);
                Assert.Equal(source.CurrentRevision.Snapshot.ContentHash, instance.Snapshot.ContentHash);
                Assert.Equal(source.Name, instance.Metadata.Name);
                Assert.Equal(source.TemplateId, instance.Source.TemplateId);
                Assert.Equal(0, instance.EditRevision);
                Assert.Empty(instance.Overrides);
            }
            finally
            {
                staleRead.Release.TrySetResult();
                latestRead.Release.TrySetResult();
            }
        });

    private sealed class PausedRead
    {
        public TaskCompletionSource Started
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release
        {
            get;
        } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class PausedReadRepository(TemplateLibraryDocument initial) : ITemplateLibraryRepository
    {
        private readonly ControlledStudioRepository  _writes = new(initial);
        private readonly Dictionary<int, PausedRead> _reads  = [];

        public int ReadCalls
        {
            get;
            private set;
        }

        public TemplateLibraryDocument Latest => _writes.Latest;

        public PausedRead PauseRead(int call)
        {
            var read = new PausedRead();
            _reads.Add(call, read);
            return read;
        }

        public async Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(
            CancellationToken cancellationToken = default)
        {
            var call     = ++ReadCalls;
            var captured = Latest;
            if (_reads.TryGetValue(call, out var read))
            {
                read.Started.TrySetResult();
                await read.Release.Task.WaitAsync(cancellationToken);
            }

            return [new("memory", captured, null)];
        }

        public Task<TemplateLibraryDocument>
            LoadAsync(string templateId, CancellationToken cancellationToken = default) =>
            _writes.LoadAsync(templateId, cancellationToken);

        public Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            _writes.CreateAsync(metadata, snapshot, cancellationToken);

        public Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
            TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default) =>
            _writes.SaveAsync(templateId, expectedEntryVersion, metadata, snapshot, cancellationToken);

        public Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
            CancellationToken cancellationToken = default) =>
            _writes.RenameAsync(templateId, expectedEntryVersion, name, cancellationToken);

        public Task DeleteAsync(string templateId, long expectedEntryVersion,
            CancellationToken cancellationToken = default) =>
            _writes.DeleteAsync(templateId, expectedEntryVersion, cancellationToken);
    }
}
