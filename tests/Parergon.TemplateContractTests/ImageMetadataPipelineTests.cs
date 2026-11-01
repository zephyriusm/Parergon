using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Services;
using Parergon.App.Services.Exporting;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using SkiaSharp;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ImageMetadataPipelineTests {
    [Fact]
    public void Metadata_variant_preserves_image_resources_and_layout_without_mutating_the_source() {
        var metadata = new ImageMetadata { LensModel = "Source lens", Orientation = 6 };
        var profile = new EmbeddedIccProfile([1, 2, 3], "Display P3", "RGB ");
        var source = new LoadedImage("source.jpg", ImageFileFormat.Jpeg,
            new RasterImageSize(600, 400), profile, metadata) {
            LayoutReferenceSize = new RasterImageSize(6000, 4000),
        };
        var patch = new ImageMetadataOverride { HasLens = true, LensModel = "Session lens" };

        var variant = source.WithMetadata(patch.ApplyTo(metadata));

        Assert.NotSame(source, variant);
        Assert.Equal(source.SourcePath, variant.SourcePath);
        Assert.Equal(source.Format, variant.Format);
        Assert.Equal(source.PixelSize, variant.PixelSize);
        Assert.Equal(source.LayoutReferenceSize, variant.LayoutReferenceSize);
        Assert.Same(profile, variant.IccProfile);
        Assert.Equal(6, variant.Metadata.Orientation);
        Assert.Equal("Session lens", variant.Metadata.LensModel);
        Assert.Equal("Source lens", source.Metadata.LensModel);
        Assert.Same(metadata, source.Metadata);
    }

    [Fact]
    public void Preview_and_export_resolve_the_same_confirmed_metadata_text() {
        using var services = CreateServices();
        var source = services.GetRequiredService<ImageService>().Open(SourcePath);
        var patch = new ImageMetadataOverride {
            HasLens = true,
            LensModel = "Session lens",
            HasFocalLength = true,
            FocalLengthMillimeters = 135,
            HasAperture = true,
            Aperture = 4,
            HasShutter = true,
            ShutterSpeedSeconds = 0.002m,
            HasIso = true,
            Iso = 800,
            HasCaptured = true,
            DateTimeOriginal = new DateTime(2026, 5, 2, 19, 17, 17),
        };
        var effectiveSource = PreviewImageGeometry.CreateOrientedVariant(
            source.WithMetadata(patch.ApplyTo(source.Metadata)));
        var template = LoadTemplate(services);
        var builder = services.GetRequiredService<NativeRenderRequestBuilder>();

        var preview = builder.CreatePreviewCompositionWithDiagnostics(template, effectiveSource).Composition;
        var export = builder.Create(template, effectiveSource,
            new NativeOutputImage(Path.Combine(Path.GetTempPath(), "metadata-preview-export.png"), NativeImageFormat.Png));

        var previewText = Text(preview);
        Assert.Equal(previewText, Text(export.Composition));
        Assert.Contains("Session lens", previewText);
        Assert.Contains("135mm f/4.0 1/500s ISO800", previewText);
        Assert.Contains("2026-05-02 19:17", previewText);
        Assert.Null(source.Metadata.LensModel);
        Assert.Null(source.Metadata.FocalLengthMillimeters);
        Assert.Null(source.Metadata.DateTimeOriginal);
    }

    [Fact]
    public async Task Export_applies_only_job_metadata_overrides_without_changing_source_files_or_later_jobs() {
        using var services = CreateServices();
        var exporter = services.GetRequiredService<IImageExportService>();
        var sourceBytes = File.ReadAllBytes(SourcePath);
        var sourceWriteTime = File.GetLastWriteTimeUtc(SourcePath);
        var outputDirectory = Directory.CreateTempSubdirectory("ParergonMetadataExport-");
        var job = new ExportJob(Array.AsReadOnly([SourcePath]), LoadTemplate(services),
            outputDirectory.FullName, OutputFormatMode.Png, NativeRenderContract.DefaultJpegQuality);
        var patch = new ImageMetadataOverride { HasLens = true, LensModel = "Session lens" };
        var patchedJob = job with {
            MetadataOverrides = new ReadOnlyDictionary<string, ImageMetadataOverride>(
                new Dictionary<string, ImageMetadataOverride>(StringComparer.OrdinalIgnoreCase) {
                    [Path.GetFullPath(SourcePath)] = patch,
                }),
        };

        var before = await exporter.ExportAsync(job, null, CancellationToken.None);
        var edited = await exporter.ExportAsync(patchedJob, null, CancellationToken.None);
        var after = await exporter.ExportAsync(job, null, CancellationToken.None);

        Assert.Equal(1, before.Succeeded);
        Assert.Equal(1, edited.Succeeded);
        Assert.Equal(1, after.Succeeded);
        Assert.Empty(before.Failures);
        Assert.Empty(edited.Failures);
        Assert.Empty(after.Failures);
        var originalOutput = ReadPixels(Path.Combine(outputDirectory.FullName, "nikon_watermarked.png"));
        var editedOutput = ReadPixels(Path.Combine(outputDirectory.FullName, "nikon_watermarked_01.png"));
        var laterOutput = ReadPixels(Path.Combine(outputDirectory.FullName, "nikon_watermarked_02.png"));
        Assert.False(originalOutput.AsSpan().SequenceEqual(editedOutput));
        Assert.Equal(originalOutput, laterOutput);
        Assert.Equal(sourceBytes, File.ReadAllBytes(SourcePath));
        Assert.Equal(sourceWriteTime, File.GetLastWriteTimeUtc(SourcePath));
        Assert.Null(services.GetRequiredService<ImageService>().Open(SourcePath).Metadata.LensModel);
    }

    private static string SourcePath => Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png");

    private static SKColor[] ReadPixels(string path) {
        using var bitmap = SKBitmap.Decode(path);
        Assert.NotNull(bitmap);
        return bitmap.Pixels;
    }

    private static ServiceProvider CreateServices() {
        return new ServiceCollection().AddWatermarkApplication()
            .AddSingleton<IImageMetadataSource, SourceMetadata>()
            .BuildServiceProvider();
    }

    private static Parergon.App.Models.Templates.EffectiveTemplate LoadTemplate(ServiceProvider services) {
        var template = services.GetRequiredService<TemplateLoader>().Load(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        return services.GetRequiredService<EffectiveTemplateBuilder>().Build(template);
    }

    private static string[] Text(NativeCompositionPlan composition) {
        return composition.InfoBarPlacements.SelectMany(static bar => bar.Items)
            .OfType<NativeTextInfoBarItem>().Select(static item => item.Text).ToArray();
    }

    private sealed class SourceMetadata : IImageMetadataSource {
        public ImageMetadata Read(ImageMetadataReadRequest request) {
            return new ImageMetadata { CameraMake = "NIKON", CameraModel = "Nikon Z30", Orientation = 1 };
        }
    }
}
