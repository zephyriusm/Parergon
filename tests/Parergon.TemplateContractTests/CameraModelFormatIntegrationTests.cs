using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Native;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class CameraModelFormatIntegrationTests {
    [Fact]
    public void Global_formatting_never_becomes_an_image_data_edit_value() {
        var metadata = new ImageMetadata {
            CameraMake = "NIKON CORPORATION",
            CameraModel = "NIKON Z50_2",
            RawTags = new Dictionary<string, string> { ["IFD0:Model"] = "NIKON Z50_2" },
        };
        var formatter = new MetadataFormatter();

        Assert.Equal("NIKON ℤ 50Ⅱ", formatter.Format(MetadataFieldNames.CameraModel,
            metadata, formattingOptions: new(true)));
        Assert.Equal("NIKON Z50_2", formatter.Format(MetadataFieldNames.CameraModel, metadata));
        Assert.Equal("NIKON Z50_2", formatter.Format(MetadataFieldNames.CameraModel,
            metadata, valueFormat: MetadataValueFormats.Stylized));
        Assert.Equal("Nikon Z50_2", ImageDataFormatter.FormatCameraDisplay(metadata));
        var draft = new ImageDataEditDraftViewModel(metadata);
        Assert.Equal("Nikon Z50_2", draft.CameraText);
        Assert.True(draft.TryCreateOverride(out var patch));
        Assert.False(patch.HasCamera);
        Assert.Equal("NIKON Z50_2", patch.ApplyTo(metadata).CameraModel);
        Assert.Equal("NIKON Z50_2", metadata.RawTags["IFD0:Model"]);
    }

    [Fact]
    public void Image_data_edits_keep_the_latest_complete_camera_model_in_classic_preview_and_export() {
        var original = new LoadedImage("source.png", ImageFileFormat.Png, new RasterImageSize(1000, 500), null,
            new ImageMetadata {
                CameraMake = "NIKON CORPORATION",
                CameraModel = "NIKON Zf",
                RawTags = new Dictionary<string, string> { ["IFD0:Model"] = "NIKON Zf" },
            });
        var selected = original;
        var merged = new ImageMetadataOverride();
        var submissions = new List<ImageMetadataOverride>();
        var formatter = new ImageDataFormatter(new ImageColorProfileResolver());
        var editor = new ImageDataViewModel(applyOverride: patch => {
            submissions.Add(patch);
            merged = merged.Merge(patch);
            selected = original.WithMetadata(merged.ApplyTo(original.Metadata));
        });
        editor.SetImage(formatter.Format("source.png", selected), selected.Metadata);
        var configuration = new ApplicationConfigurationService(null, null);
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(new MetadataTextResolver(), fonts, logos,
                new LogoBrandResolver(logos), new InfoBarGridResolver(), new StubTextMeasurementService()),
            new TemplateGeometryResolver(), new VisualScaleResolver(), configuration);
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(LoadCameraTemplate());
        var changes = new[] {
            (Input: "NIKON Z 5_2C", Styled: "NIKON ℤ 5ⅡC", Editable: "Nikon Z 5_2C"),
            (Input: "NIKON Z50_2", Styled: "NIKON ℤ 50Ⅱ", Editable: "Nikon Z50_2"),
            (Input: "NIKON Z fc", Styled: "NIKON ℤ ƒc", Editable: "Nikon Z fc"),
            (Input: "NIKON Z50_2", Styled: "NIKON ℤ 50Ⅱ", Editable: "Nikon Z50_2"),
        };

        for (var index = 0; index < changes.Length; index++) {
            var change = changes[index];
            editor.BeginEditCommand.Execute(null);
            Assert.True(editor.IsEditing);
            editor.Draft!.CameraText = change.Input;
            editor.CompleteEditCommand.Execute(null);

            Assert.False(editor.IsEditing);
            Assert.Equal(index + 1, submissions.Count);
            Assert.True(submissions[^1].HasCamera);
            Assert.Equal("NIKON CORPORATION", selected.Metadata.CameraMake);
            Assert.Equal(change.Input, selected.Metadata.CameraModel);
            Assert.Equal(change.Input, merged.CameraModel);
            foreach (var enabled in new[] { true, false }) {
                configuration.SetCameraModelSymbols(enabled);
                var expected = enabled ? change.Styled : change.Input;
                var preview = builder.CreatePreviewCompositionWithDiagnostics(effective, selected).Composition;
                var export = builder.Create(effective, selected,
                    new NativeOutputImage("output.png", NativeImageFormat.Png));

                Assert.Equal(expected, GetCameraText(preview).Text);
                Assert.Equal(expected, GetCameraText(export.Composition).Text);
            }

            editor.SetImage(formatter.Format("source.png", selected), selected.Metadata);
            editor.BeginEditCommand.Execute(null);
            Assert.Equal(change.Editable, editor.Draft!.CameraText);
            editor.CompleteEditCommand.Execute(null);
            Assert.Equal(index + 1, submissions.Count);
            Assert.Equal(change.Input, selected.Metadata.CameraModel);
            Assert.Equal("NIKON Zf", original.Metadata.CameraModel);
            Assert.Equal("NIKON Zf", original.Metadata.RawTags["IFD0:Model"]);
            Assert.Equal("NIKON Zf", selected.Metadata.RawTags["IFD0:Model"]);
        }
    }

    [Fact]
    public void Template_roundtrip_reselection_and_both_content_editors_preserve_stylized_format() {
        var serializer = new TemplateJsonSerializer();
        var template = LoadCameraTemplate(legacyStyle: true);
        Assert.Empty(new WatermarkTemplateValidator().Validate(template));
        var restored = serializer.Deserialize(serializer.Serialize(template));
        var content = GetCameraContent(restored);
        var original = Assert.IsType<MetadataField>(Assert.Single(content.Segments));
        Assert.Equal(MetadataValueFormats.Stylized, original.ValueFormat);

        var merged = TextContentOverrideMerger.Merge(content, new TextContent {
            Segments = [new MetadataField { Source = MetadataFieldNames.CameraModel }],
        });
        var selected = Assert.IsType<MetadataField>(Assert.Single(merged.Segments));
        Assert.Equal(MetadataValueFormats.Stylized, selected.ValueFormat);
        Assert.Equal("NIKON ℤ ƒc", new MetadataTextResolver(new MetadataFormatter(), new(true)).Resolve(merged,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "NIKON Z fc" },
            restored.MetadataDefaults).Text);

        using var token = new ContentTokenEditorViewModel(selected, static _ => { },
            static (_, _) => { }, static () => { });
        using var draft = new ContentDraftTokenViewModel(selected, static _ => { },
            static (_, _) => { }, static () => { });
        Assert.Equal(MetadataValueFormats.Stylized, Assert.IsType<MetadataField>(token.BuildSegment()).ValueFormat);
        Assert.Equal(MetadataValueFormats.Stylized, Assert.IsType<MetadataField>(draft.BuildSegment()).ValueFormat);
        Assert.Equal(MetadataValueFormats.Stylized,
            Assert.IsType<MetadataField>(Assert.Single(TextContentUtilities.Clone(merged).Segments)).ValueFormat);
    }

    [Theory]
    [InlineData(null, "Z f: [Unknown]")]
    [InlineData("NIKON Z f", "Z f: [NIKON ℤ ƒ]")]
    public void Formatting_only_affects_the_metadata_value_and_preserves_affixes_literals_and_fallback(
        string? model, string expected) {
        var content = new TextContent {
            Separator = string.Empty,
            Segments = [
                new LiteralText { Value = "Z f: " },
                new MetadataField {
                    Source = MetadataFieldNames.CameraModel,
                    ValueFormat = MetadataValueFormats.Stylized,
                    Prefix = "[",
                    Suffix = "]",
                    OnMissing = MissingMetadataBehavior.Fallback,
                    Fallback = "Unknown",
                },
            ],
        };

        Assert.Equal(expected, new MetadataTextResolver(new MetadataFormatter(), new(true)).Resolve(content,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = model }, new MetadataDefaults()).Text);
        Assert.Empty(new MetadataTextResolver().Resolve(new TextContent {
            Segments = [new MetadataField {
                Source = MetadataFieldNames.CameraModel, ValueFormat = MetadataValueFormats.Stylized,
            }],
        }, new ImageMetadata(), new MetadataDefaults()).Text);
    }

    [Theory]
    [InlineData("NIKON Z 6_2", "NIKON ℤ 6Ⅱ")]
    [InlineData("NIKON Z fc", "NIKON ℤ ƒc")]
    [InlineData("NIKON Z50_2", "NIKON ℤ 50Ⅱ")]
    [InlineData("NIKON Z 5_2C", "NIKON ℤ 5ⅡC")]
    public void Preview_export_and_native_contract_roundtrip_share_the_same_formatted_model(
        string model, string expected) {
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var measurement = new StubTextMeasurementService();
        var builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(new MetadataTextResolver(), fonts, logos,
                new LogoBrandResolver(logos), new InfoBarGridResolver(), measurement),
            new TemplateGeometryResolver(), new VisualScaleResolver());
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(LoadCameraTemplate());
        var source = new LoadedImage("source.png", ImageFileFormat.Png, new RasterImageSize(1000, 500), null,
            new ImageMetadata { CameraMake = "NIKON CORPORATION", CameraModel = model });

        var export = builder.Create(effective, source, new NativeOutputImage("output.png", NativeImageFormat.Png), new(true));
        var preview = builder.CreatePreviewCompositionWithDiagnostics(effective, source, new(true)).Composition;
        var serializer = new NativeRenderContractSerializer();
        var restored = serializer.Deserialize(serializer.SerializeUtf8(export));

        Assert.Equal(expected, GetCameraText(export.Composition).Text);
        Assert.Equal(expected, GetCameraText(preview).Text);
        Assert.Equal(expected, GetCameraText(restored.Composition).Text);
        Assert.Equal(serializer.SerializeCompositionUtf8(export.Composition), serializer.SerializeCompositionUtf8(preview));
        Assert.Contains(measurement.Calls, call => call.Text == expected);
        Assert.Equal(model, source.Metadata.CameraModel);
    }

    [Theory]
    [InlineData("font.montserrat.regular")]
    [InlineData("font.pingfang-sc.regular")]
    [InlineData("font.eb-garamond.regular")]
    public void Bundled_font_fallbacks_can_measure_all_stylized_camera_symbols(string fontId) {
        var registry = new FontRegistry();
        var font = registry.ResolveRequired(fontId);
        var service = new NativeTextMeasurementService();

        var diagnostics = service.MeasureWithFallbackDiagnostics(font.AbsolutePath, "NIKON ℤ 6Ⅱ ℤ ƒc", 32,
            font.FreeTypeFaceIndex, fontFallbacks: registry.ResolveGlyphFallbacks(font));
        var measurement = diagnostics.Measurement;
        var symbols = registry.ResolveRequired("font.noto-sans-math.regular");

        Assert.True(measurement.InkBounds.HasInk);
        Assert.True(measurement.AdvanceWidthPx > 0);
        Assert.True(measurement.GlyphCount > 0);
        Assert.Contains(diagnostics.Fallbacks, fallback => fallback.Text.Contains('ℤ')
            && fallback.FontPath == symbols.AbsolutePath && fallback.FontFaceIndex == symbols.FreeTypeFaceIndex);
    }

    [Theory]
    [InlineData("NIKON Z 6_2", "NIKON ℤ 6Ⅱ")]
    [InlineData("NIKON Z fc", "NIKON ℤ ƒc")]
    [InlineData("NIKON Z50_2", "NIKON ℤ 50Ⅱ")]
    [InlineData("NIKON Z 5_2C", "NIKON ℤ 5ⅡC")]
    public void Stylized_models_render_through_the_native_rasterizer(string model, string expected) {
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(new MetadataTextResolver(), fonts, logos,
                new LogoBrandResolver(logos), new InfoBarGridResolver(), new NativeTextMeasurementService()),
            new TemplateGeometryResolver(), new VisualScaleResolver());
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(LoadCameraTemplate());
        var source = TemplateThumbnailSample.Image.WithMetadata(new ImageMetadata {
            CameraMake = "NIKON CORPORATION", CameraModel = model,
        });
        var composition = builder.CreatePreviewCompositionWithDiagnostics(effective, source, new(true)).Composition;
        Assert.Equal(expected, GetCameraText(composition).Text);
        var json = new NativeRenderContractSerializer().SerializeCompositionUtf8(composition);

        TemplateThumbnailSample.WithPinnedPixels((pixels, size) => {
            var jsonPin = GCHandle.Alloc(json, GCHandleType.Pinned);
            try {
                var request = new NativePreviewRenderRequestRaw {
                    Width = TemplateThumbnailSample.Width,
                    Height = TemplateThumbnailSample.Height,
                    PixelFormat = NativePreviewInputPixelFormat.Rgb8,
                    SourceImageFormat = NativePreviewSourceImageFormat.Png,
                    RowStride = TemplateThumbnailSample.Width * 3,
                    Data = pixels,
                    DataSize = size,
                    CompositionJsonUtf8 = jsonPin.AddrOfPinnedObject(),
                    CompositionJsonSize = checked((ulong)json.Length),
                };
                using var frame = ManagedNativePreviewFrameFactory.CreatePreviewFrame(in request);
                Assert.Equal((uint)composition.Layout.CanvasSize.Width, frame.Width);
                Assert.Equal((uint)composition.Layout.CanvasSize.Height, frame.Height);
                Assert.NotEqual(IntPtr.Zero, frame.Data);
                return true;
            } finally {
                jsonPin.Free();
            }
        });
    }

    [Fact]
    public void Global_switch_updates_rendering_and_thumbnail_keys_while_existing_snapshots_stay_fixed() {
        var configuration = new ApplicationConfigurationService(null, null);
        var fonts = new FontRegistry();
        var logos = new LogoRegistry();
        var builder = new NativeRenderRequestBuilder(
            new InfoBarPlanBuilder(new MetadataTextResolver(), fonts, logos,
                new LogoBrandResolver(logos), new InfoBarGridResolver(), new StubTextMeasurementService()),
            new TemplateGeometryResolver(), new VisualScaleResolver(), configuration);
        var effectiveBuilder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var preset = new TemplateLoader(new TemplateJsonSerializer(configuration), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var factory = new TemplateThumbnailRequestFactory(new UserTemplateSerializer(), effectiveBuilder,
            new TemplateThumbnailSettings(), configuration);
        var effective = effectiveBuilder.Build(preset.Template);
        var source = new LoadedImage("source.png", ImageFileFormat.Png, new RasterImageSize(1000, 500), null,
            new ImageMetadata { CameraMake = "NIKON", CameraModel = "NIKON Z50_2" });
        var originalOptions = builder.CaptureFormattingOptions();
        var originalThumbnail = factory.CreateForPreset(preset);

        configuration.SetCameraModelSymbols(true);

        Assert.Equal("NIKON ℤ 50Ⅱ", GetCameraText(builder.CreatePreviewCompositionWithDiagnostics(effective, source).Composition).Text);
        Assert.Equal("NIKON Z50_2", GetCameraText(builder.CreatePreviewCompositionWithDiagnostics(effective, source, originalOptions).Composition).Text);
        var formattedThumbnail = factory.CreateForPreset(preset);
        Assert.NotEqual(originalThumbnail.Key, formattedThumbnail.Key);
        Assert.True(formattedThumbnail.FormattingOptions.CameraModelSymbols);
        Assert.False(originalThumbnail.FormattingOptions.CameraModelSymbols);

        configuration.SetCameraModelSymbols(false);

        Assert.Equal(originalThumbnail.Key, factory.CreateForPreset(preset).Key);
        Assert.Equal("NIKON Z50_2", GetCameraText(builder.CreatePreviewCompositionWithDiagnostics(effective, source).Composition).Text);
    }

    private static WatermarkTemplate LoadCameraTemplate(bool legacyStyle = false) {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json")))!;
        var camera = root["infoBars"]![0]!["items"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == "camera-model")!;
        if (legacyStyle) {
            camera["content"]!["segments"]![0]!["valueFormat"] = MetadataValueFormats.Stylized;
        }
        return new TemplateJsonSerializer().Deserialize(root.ToJsonString());
    }

    private static TextContent GetCameraContent(WatermarkTemplate template) {
        return Assert.Single(template.InfoBars).Items.OfType<TextInfoBarItem>()
            .Single(item => item.Id == "camera-model").Content;
    }

    private static NativeTextInfoBarItem GetCameraText(NativeCompositionPlan composition) {
        return Assert.Single(composition.InfoBarPlacements).Items.OfType<NativeTextInfoBarItem>()
            .Single(item => item.Id == "camera-model");
    }
}
