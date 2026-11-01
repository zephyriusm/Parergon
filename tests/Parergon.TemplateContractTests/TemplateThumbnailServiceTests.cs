using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateThumbnailServiceTests {
    static TemplateThumbnailServiceTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public async Task Cache_hits_share_a_bitmap_but_hold_independent_leases_through_service_disposal() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer);
        var request = CreateRequest("same");
        using var first = await service.AcquireAsync(request, TestContext.Current.CancellationToken);
        using var second = await service.AcquireAsync(request, TestContext.Current.CancellationToken);
        var bitmap = Assert.IsType<TrackingBitmap>(first.Bitmap);

        Assert.Same(first.Bitmap, second.Bitmap);
        Assert.Equal(1, renderer.CallCount);
        Assert.Equal(1, service.CachedEntryCount);
        Assert.Equal(16, service.CachedBytes);
        service.Dispose();
        Assert.Equal(0, service.CachedEntryCount);
        Assert.Equal(0, service.CachedBytes);
        Assert.Equal(0, bitmap.DisposeCount);
        first.Dispose();
        Assert.Equal(0, bitmap.DisposeCount);
        AssertReadable(second.Bitmap);
        second.Dispose();
        second.Dispose();

        Assert.Equal(1, bitmap.DisposeCount);
        Assert.Throws<ObjectDisposedException>(() => first.Bitmap);
        Assert.Throws<ObjectDisposedException>(() => second.Bitmap);
    }

    [Fact]
    public async Task Concurrent_misses_for_one_key_render_once_and_return_separate_leases() {
        using var blockedRender = new BlockedRender();
        var renderer = new FakeRenderer { BeforeRender = blockedRender.BeforeRender };
        using var service = CreateService(renderer);
        var request = CreateRequest("deduplicated");
        var acquisitions = Enumerable.Range(0, 8)
            .Select(_ => service.AcquireAsync(request, TestContext.Current.CancellationToken)).ToArray();
        await blockedRender.WaitUntilStartedAsync();
        Assert.Equal(1, renderer.CallCount);
        blockedRender.Release();
        var leases = await Task.WhenAll(acquisitions);
        try {
            Assert.Equal(1, renderer.CallCount);
            Assert.Equal(1, renderer.MaximumConcurrency);
            Assert.Equal(1, service.CachedEntryCount);
            Assert.All(leases, lease => Assert.Same(leases[0].Bitmap, lease.Bitmap));
            Assert.NotSame(leases[0], leases[1]);
        }
        finally {
            foreach (var lease in leases) {
                lease.Dispose();
            }
        }
    }

    [Fact]
    public async Task Canceling_a_queued_request_prevents_its_renderer_from_running() {
        using var blockedRender = new BlockedRender();
        var renderer = new FakeRenderer { BeforeRender = blockedRender.BeforeRender };
        using var service = CreateService(renderer);
        var first = service.AcquireAsync(CreateRequest("first"), TestContext.Current.CancellationToken);
        await blockedRender.WaitUntilStartedAsync();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var queued = service.AcquireAsync(CreateRequest("queued"), cancellation.Token);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Equal(1, renderer.CallCount);
        Assert.False(first.IsCompleted);
        blockedRender.Release();
        using var firstLease = await first;

        Assert.Equal(1, renderer.CallCount);
        Assert.Equal(1, service.CachedEntryCount);
        AssertReadable(firstLease.Bitmap);
    }

    [Fact]
    public async Task Canceling_an_inflight_render_disposes_its_result_and_allows_a_later_retry() {
        using var blockedRender = new BlockedRender();
        var renderer = new FakeRenderer { BeforeRender = blockedRender.BeforeRender };
        using var service = CreateService(renderer);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var request = CreateRequest("canceled-inflight");
        var pending = service.AcquireAsync(request, cancellation.Token);
        await blockedRender.WaitUntilStartedAsync();

        cancellation.Cancel();
        Assert.False(pending.IsCompleted);
        blockedRender.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        var abandoned = Assert.Single(renderer.Produced);
        Assert.Equal(1, abandoned.DisposeCount);
        Assert.Equal(0, service.CachedEntryCount);
        Assert.Equal(0, service.CachedBytes);
        using var retried = await service.AcquireAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(2, renderer.CallCount);
        Assert.NotSame(abandoned, retried.Bitmap);
        AssertReadable(retried.Bitmap);
    }

    [Fact]
    public async Task An_already_canceled_request_never_renders_or_borrows_a_cached_bitmap() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer);
        var cachedRequest = CreateRequest("cached");
        using var lease = await service.AcquireAsync(cachedRequest, TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.AcquireAsync(cachedRequest, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.AcquireAsync(CreateRequest("missing"), cancellation.Token));

        Assert.Equal(1, renderer.CallCount);
        Assert.Equal(1, service.CachedEntryCount);
    }

    [Fact]
    public async Task A_renderer_failure_is_not_cached_and_does_not_block_the_next_attempt() {
        var renderer = new FakeRenderer {
            BeforeRender = call => {
                if (call == 1) {
                    throw new InvalidOperationException("Simulated native rendering failure.");
                }
            },
        };
        using var service = CreateService(renderer);
        var request = CreateRequest("retry");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AcquireAsync(request, TestContext.Current.CancellationToken));
        Assert.Equal(0, service.CachedEntryCount);
        Assert.Equal(0, service.CachedBytes);
        using var retried = await service.AcquireAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(2, renderer.CallCount);
        Assert.Equal(1, service.CachedEntryCount);
        AssertReadable(retried.Bitmap);
    }

    [Fact]
    public async Task Entry_limit_evicts_the_least_recently_used_bitmap_after_cache_hits_refresh_recency() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer, maxEntries: 2);
        var firstRequest = CreateRequest("first");
        var secondRequest = CreateRequest("second");
        TrackingBitmap firstBitmap;
        TrackingBitmap secondBitmap;
        using (var lease = await service.AcquireAsync(firstRequest, TestContext.Current.CancellationToken)) {
            firstBitmap = Assert.IsType<TrackingBitmap>(lease.Bitmap);
        }
        using (var lease = await service.AcquireAsync(secondRequest, TestContext.Current.CancellationToken)) {
            secondBitmap = Assert.IsType<TrackingBitmap>(lease.Bitmap);
        }
        using (var touched = await service.AcquireAsync(firstRequest, TestContext.Current.CancellationToken)) {
            Assert.Same(firstBitmap, touched.Bitmap);
        }
        using var third = await service.AcquireAsync(CreateRequest("third"), TestContext.Current.CancellationToken);

        Assert.Equal(3, renderer.CallCount);
        Assert.Equal(2, service.CachedEntryCount);
        Assert.Equal(32, service.CachedBytes);
        Assert.Equal(0, firstBitmap.DisposeCount);
        Assert.Equal(1, secondBitmap.DisposeCount);
        using var reloadedSecond = await service.AcquireAsync(secondRequest, TestContext.Current.CancellationToken);

        Assert.Equal(4, renderer.CallCount);
        Assert.NotSame(secondBitmap, reloadedSecond.Bitmap);
        Assert.Equal(1, firstBitmap.DisposeCount);
    }

    [Fact]
    public async Task Byte_limit_evicts_a_leased_entry_but_defers_disposal_until_its_final_release() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer, maxBytes: 16);
        var request = CreateRequest("first");
        using var first = await service.AcquireAsync(request, TestContext.Current.CancellationToken);
        using var otherFirst = await service.AcquireAsync(request, TestContext.Current.CancellationToken);
        var evictedBitmap = Assert.IsType<TrackingBitmap>(first.Bitmap);
        using var second = await service.AcquireAsync(CreateRequest("second"), TestContext.Current.CancellationToken);

        Assert.Equal(1, service.CachedEntryCount);
        Assert.Equal(16, service.CachedBytes);
        Assert.Equal(0, evictedBitmap.DisposeCount);
        AssertReadable(first.Bitmap);
        first.Dispose();
        Assert.Equal(0, evictedBitmap.DisposeCount);
        AssertReadable(otherFirst.Bitmap);
        otherFirst.Dispose();

        Assert.Equal(1, evictedBitmap.DisposeCount);
        AssertReadable(second.Bitmap);
    }

    [Fact]
    public async Task An_oversized_bitmap_is_returned_as_a_lease_without_exceeding_cache_limits() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer, maxBytes: 4);
        using var lease = await service.AcquireAsync(CreateRequest("oversized"), TestContext.Current.CancellationToken);
        var bitmap = Assert.IsType<TrackingBitmap>(lease.Bitmap);

        Assert.Equal(0, service.CachedEntryCount);
        Assert.Equal(0, service.CachedBytes);
        Assert.Equal(0, bitmap.DisposeCount);
        AssertReadable(lease.Bitmap);
        lease.Dispose();

        Assert.Equal(1, bitmap.DisposeCount);
    }

    [Fact]
    public async Task Dispose_does_not_wait_for_native_rendering_cancels_the_queue_and_releases_the_late_result() {
        using var blockedRender = new BlockedRender();
        var renderer = new FakeRenderer { BeforeRender = blockedRender.BeforeRender };
        using var service = CreateService(renderer);
        var request = CreateRequest("rendering");
        var rendering = service.AcquireAsync(request, TestContext.Current.CancellationToken);
        await blockedRender.WaitUntilStartedAsync();
        var queued = service.AcquireAsync(CreateRequest("queued"), TestContext.Current.CancellationToken);

        service.Dispose();

        Assert.False(rendering.IsCompleted);
        Assert.Equal(0, service.CachedEntryCount);
        Assert.Equal(0, service.CachedBytes);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        blockedRender.Release();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rendering);
        Assert.Equal(1, renderer.CallCount);
        Assert.Equal(1, Assert.Single(renderer.Produced).DisposeCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => service.AcquireAsync(request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Concurrent_disposal_of_one_lease_releases_its_bitmap_exactly_once() {
        var renderer = new FakeRenderer();
        using var service = CreateService(renderer, maxBytes: 4);
        using var lease = await service.AcquireAsync(CreateRequest("uncached"), TestContext.Current.CancellationToken);
        var bitmap = Assert.IsType<TrackingBitmap>(lease.Bitmap);

        await Task.WhenAll(Enumerable.Range(0, 12)
            .Select(_ => Task.Run(lease.Dispose, TestContext.Current.CancellationToken)));

        Assert.Equal(1, bitmap.DisposeCount);
        Assert.Throws<ObjectDisposedException>(() => lease.Bitmap);
    }

    private static TemplateThumbnailService CreateService(
        ITemplateThumbnailRenderer renderer,
        long maxBytes = 32L * 1024L * 1024L,
        int maxEntries = 128) => new(renderer, new TemplateThumbnailSettings {
            MaxBytes = maxBytes,
            MaxEntries = maxEntries,
        });

    private static TemplateThumbnailRequest CreateRequest(string key) {
        var template = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .Load(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(template, new RuntimeTemplateOverrides());
        return new TemplateThumbnailRequest(key, effective, 384);
    }

    private static void AssertReadable(Bitmap bitmap) {
        using var framebuffer = Assert.IsType<TrackingBitmap>(bitmap).Lock();
        Assert.Equal(new PixelSize(2, 2), framebuffer.Size);
        Assert.NotEqual(IntPtr.Zero, framebuffer.Address);
    }

    private sealed class FakeRenderer : ITemplateThumbnailRenderer {
        private int _callCount;
        private int _concurrentCount;
        private int _maximumConcurrency;

        public Action<int>? BeforeRender { get; init; }
        public ConcurrentQueue<TrackingBitmap> Produced { get; } = new();
        public int CallCount => Volatile.Read(ref _callCount);
        public int MaximumConcurrency => Volatile.Read(ref _maximumConcurrency);

        public Bitmap Render(TemplateThumbnailRequest request) {
            var call = Interlocked.Increment(ref _callCount);
            var concurrent = Interlocked.Increment(ref _concurrentCount);
            var previousMaximum = Volatile.Read(ref _maximumConcurrency);
            while (concurrent > previousMaximum) {
                var observed = Interlocked.CompareExchange(ref _maximumConcurrency, concurrent, previousMaximum);
                if (observed == previousMaximum) {
                    break;
                }
                previousMaximum = observed;
            }
            try {
                BeforeRender?.Invoke(call);
                var bitmap = new TrackingBitmap();
                Produced.Enqueue(bitmap);
                return bitmap;
            }
            finally {
                Interlocked.Decrement(ref _concurrentCount);
            }
        }
    }

    private sealed class TrackingBitmap() : WriteableBitmap(
        new PixelSize(2, 2), new Vector(96d, 96d), PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul) {
        private int _disposeCount;

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public override void Dispose() {
            Interlocked.Increment(ref _disposeCount);
            base.Dispose();
        }
    }

    private sealed class BlockedRender : IDisposable {
        private readonly ManualResetEventSlim _release = new();
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationToken _testCancellation = TestContext.Current.CancellationToken;

        public void BeforeRender(int call) {
            if (call == 1) {
                _started.TrySetResult();
                if (!_release.Wait(TimeSpan.FromSeconds(10), _testCancellation)) {
                    throw new TimeoutException("The test did not release the simulated native renderer.");
                }
            }
        }

        public Task WaitUntilStartedAsync() =>
            _started.Task.WaitAsync(TimeSpan.FromSeconds(10), _testCancellation);

        public void Release() => _release.Set();

        public void Dispose() {
            // Release an outstanding worker even when an earlier assertion fails.
            // Do not dispose its wait handle while that worker may still use it.
            _release.Set();
        }
    }
}
