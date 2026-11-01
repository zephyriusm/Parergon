using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Images;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class PreviewRenderSchedulerTests {
    [Fact]
    public void Text_metadata_and_template_edits_reuse_the_decoded_proxy_but_change_the_render_key() {
        using var fixture = new Fixture();
        var request = fixture.Request;
        var original = fixture.GetProxy(request);
        var metadataEdit = request with {
            MetadataRevision = request.MetadataRevision + 1,
            SourceImage = request.SourceImage.WithMetadata(new ImageMetadata {
                Iso = 800,
                LensModel = "Edited lens",
                Orientation = request.SourceImage.Metadata.Orientation,
            }),
        };

        Assert.NotEqual(request.Key, metadataEdit.Key);
        Assert.Same(original, fixture.GetProxy(metadataEdit));
        Assert.False(original.IsDisposed);

        var templateEdit = metadataEdit with {
            EffectiveTemplateRevision = request.EffectiveTemplateRevision + 1,
        };
        Assert.NotEqual(metadataEdit.Key, templateEdit.Key);
        Assert.Same(original, fixture.GetProxy(templateEdit));
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("version")]
    [InlineData("orientation")]
    [InlineData("level")]
    public void Changes_that_affect_source_pixels_replace_and_release_the_proxy(string change) {
        using var fixture = new Fixture();
        var request = fixture.Request;
        var original = fixture.GetProxy(request);
        var changed = change switch {
            "identity" => request with { ImageIdentity = "different-image" },
            "version" => request with { ImageVersion = request.ImageVersion + 1 },
            "orientation" => request with {
                SourceImage = request.SourceImage.WithMetadata(new ImageMetadata { Orientation = 6 }),
            },
            "level" => request with { ProxyLevel = PreviewProxyLevel.LongEdge1536 },
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        var replacement = fixture.GetProxy(changed);

        Assert.NotSame(original, replacement);
        Assert.True(original.IsDisposed);
        Assert.False(replacement.IsDisposed);
        Assert.Same(replacement, fixture.GetProxy(changed));
    }

    [Fact]
    public void A_failed_proxy_replacement_keeps_the_previous_decoded_source_alive() {
        using var fixture = new Fixture();
        var original = fixture.GetProxy(fixture.Request);
        var missingSource = new LoadedImage(
            Path.Combine(AppContext.BaseDirectory, "fixtures", $"missing-{Guid.NewGuid():N}.png"),
            ImageFileFormat.Png,
            fixture.Request.SourceImage.PixelSize,
            null,
            new ImageMetadata { Orientation = 1 });
        var changed = fixture.Request with {
            ImageVersion = fixture.Request.ImageVersion + 1,
            SourceImage = missingSource,
        };

        var exception = Assert.Throws<TargetInvocationException>(() => fixture.GetProxy(changed));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.False(original.IsDisposed);
        Assert.Same(original, fixture.GetProxy(fixture.Request));
    }

    private sealed class Fixture : IDisposable {
        private static readonly MethodInfo GetProxyMethod = typeof(PreviewRenderScheduler).GetMethod(
            "GetOrCreateProxy", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The preview proxy cache entry point was not found.");
        private readonly ServiceProvider _services;
        private readonly PreviewRenderScheduler _scheduler;

        public Fixture() {
            _services = new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();
            _scheduler = _services.GetRequiredService<PreviewRenderScheduler>();
            var sourcePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");
            using var stream = File.OpenRead(sourcePath);
            var source = new LoadedImage(sourcePath, ImageFileFormat.Png,
                ImageDimensionReader.Read(stream, ImageFileFormat.Png), null,
                new ImageMetadata { Orientation = 1, Iso = 100 });
            var template = _services.GetRequiredService<TemplateLoader>().Load(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
            Request = new PreviewRenderRequest(sourcePath, 1, 1, 1, source,
                _services.GetRequiredService<EffectiveTemplateBuilder>().Build(template),
                PreviewProxyLevel.LongEdge1024, NativePreviewColorConfiguration.SourceIccToSrgb);
        }

        public PreviewRenderRequest Request { get; }

        // Exercise real Native decoding and ownership without initializing a UI
        // or adding a production API solely for observing this private cache.
        public ManagedNativePreviewProxy GetProxy(PreviewRenderRequest request) =>
            Assert.IsType<ManagedNativePreviewProxy>(GetProxyMethod.Invoke(
                _scheduler, [request, CancellationToken.None]));

        public void Dispose() => _services.Dispose();
    }
}
