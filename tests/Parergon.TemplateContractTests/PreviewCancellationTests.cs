using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PreviewCancellationTests {
    [Theory]
    [InlineData("same")]
    [InlineData("identity")]
    [InlineData("version")]
    [InlineData("orientation")]
    [InlineData("level")]
    [InlineData("color")]
    public Task Completed_proxy_survives_template_cancellation_and_obeys_the_full_source_key(string change) =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new Fixture();
            using var creation = new BlockedProxyCreation(fixture.Renderer);
            using var scheduler = new PreviewRenderScheduler(fixture.Renderer, fixture.Diagnostics, creation.Create);
            var first = fixture.Request;
            var latest = change switch {
                "same" => first with { EffectiveTemplateRevision = first.EffectiveTemplateRevision + 1 },
                "identity" => first with { ImageIdentity = "different-source" },
                "version" => first with { ImageVersion = first.ImageVersion + 1 },
                "orientation" => first with {
                    MetadataRevision = first.MetadataRevision + 1,
                    SourceImage = first.SourceImage.WithMetadata(new ImageMetadata {
                        CameraMake = first.SourceImage.Metadata.CameraMake,
                        CameraModel = first.SourceImage.Metadata.CameraModel,
                        Iso = first.SourceImage.Metadata.Iso, Orientation = 6,
                    }),
                },
                "level" => first with { ProxyLevel = PreviewProxyLevel.LongEdge1536 },
                "color" => first with { ColorConfiguration = (NativePreviewColorConfiguration)2 },
                _ => throw new ArgumentOutOfRangeException(nameof(change)),
            };
            var commits = new List<PreviewRequestKey>();
            var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool Commit(PreviewRequestKey key, Avalonia.Media.Imaging.WriteableBitmap bitmap) {
                commits.Add(key);
                bitmap.Dispose();
                committed.TrySetResult();
                return true;
            }

            try {
                scheduler.Request(first, TimeSpan.Zero, Commit);
                await creation.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                scheduler.Request(latest, TimeSpan.Zero, Commit);
                creation.Release.Set();
                await committed.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await WaitForReportsAsync(fixture.Diagnostics, 2);

                Assert.Equal(latest.Key, Assert.Single(commits));
                Assert.Equal(latest.Key, scheduler.CommittedKey);
                Assert.Equal(change == "same" ? 1 : 2, creation.Calls);
                var old = Assert.Single(fixture.Diagnostics.RecentReports, report => report.Outcome == "canceled");
                Assert.DoesNotContain(old.Stages, stage => stage.Stage == "worker.composition"
                    || stage.Stage == "worker.native_render" || stage.Stage == "worker.bitmap_copy");
                var current = Assert.Single(fixture.Diagnostics.RecentReports, report => report.Outcome == "committed");
                Assert.Equal(change == "same", current.ProxyReused);
                Assert.Equal(change != "same", creation.FirstProxy!.IsDisposed);
                scheduler.Dispose();
                Assert.True(creation.FirstProxy.IsDisposed);
                Assert.True(creation.LastProxy!.IsDisposed);
            }
            finally {
                creation.Release.Set();
            }
        });

    [Fact]
    public Task Disposing_during_proxy_creation_releases_the_completed_proxy_without_rendering() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            using var fixture = new Fixture();
            using var creation = new BlockedProxyCreation(fixture.Renderer);
            using var scheduler = new PreviewRenderScheduler(fixture.Renderer, fixture.Diagnostics, creation.Create);
            var commits = 0;
            try {
                scheduler.Request(fixture.Request, TimeSpan.Zero, (_, bitmap) => {
                    commits++;
                    bitmap.Dispose();
                    return true;
                });
                await creation.Entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                scheduler.InvalidatePendingRequest();
                var disposal = Task.Run(scheduler.Dispose, TestContext.Current.CancellationToken);
                creation.Release.Set();
                await disposal.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await WaitForReportsAsync(fixture.Diagnostics, 1);

                Assert.Equal(0, commits);
                Assert.Equal(1, creation.Calls);
                Assert.True(creation.FirstProxy!.IsDisposed);
                Assert.Null(scheduler.CommittedKey);
                var report = Assert.Single(fixture.Diagnostics.RecentReports);
                Assert.Equal("canceled", report.Outcome);
                Assert.DoesNotContain(report.Stages, stage => stage.Stage == "worker.native_render");
            }
            finally {
                creation.Release.Set();
            }
        });

    [Fact]
    public void Cancellation_during_composition_does_not_enter_native_or_copy_a_bitmap() {
        using var cancellation = new CancellationTokenSource();
        using var fixture = new Fixture(cancellation.Cancel);
        using var proxy = fixture.Renderer.CreateProxy(fixture.Request.SourceImage, fixture.Request.ProxyLevel);
        var proxyImage = NativePreviewBitmapRenderer.CreateProxyImage(fixture.Request.SourceImage, proxy);
        using var operation = fixture.Diagnostics.Start("preview", "classic-camera")!;
        using (operation.Enter("worker")) {
            var exception = Assert.Throws<OperationCanceledException>(() => fixture.Renderer.Render(
                fixture.Request.EffectiveTemplate, proxyImage, proxy, cancellationToken: cancellation.Token));
            Assert.Equal(cancellation.Token, exception.CancellationToken);
        }
        operation.Complete("canceled");

        var report = Assert.Single(fixture.Diagnostics.RecentReports);
        Assert.Contains(report.Stages, stage => stage.Stage == "worker.composition");
        Assert.DoesNotContain(report.Stages, stage => stage.Stage == "worker.serialization"
            || stage.Stage == "worker.native_render" || stage.Stage == "worker.bitmap_copy");
        Assert.False(proxy.IsDisposed);
        using var completed = fixture.Renderer.Render(fixture.Request.EffectiveTemplate, proxyImage, proxy,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(completed.PixelSize.Width > 0);
    }

    [Fact]
    public Task Superseding_during_composition_skips_native_and_commits_only_the_latest_request() =>
        AvaloniaTestRuntime.RunAsync(async () => {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            using var fixture = new Fixture(() => {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(30))) {
                    throw new TimeoutException("The composition test barrier was not released.");
                }
            });
            using var scheduler = new PreviewRenderScheduler(fixture.Renderer, fixture.Diagnostics);
            var commits = new List<PreviewRequestKey>();
            var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool Commit(PreviewRequestKey key, Avalonia.Media.Imaging.WriteableBitmap bitmap) {
                commits.Add(key);
                bitmap.Dispose();
                committed.TrySetResult();
                return true;
            }
            try {
                scheduler.Request(fixture.Request, TimeSpan.Zero, Commit);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                var latest = fixture.Request with {
                    MetadataRevision = fixture.Request.MetadataRevision + 1,
                    SourceImage = fixture.Request.SourceImage.WithMetadata(new ImageMetadata {
                        CameraMake = fixture.Request.SourceImage.Metadata.CameraMake,
                        CameraModel = fixture.Request.SourceImage.Metadata.CameraModel,
                        Orientation = fixture.Request.SourceImage.Metadata.Orientation, Iso = 800,
                    }),
                };
                scheduler.Request(latest, TimeSpan.Zero, Commit);
                release.Set();
                await committed.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
                await WaitForReportsAsync(fixture.Diagnostics, 2);

                Assert.Equal(latest.Key, Assert.Single(commits));
                var old = Assert.Single(fixture.Diagnostics.RecentReports, report => report.Outcome == "canceled");
                Assert.Contains(old.Stages, stage => stage.Stage == "worker.composition");
                Assert.DoesNotContain(old.Stages, stage => stage.Stage == "worker.native_render"
                    || stage.Stage == "worker.bitmap_copy");
                Assert.True(Assert.Single(fixture.Diagnostics.RecentReports,
                    report => report.Outcome == "committed").ProxyReused);
            }
            finally {
                release.Set();
            }
        });

    private static async Task WaitForReportsAsync(PreviewPerformanceDiagnostics diagnostics, int count) {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (diagnostics.RecentReports.Count < count) {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class BlockedProxyCreation(NativePreviewBitmapRenderer renderer) : IDisposable {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new();
        public int Calls { get; private set; }
        public ManagedNativePreviewProxy? FirstProxy { get; private set; }
        public ManagedNativePreviewProxy? LastProxy { get; private set; }

        public ManagedNativePreviewProxy Create(LoadedImage image, PreviewProxyLevel level) {
            Calls++;
            var proxy = renderer.CreateProxy(image, level);
            LastProxy = proxy;
            if (Calls == 1) {
                FirstProxy = proxy;
                Entered.TrySetResult();
                if (!Release.Wait(TimeSpan.FromSeconds(30))) {
                    proxy.Dispose();
                    throw new TimeoutException("The proxy creation test barrier was not released.");
                }
            }
            return proxy;
        }

        public void Dispose() => Release.Dispose();
    }

    private sealed class FirstMeasurementAction(Action action) : ITextMeasurementService {
        private readonly NativeTextMeasurementService _inner = new();
        private Action? _action = action;

        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) {
            Interlocked.Exchange(ref _action, null)?.Invoke();
            return _inner.Measure(fontPath, text, fontSizePx, fontFaceIndex,
                syntheticItalic, syntheticBold, fontFallbacks);
        }
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;

        public Fixture(Action? firstMeasurement = null) {
            var registrations = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton(new ApplicationConfigurationService(null, null));
            if (firstMeasurement is not null) {
                registrations.AddSingleton<ITextMeasurementService>(new FirstMeasurementAction(firstMeasurement));
            }
            _services = registrations.BuildServiceProvider();
            Renderer = new NativePreviewBitmapRenderer(_services.GetRequiredService<NativeRenderRequestBuilder>(),
                _services.GetRequiredService<NativeRenderContractSerializer>(), useLayeredPreview: false);
            var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
            using var stream = File.OpenRead(sourcePath);
            var source = new LoadedImage(sourcePath, ImageFileFormat.Png,
                ImageDimensionReader.Read(stream, ImageFileFormat.Png), null, new ImageMetadata {
                    CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Z50_2", Iso = 100, Orientation = 1,
                });
            var template = _services.GetRequiredService<TemplateLoader>().Load(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
            Request = new PreviewRenderRequest(sourcePath, 1, 1, 1, source,
                _services.GetRequiredService<EffectiveTemplateBuilder>().Build(template),
                PreviewProxyLevel.LongEdge1024, NativePreviewColorConfiguration.SourceIccToSrgb);
        }

        public PreviewPerformanceDiagnostics Diagnostics { get; } = new(true);
        public NativePreviewBitmapRenderer Renderer { get; }
        public PreviewRenderRequest Request { get; }

        public void Dispose() {
            _services.Dispose();
            Diagnostics.Dispose();
        }
    }
}
