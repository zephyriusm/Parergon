using System.Text;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BundledV8CatalogTests
{
    [Fact]
    public Task
        Every_builtin_and_its_saved_user_copy_apply_and_render_in_landscape_portrait_and_missing_metadata_contexts() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            var temporaryRoot = Directory.CreateTempSubdirectory("Parergon.V8Catalog-").FullName;
            using var services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton(new ApplicationConfigurationService(null, null))
                .AddSingleton(
                    new TemplateLibraryStoreOptions { DirectoryPath = Path.Combine(temporaryRoot, "library") })
                .BuildServiceProvider();
            var repository = services.GetRequiredService<ITemplateLibraryRepository>();
            var results    = await repository.LoadAllAsync(TestContext.Current.CancellationToken);
            Assert.All(results, result => Assert.True(result.IsSuccess, result.Path + ": " + result.Error));
            var documents = results.Select(result => result.Document!)
                .OrderBy(document => document.TemplateId, StringComparer.Ordinal).ToArray();
            Assert.Equal(7, documents.Length);
            Assert.Equal(7, documents.Select(document => document.TemplateId).Distinct(StringComparer.Ordinal).Count());
            Assert.Contains(documents, document => document.Category == TemplateCategory.Frame);
            Assert.Contains(documents, document => document.Category == TemplateCategory.Horizontal);
            Assert.Contains(documents, document => document.Category == TemplateCategory.Vertical);
            Assert.Contains(documents, document => document.Category == TemplateCategory.Overlay);
            Assert.Contains(documents, document => document.Category == TemplateCategory.Composite);
            var source = services.GetRequiredService<ImageService>().Open(Path.Combine(AppContext.BaseDirectory,
                "assets", "samples", "default.png"));
            var previews         = services.GetRequiredService<TemplatePreviewService>();
            var renderer         = services.GetRequiredService<ContainerNativeRenderer>();
            var serializer       = services.GetRequiredService<TemplateDocumentSerializer>();
            var native           = services.GetRequiredService<NativeRenderContractSerializer>();
            var instances        = services.GetRequiredService<GalleryInstanceService>();
            var thumbnailService = services.GetRequiredService<LibraryThumbnailService>();
            var artifacts     = Environment.GetEnvironmentVariable("PARERGON_V8_CATALOG_ARTIFACT_DIR");
            if (!string.IsNullOrWhiteSpace(artifacts))
            {
                Directory.CreateDirectory(artifacts);
            }

            var cards = new List<object>();
            var html = new StringBuilder(
                "<!doctype html><meta charset=\"utf-8\"><title>v8 built-in catalog</title><style>body{font:16px system-ui;background:#222;color:white}section{margin:24px 0}img{width:30%;vertical-align:top;margin-right:1%}h2{font-size:20px}</style><h1>v8 built-in catalog</h1>");
            foreach (var document in documents)
            {
                Assert.Empty(new TemplateDocumentValidator().Validate(document));
                var defaultForeground = Assert.IsType<AutoContrastForeground>(
                    document.CurrentRevision.Snapshot.Definition.RootTextStyle.Foreground?.Value);
                Assert.Equal(ContrastReference.PlacementBackground, defaultForeground.Reference);
                Assert.StartsWith("builtin.", document.TemplateId, StringComparison.Ordinal);
                Assert.False(document.TemplateId.EndsWith("-v8", StringComparison.Ordinal));
                using var card = thumbnailService.TryLoad(document);
                Assert.NotNull(card);
                var copy = await repository.CreateAsync(
                    TemplateEntryMetadata.FromDocument(document) with { Name = document.Name + " copy" },
                    document.CurrentRevision.Snapshot, TestContext.Current.CancellationToken);
                var published = await repository.LoadAsync(copy.TemplateId, TestContext.Current.CancellationToken);
                Assert.Equal(TemplateSourceKind.User, published.Source);
                Assert.Equal(document.Category, published.Category);
                Assert.Equal(document.PreviewSample, published.PreviewSample);
                Assert.Equal(document.CurrentRevision.Snapshot.ContentHash,
                    published.CurrentRevision.Snapshot.ContentHash);
                var builtinInstance = instances.Apply(document, "builtin-photo");
                var userInstance    = instances.Apply(published, "user-photo");
                Assert.Empty(builtinInstance.Overrides);
                Assert.Empty(userInstance.Overrides);
                Assert.NotEqual(builtinInstance.InstanceId, userInstance.InstanceId);
                Assert.Equal(serializer.SerializeSnapshot(builtinInstance.Snapshot),
                    serializer.SerializeSnapshot(userInstance.Snapshot));
                var key = document.TemplateId["builtin.".Length..].Replace('-', '_');
                html.Append("<section><h2>").Append(document.Name).Append(" — ").Append(document.Category)
                    .Append("</h2>");
                foreach (var scenario in new[] { "landscape", "portrait", "missing" })
                {
                    var image = source.WithMetadata(scenario == "missing"
                        ? new ImageMetadata { Orientation = 1 }
                        : Metadata(scenario == "portrait" ? 6 : 1));
                    var oriented = PreviewImageGeometry.GetOrientedPixelSize(image);
                    var output   = new ContainerOutputContext(oriented, oriented, 300);
                    var plan = previews.BuildPlan(builtinInstance.Snapshot, image, output,
                        TestContext.Current.CancellationToken);
                    if (scenario != "missing" && key is "card_frame" or "blur_frame")
                    {
                        var placements = plan.Composition.InfoBarPlacements.SelectMany(placement => placement.Items)
                            .ToArray();
                        var texts = placements.OfType<NativeTextInfoBarItem>().Select(text => text.Text).ToArray();
                        var logos = placements.OfType<NativeLogoInfoBarItem>().Select(logo => logo.Logo.AssetId).ToArray();
                        Assert.Contains("brand.sony.wordmark", logos);
                        if (key == "card_frame")
                        {
                            Assert.DoesNotContain(texts, text => text.Contains("ILCE", StringComparison.Ordinal));
                        }
                        else
                        {
                            Assert.Contains("ILCE-7M4", texts);
                        }
                    }

                    Assert.Equal(oriented.Width, plan.Composition.Layout.ImageBounds.Width);
                    Assert.Equal(oriented.Height, plan.Composition.Layout.ImageBounds.Height);
                    Assert.True(plan.Layout.CanvasPixelSize.Width > 0 && plan.Layout.CanvasPixelSize.Height > 0);
                    var userPlan = previews.BuildPlan(userInstance.Snapshot, image, output,
                        TestContext.Current.CancellationToken);
                    Assert.Equal(native.SerializeCompositionUtf8(plan.Composition),
                        native.SerializeCompositionUtf8(userPlan.Composition));
                    using var bitmap = renderer.RenderPreview(plan, image, 768, TestContext.Current.CancellationToken);
                    Assert.Equal(768, Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height));
                    if (!string.IsNullOrWhiteSpace(artifacts))
                    {
                        var file = key + "-" + scenario + ".png";
                        bitmap.Save(Path.Combine(artifacts, file), PngBitmapEncoderOptions.Default);
                        html.Append("<img alt=\"").Append(scenario).Append("\" src=\"").Append(file).Append("\">");
                        if (scenario == "landscape")
                        {
                            cards.Add(new
                            {
                                templateId = document.TemplateId,
                                key,
                                file,
                                width  = bitmap.PixelSize.Width,
                                height = bitmap.PixelSize.Height
                            });
                        }
                    }
                }

                html.Append("</section>");
            }

            Assert.Empty(thumbnailService.Warnings);
            if (!string.IsNullOrWhiteSpace(artifacts))
            {
                await File.WriteAllTextAsync(Path.Combine(artifacts, "index.html"), html.ToString(),
                    TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(Path.Combine(artifacts, "cards.json"),
                    JsonSerializer.Serialize(cards, new JsonSerializerOptions { WriteIndented = true }),
                    TestContext.Current.CancellationToken);
            }
        });

    private static ImageMetadata Metadata(int orientation) => new()
    {
        Orientation            = orientation,
        CameraMake             = "SONY",
        CameraModel            = "ILCE-7M4",
        LensModel              = "24-70mm F2.8 DG DN | Art 019",
        FocalLengthMillimeters = 70,
        Aperture               = 14,
        ShutterSpeedSeconds    = 0.004m,
        Iso                    = 100,
        DateTimeOriginal       = new DateTime(2025, 5, 4, 17, 13, 13),
        OffsetTimeOriginal     = "+08:00",
    };
}
