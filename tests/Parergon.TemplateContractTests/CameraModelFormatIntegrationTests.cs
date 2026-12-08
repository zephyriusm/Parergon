using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Images;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shared;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class CameraModelFormatIntegrationTests
{
    [Fact]
    public void Global_formatting_never_becomes_an_image_data_edit_value()
    {
        var metadata = new ImageMetadata
        {
            CameraMake  = "NIKON CORPORATION",
            CameraModel = "NIKON Z50_2",
            RawTags     = new Dictionary<string, string> { ["IFD0:Model"] = "NIKON Z50_2" }
        };
        using var services = Services();
        Assert.Equal("NIKON ℤ 50Ⅱ", Text(services, Source(metadata), V8PipelineTestFixtures.Snapshot()));
        Assert.Equal("NIKON Z50_2", Text(services, Source(metadata), V8PipelineTestFixtures.Snapshot(symbols: false)));
        Assert.Equal("Nikon Z50_2", ImageDataFormatter.FormatCameraDisplay(metadata));
        var draft = new ImageDataEditDraftViewModel(metadata);
        Assert.Equal("NIKON CORPORATION", draft.CameraMakeText);
        Assert.Equal("NIKON Z50_2", draft.CameraModelText);
        Assert.Equal("NIKON Z50_2", draft.CameraText);
        Assert.True(draft.TryCreateOverride(out var patch));
        Assert.False(patch.HasCamera);
        Assert.False(patch.HasCameraMake);
        Assert.False(patch.HasCameraModel);
        Assert.Equal("NIKON Z50_2", patch.ApplyTo(metadata).CameraModel);
        Assert.Equal("NIKON Z50_2", metadata.RawTags["IFD0:Model"]);
    }

    [Fact]
    public void Image_data_edits_keep_the_latest_complete_camera_model_in_preview_and_export()
    {
        using var services = Services();
        var       original = Source(new ImageMetadata { CameraMake = "NIKON CORPORATION", CameraModel = "NIKON Zf" });
        var       selected = original;
        var       merged = new ImageMetadataOverride();
        var       submissions = new List<ImageMetadataOverride>();
        var editor = new ImageDataViewModel(applyOverride: patch =>
        {
            submissions.Add(patch);
            merged   = merged.Merge(patch);
            selected = original.WithMetadata(merged.ApplyTo(original.Metadata));
        });
        var formatter = new ImageDataFormatter(new ImageColorProfileResolver());
        editor.SetImage(formatter.Format("source.png", selected), selected.Metadata);
        foreach (var change in new[]
                 {
                     ("NIKON Z 5_2C", "NIKON ℤ 5ⅡC"), ("NIKON Z50_2", "NIKON ℤ 50Ⅱ"), ("NIKON Z fc", "NIKON ℤ ƒc")
                 })
        {
            editor.BeginEditCommand.Execute(null);
            editor.Draft!.CameraText = change.Item1;
            editor.CompleteEditCommand.Execute(null);
            Assert.False(editor.IsEditing);
            Assert.True(submissions[^1].HasCameraModel || submissions[^1].HasCamera);
            Assert.Equal(change.Item1, selected.Metadata.CameraModel);
            Assert.Equal(change.Item1, merged.CameraModel);
            Assert.Equal(change.Item2, Text(services, selected, V8PipelineTestFixtures.Snapshot()));
            Assert.Equal(change.Item1, Text(services, selected, V8PipelineTestFixtures.Snapshot(symbols: false)));
            Assert.Equal("NIKON Zf", original.Metadata.CameraModel);
            editor.SetImage(formatter.Format("source.png", selected), selected.Metadata);
        }

        Assert.Equal(3, submissions.Count);
    }

    [Fact]
    public void Published_snapshot_roundtrip_preserves_camera_formatting_and_metadata_binding()
    {
        var serializer = new TemplateDocumentSerializer();
        var original   = V8PipelineTestFixtures.Snapshot();
        var restored   = serializer.DeserializeSnapshot(serializer.SerializeSnapshot(original));
        Assert.Equal(original.ContentHash, restored.ContentHash);
        Assert.True(restored.Definition.Formatting.CameraModelSymbols);
        var text = Assert.IsType<TextNode>(Assert
            .Single(Assert.IsType<ContainerNode>(restored.Definition.InfoBars[0].Root).Children).Node);
        Assert.Equal("camera.model", Assert.IsType<MetadataBinding>(Assert.Single(text.Content.Segments)).Field);
        using var services = Services();
        Assert.Equal("NIKON ℤ ƒc",
            Text(services, Source(new() { CameraMake = "NIKON", CameraModel = "NIKON Z fc" }), restored));
    }

    [Theory]
    [InlineData(null, "Z f: [Unknown]")]
    [InlineData("NIKON Z f", "Z f: [NIKON ℤ ƒ]")]
    public void Formatting_only_affects_the_metadata_value_and_preserves_affixes_literals_and_fallback(string? model,
        string expected)
    {
        var content = new DesignTextContent
        {
            Separator = "",
            Segments =
            [
                new LiteralSegment { Value = "Z f: " },
                new MetadataBinding
                {
                    Field     = "camera.model",
                    Prefix    = "[",
                    Suffix    = "]",
                    OnMissing = new FallbackTextPolicy { Text = "Unknown" }
                }
            ]
        };
        using var services = Services();
        Assert.Equal(expected,
            Text(services, Source(new() { CameraMake = "NIKON", CameraModel = model }),
                V8PipelineTestFixtures.Snapshot(content)));
        var blank = V8PipelineTestFixtures.Plan(services, Source(new()), V8PipelineTestFixtures.Snapshot());
        Assert.Empty(blank.Composition.InfoBarPlacements.SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>());
    }

    [Theory]
    [InlineData("NIKON Z 6_2", "NIKON ℤ 6Ⅱ")]
    [InlineData("NIKON Z fc", "NIKON ℤ ƒc")]
    [InlineData("NIKON Z50_2", "NIKON ℤ 50Ⅱ")]
    [InlineData("NIKON Z 5_2C", "NIKON ℤ 5ⅡC")]
    public void Preview_export_and_native_contract_roundtrip_share_the_same_formatted_model(string model,
        string expected)
    {
        var       measurement = new StubTextMeasurementService();
        using var services    = Services(measurement);
        var       source      = Source(new() { CameraMake = "NIKON CORPORATION", CameraModel = model });
        var       plan        = V8PipelineTestFixtures.Plan(services, source, V8PipelineTestFixtures.Snapshot());
        var export = services.GetRequiredService<ContainerNativeRenderer>()
            .CreateExportRequest(plan, source, new("output.png", NativeImageFormat.Png));
        var serializer = new NativeRenderContractSerializer();
        var restored   = serializer.Deserialize(serializer.SerializeUtf8(export));
        Assert.Equal(expected,
            Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>()).Text);
        Assert.Equal(expected,
            Assert.Single(restored.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>()).Text);
        Assert.Equal(serializer.SerializeCompositionUtf8(export.Composition),
            serializer.SerializeCompositionUtf8(plan.Composition));
        Assert.Contains(measurement.Calls, call => call.Text == expected);
        Assert.Equal(model, source.Metadata.CameraModel);
    }

    [Theory]
    [InlineData("font.montserrat.regular")]
    [InlineData("font.pingfang-sc.regular")]
    [InlineData("font.eb-garamond.regular")]
    public void Bundled_font_fallbacks_can_measure_all_stylized_camera_symbols(string fontId)
    {
        var registry = new FontRegistry();
        var font     = registry.ResolveRequired(fontId);
        var service  = new NativeTextMeasurementService();

        var diagnostics = service.MeasureWithFallbackDiagnostics(font.AbsolutePath, "NIKON ℤ 6Ⅱ ℤ ƒc", 32,
            font.FreeTypeFaceIndex, fontFallbacks: registry.ResolveGlyphFallbacks(font));
        var measurement = diagnostics.Measurement;
        var symbols     = registry.ResolveRequired("font.noto-sans-math.regular");

        Assert.True(measurement.InkBounds.HasInk);
        Assert.True(measurement.AdvanceWidthPx > 0);
        Assert.True(measurement.GlyphCount > 0);
        Assert.Contains(diagnostics.Fallbacks, fallback => fallback.Text.Contains('ℤ')
                                                           && fallback.FontPath == symbols.AbsolutePath &&
                                                           fallback.FontFaceIndex == symbols.FreeTypeFaceIndex);
    }

    [Theory]
    [InlineData("NIKON Z 6_2", "NIKON ℤ 6Ⅱ")]
    [InlineData("NIKON Z fc", "NIKON ℤ ƒc")]
    public void Stylized_models_render_through_the_native_rasterizer(string model, string expected)
    {
        AvaloniaTestRuntime.EnsureInitialized();
        using var services = Services();
        var source = services.GetRequiredService<ImageService>()
            .Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "nikon.png"));
        source = source.WithMetadata(new() { CameraMake = "NIKON CORPORATION", CameraModel = model, Orientation = 1 });
        var plan = V8PipelineTestFixtures.Plan(services, source, V8PipelineTestFixtures.Snapshot());
        Assert.Equal(expected,
            Assert.Single(plan.Composition.InfoBarPlacements.SelectMany(bar => bar.Items)
                .OfType<NativeTextInfoBarItem>()).Text);
        using var rendered = services.GetRequiredService<ContainerNativeRenderer>()
            .RenderPreview(plan, source, TestContext.Current.CancellationToken);
        Assert.Equal(plan.Layout.CanvasPixelSize.Width, rendered.PixelSize.Width);
        Assert.Equal(plan.Layout.CanvasPixelSize.Height, rendered.PixelSize.Height);
    }

    [Fact]
    public void Existing_snapshots_keep_their_formatting_when_global_preferences_change()
    {
        var       configuration = new ApplicationConfigurationService(null, null);
        using var services      = Services();
        var       snapshot      = V8PipelineTestFixtures.Snapshot(symbols: false);
        var       source        = Source(new() { CameraMake = "NIKON", CameraModel = "NIKON Z50_2" });
        configuration.SetCameraModelSymbols(true);
        Assert.Equal("NIKON Z50_2", Text(services, source, snapshot));
        Assert.Equal("NIKON ℤ 50Ⅱ", Text(services, source, V8PipelineTestFixtures.Snapshot(symbols: true)));
        configuration.SetCameraModelSymbols(false);
        Assert.Equal("NIKON Z50_2", Text(services, source, snapshot));
    }

    private static LoadedImage Source(ImageMetadata metadata) => new("source.png", ImageFileFormat.Png,
        new RasterImageSize(1000, 500), null, metadata);

    private static ServiceProvider Services(StubTextMeasurementService? measurement = null) => new ServiceCollection()
        .AddWatermarkApplication()
        .AddSingleton<ITextMeasurementService>(measurement ?? new StubTextMeasurementService()).BuildServiceProvider();

    private static string Text(IServiceProvider services, LoadedImage source, TemplateSnapshot snapshot) =>
        Assert.Single(V8PipelineTestFixtures.Plan(services, source, snapshot).Composition.InfoBarPlacements
            .SelectMany(bar => bar.Items).OfType<NativeTextInfoBarItem>()).Text;
}
