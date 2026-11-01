using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateThumbnailEntryTests {
    static TemplateThumbnailEntryTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public async Task Only_visible_entries_load_and_hidden_entries_release_their_ui_reference() {
        using var fixture = new Fixture();
        var entry = fixture.Entry;

        Assert.False(entry.HasThumbnail);
        Assert.False(entry.IsThumbnailLoading);
        Assert.Equal(0, fixture.Renderer.CallCount);
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;
        var firstBitmap = Assert.IsType<WriteableBitmap>(entry.Thumbnail);
        Assert.True(entry.HasThumbnail);
        Assert.Equal(1, fixture.Renderer.CallCount);

        entry.SetThumbnailVisible(false);

        Assert.Null(entry.Thumbnail);
        Assert.False(entry.HasThumbnail);
        Assert.False(entry.IsThumbnailLoading);
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;
        Assert.Same(firstBitmap, entry.Thumbnail);
        Assert.Equal(1, fixture.Renderer.CallCount);
    }

    [Fact]
    public async Task Rename_preserves_the_thumbnail_without_rendering_again() {
        using var fixture = new Fixture();
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;
        var previousBitmap = entry.Thumbnail;

        entry.UpdateDocument(fixture.Document with {
            Name = "Renamed landscape",
            UpdatedAt = fixture.Document.UpdatedAt.AddMinutes(1),
        });
        await entry.ThumbnailWork;

        Assert.Equal("Renamed landscape", entry.Name);
        Assert.Same(previousBitmap, entry.Thumbnail);
        Assert.Equal(1, fixture.Renderer.CallCount);
    }

    [Fact]
    public async Task Saved_configuration_refreshes_a_visible_thumbnail() {
        using var fixture = new Fixture();
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;
        var previousBitmap = entry.Thumbnail;

        entry.UpdateDocument(fixture.BlackDocument());
        await entry.ThumbnailWork;

        Assert.Equal(2, fixture.Renderer.CallCount);
        Assert.NotSame(previousBitmap, entry.Thumbnail);
        Assert.Equal(BackgroundMode.Black, fixture.Renderer.Requests.Last().Template.Background.Mode);
        Assert.False(entry.HasThumbnailError);
    }

    [Fact]
    public async Task Saving_while_hidden_defers_rendering_until_the_entry_is_visible() {
        using var fixture = new Fixture();

        fixture.Entry.UpdateDocument(fixture.BlackDocument());

        Assert.Equal(0, fixture.Renderer.CallCount);
        Assert.Null(fixture.Entry.Thumbnail);
        fixture.Entry.SetThumbnailVisible(true);
        await fixture.Entry.ThumbnailWork;
        Assert.Equal(1, fixture.Renderer.CallCount);
        Assert.Equal(BackgroundMode.Black, Assert.Single(fixture.Renderer.Requests).Template.Background.Mode);
    }

    [Fact]
    public async Task Hidden_entry_does_not_accept_an_inflight_result_and_can_load_again() {
        using var fixture = new Fixture(blockFirst: true);
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        var pending = entry.ThumbnailWork;
        await fixture.WaitForFirstRenderAsync();

        entry.SetThumbnailVisible(false);
        fixture.Renderer.ReleaseFirst();
        await pending;

        Assert.Null(entry.Thumbnail);
        Assert.False(entry.IsThumbnailLoading);
        Assert.False(entry.HasThumbnailError);
        Assert.Equal(0, fixture.Service.CachedEntryCount);
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;
        Assert.True(entry.HasThumbnail);
        Assert.Equal(2, fixture.Renderer.CallCount);
    }

    [Fact]
    public async Task Old_inflight_result_cannot_replace_a_new_saved_configuration() {
        using var fixture = new Fixture(blockFirst: true);
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        var oldWork = entry.ThumbnailWork;
        await fixture.WaitForFirstRenderAsync();

        entry.UpdateDocument(fixture.BlackDocument());
        var newWork = entry.ThumbnailWork;
        Assert.NotSame(oldWork, newWork);
        fixture.Renderer.ReleaseFirst();
        await Task.WhenAll(oldWork, newWork);

        Assert.Equal(2, fixture.Renderer.CallCount);
        Assert.Same(fixture.Renderer.CreatedBitmaps[2], entry.Thumbnail);
        Assert.NotSame(fixture.Renderer.CreatedBitmaps[1], entry.Thumbnail);
        Assert.Equal(BackgroundMode.Black, entry.UserDocument!.SavedOverrides.BackgroundModeOverride);
        Assert.False(entry.IsThumbnailLoading);
        Assert.False(entry.HasThumbnailError);
        Assert.Equal(1, fixture.Service.CachedEntryCount);
    }

    [Fact]
    public async Task Failed_render_exposes_retry_and_success_clears_the_failure() {
        using var fixture = new Fixture(failFirst: true);
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        await entry.ThumbnailWork;

        Assert.True(entry.HasThumbnailError);
        Assert.False(entry.HasThumbnail);
        Assert.False(entry.IsThumbnailLoading);
        Assert.True(entry.RetryThumbnailCommand.CanExecute(null));
        entry.RetryThumbnailCommand.Execute(null);
        await entry.ThumbnailWork;

        Assert.True(entry.HasThumbnail);
        Assert.False(entry.HasThumbnailError);
        Assert.False(entry.RetryThumbnailCommand.CanExecute(null));
        Assert.Equal(2, fixture.Renderer.CallCount);
    }

    [Fact]
    public async Task Disposal_during_render_prevents_late_ui_and_cache_references() {
        using var fixture = new Fixture(blockFirst: true);
        var entry = fixture.Entry;
        entry.SetThumbnailVisible(true);
        var pending = entry.ThumbnailWork;
        await fixture.WaitForFirstRenderAsync();

        entry.Dispose();
        fixture.Renderer.ReleaseFirst();
        await pending;
        entry.SetThumbnailVisible(true);

        Assert.Null(entry.Thumbnail);
        Assert.False(entry.HasThumbnail);
        Assert.False(entry.IsThumbnailLoading);
        Assert.False(entry.RetryThumbnailCommand.CanExecute(null));
        Assert.Equal(0, fixture.Service.CachedEntryCount);
        Assert.Equal(1, fixture.Renderer.CallCount);
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;

        public Fixture(bool blockFirst = false, bool failFirst = false) {
            Renderer = new ControlledRenderer(blockFirst, failFirst);
            var localization = new LocalizationService("en-US", preferencePath: null);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(localization)
                .AddSingleton<ITemplateThumbnailRenderer>(Renderer)
                .BuildServiceProvider();
            var host = _services.GetRequiredService<MainViewModel>();
            var loaded = _services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
            Document = _services.GetRequiredService<UserTemplateSerializer>().Create(
                Guid.NewGuid().ToString("N"), "Landscape", loaded.Template.Id,
                loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
                new RuntimeTemplateOverrides(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);
            Service = _services.GetRequiredService<TemplateThumbnailService>();
            Entry = new TemplateBrowserEntryViewModel(
                host.TemplateBrowser, localization, preset: null, Document,
                Service, _services.GetRequiredService<TemplateThumbnailRequestFactory>());
        }

        public UserTemplateDocument Document { get; }
        public ControlledRenderer Renderer { get; }
        public TemplateThumbnailService Service { get; }
        public TemplateBrowserEntryViewModel Entry { get; }

        public UserTemplateDocument BlackDocument() => Document with {
            SavedOverrides = new RuntimeTemplateOverrides { BackgroundModeOverride = BackgroundMode.Black },
            UpdatedAt = Document.UpdatedAt.AddMinutes(1),
        };

        public Task WaitForFirstRenderAsync() => Renderer.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        public void Dispose() {
            Entry.Dispose();
            Renderer.ReleaseFirst();
            _services.Dispose();
        }
    }

    private sealed class ControlledRenderer(bool blockFirst, bool failFirst) : ITemplateThumbnailRenderer {
        private readonly ManualResetEventSlim _releaseFirst = new(false);
        private readonly CancellationToken _testCancellation = TestContext.Current.CancellationToken;
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);
        public TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<TemplateThumbnailRequest> Requests { get; } = new();
        public ConcurrentDictionary<int, Bitmap> CreatedBitmaps { get; } = new();

        public Bitmap Render(TemplateThumbnailRequest request) {
            var call = Interlocked.Increment(ref _callCount);
            Requests.Enqueue(request);
            if (call == 1) {
                FirstStarted.TrySetResult();
                if (blockFirst && !_releaseFirst.Wait(TimeSpan.FromSeconds(10), _testCancellation)) {
                    throw new TimeoutException("The thumbnail test did not release its controlled renderer.");
                }
                if (failFirst) {
                    throw new IOException("Simulated thumbnail render failure.");
                }
            }
            var bitmap = new WriteableBitmap(new PixelSize(4, 3), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = bitmap.Lock()) {
                var color = request.Template.Background.Mode == BackgroundMode.Black
                    ? unchecked((int)0xff172b36)
                    : unchecked((int)0xffb4d4e7);
                for (var y = 0; y < 3; y++) {
                    for (var x = 0; x < 4; x++) {
                        Marshal.WriteInt32(buffer.Address, (y * buffer.RowBytes) + (x * 4), color);
                    }
                }
            }
            CreatedBitmaps[call] = bitmap;
            return bitmap;
        }

        public void ReleaseFirst() => _releaseFirst.Set();
    }
}
