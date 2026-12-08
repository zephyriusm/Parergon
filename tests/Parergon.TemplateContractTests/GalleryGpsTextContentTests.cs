using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryGpsTextContentTests
{
    [Theory]
    [InlineData(31.2304, 121.4737, "31.2304° N, 121.4737° E")]
    [InlineData(-33.8688, -151.2093, "33.8688° S, 151.2093° W")]
    [InlineData(0d, 0d, "0.0000° N, 0.0000° E")]
    public void One_gps_chip_formats_both_coordinates_with_hemispheres_and_four_decimal_places(
        double latitude, double longitude, string expected)
    {
        var editor =
            Editor(new DesignTextContent { Separator = " | ", Segments = [new LiteralSegment { Value = "Location" }] });
        editor.ToggleChipField(GalleryTextFieldCatalog.GpsCoordinates);

        Assert.Equal(2, editor.TextChips.Count);
        var gps = editor.TextChips[1];
        Assert.Equal(GalleryTextFieldCatalog.GpsCoordinates, gps.Field);
        Assert.False(gps.IsLiteral);
        Assert.True(editor.ChipFieldOptions.Single(option => option.Field == GalleryTextFieldCatalog.GpsCoordinates)
            .IsChecked);
        var binding = Assert.IsType<MetadataBinding>(Capture(editor).Segments[1]);
        Assert.Equal(MetadataFieldNames.GpsLatitude, binding.Field);
        Assert.IsType<GpsCoordinatesFormatter>(binding.Formatter);
        var metadata = new ImageMetadata { GpsLatitude = latitude, GpsLongitude = longitude };
        Assert.Equal("Location | " + expected, Evaluate(Capture(editor), metadata));
        Assert.Equal(expected, GalleryMetadataPreview.Format(metadata, GalleryTextFieldCatalog.GpsCoordinates));
        Assert.Equal("GPS coordinates", GalleryCardNames.Fields(new DesignTextContent { Segments = [binding] },
            new LocalizationService("en-US", preferencePath: null)));
    }

    [Theory]
    [InlineData(null, 121.4737)]
    [InlineData(31.2304, null)]
    [InlineData(null, null)]
    public void A_missing_coordinate_omits_the_whole_gps_segment_without_leaving_a_separator(double? latitude,
        double? longitude)
    {
        var content = new DesignTextContent
        {
            Separator = " | ",
            Segments =
            [
                new LiteralSegment { Value = "Location" },
                new MetadataBinding
                {
                    Field = MetadataFieldNames.GpsLatitude, Formatter = new GpsCoordinatesFormatter()
                },
            ]
        };
        var metadata = new ImageMetadata { GpsLatitude = latitude, GpsLongitude = longitude };

        Assert.Equal("Location", Evaluate(content, metadata));
        var binding = (MetadataBinding)content.Segments[1];
        var fallback = content with
        {
            Segments = content.Segments.SetItem(1,
                binding with { OnMissing = new FallbackTextPolicy { Text = "Unknown location" } })
        };
        Assert.Equal("Location | Unknown location", Evaluate(fallback, metadata));
        var hidden = content with
        {
            Segments = content.Segments.SetItem(1, binding with { OnMissing = new HideNodePolicy() })
        };
        Assert.Empty(Evaluation(hidden, metadata).Document.Leaves);
    }

    [Fact]
    public void Gps_stays_dynamic_across_photos_and_uses_the_template_separator_only_between_chips()
    {
        var editor = Editor(new DesignTextContent { Segments = [new LiteralSegment { Value = "Shot" }] });
        editor.ToggleChipField(MetadataFieldNames.CameraModel);
        editor.ToggleChipField(MetadataFieldNames.CaptureDateTimeOriginal);
        editor.ToggleChipField(GalleryTextFieldCatalog.GpsCoordinates);
        editor.SelectedTextSeparator = editor.TextSeparatorOptions.Single(option => option.Glyph == "|");

        static ImageMetadata Photo(double? latitude, double? longitude) => new()
        {
            CameraModel      = "Camera",
            DateTimeOriginal = new DateTime(2026, 11, 17, 12, 34, 56),
            GpsLatitude      = latitude,
            GpsLongitude     = longitude,
        };

        var content = Capture(editor);
        Assert.Equal("Shot | Camera | 2026-11-17 12:34:56 | 31.2304° N, 121.4737° E",
            Evaluate(content, Photo(31.2304, 121.4737)));
        Assert.Equal("Shot | Camera | 2026-11-17 12:34:56 | 33.8688° S, 151.2093° W",
            Evaluate(content, Photo(-33.8688, -151.2093)));
        Assert.Equal("Shot | Camera | 2026-11-17 12:34:56", Evaluate(content, Photo(31.2304, null)));
    }

    [Fact]
    public void Gps_reorders_removes_and_round_trips_through_buffers_and_template_json_as_one_chip()
    {
        var editor = Editor(new DesignTextContent { Segments = [new LiteralSegment { Value = "Shot" }] });
        editor.ToggleChipField(MetadataFieldNames.CameraModel);
        editor.ToggleChipField(GalleryTextFieldCatalog.GpsCoordinates);
        editor.SelectedTextSeparator = editor.TextSeparatorOptions.Single(option => option.Glyph == "|");
        editor.MoveChip(editor.TextChips[2], 0);
        var buffer = editor.CaptureInputBuffer();
        var content = Capture(editor);
        var metadata = new ImageMetadata { CameraModel = "Camera", GpsLatitude = 31.2304, GpsLongitude = 121.4737 };
        const string expected = "31.2304° N, 121.4737° E | Shot | Camera";
        Assert.Equal(expected, Evaluate(content, metadata));

        editor.ToggleChipField(GalleryTextFieldCatalog.GpsCoordinates);
        Assert.False(editor.ChipFieldOptions.Single(option => option.Field == GalleryTextFieldCatalog.GpsCoordinates)
            .IsChecked);
        Assert.Equal("Shot | Camera", Evaluate(Capture(editor), metadata));
        editor.RestoreInputBuffer(buffer);
        Assert.Equal([GalleryTextFieldCatalog.GpsCoordinates, null, MetadataFieldNames.CameraModel],
            editor.TextChips.Select(chip => chip.Field));
        Assert.Equal(expected, Evaluate(Capture(editor), metadata));

        var serializer = new TemplateDocumentSerializer();
        var reloadedDefinition =
            serializer.DeserializeDefinition(serializer.SerializeDefinition(WithContent(Capture(editor))));
        var root            = Assert.IsType<ContainerNode>(reloadedDefinition.InfoBars[0].Root);
        var reloadedContent = Assert.IsType<TextNode>(Assert.Single(root.Children).Node).Content;
        var reloaded        = Editor(reloadedContent);
        Assert.False(reloaded.IsDirty);
        Assert.Equal(3, reloaded.TextChips.Count);
        var gps = Assert.Single(reloaded.TextChips, chip => chip.Field == GalleryTextFieldCatalog.GpsCoordinates);
        Assert.True(reloaded.ChipFieldOptions.Single(option => option.Field == GalleryTextFieldCatalog.GpsCoordinates)
            .IsChecked);
        Assert.IsType<GpsCoordinatesFormatter>(Assert.IsType<MetadataBinding>(reloadedContent.Segments[0]).Formatter);
        Assert.All(reloadedContent.Segments.OfType<MetadataBinding>(),
            binding => Assert.True(MetadataFieldNames.IsSupported(binding.Field)));
        Assert.Equal(expected, Evaluate(Capture(reloaded), metadata));
        reloaded.RemoveChip(gps);
        Assert.Equal("Shot | Camera", Evaluate(Capture(reloaded), metadata));
        Assert.DoesNotContain(Capture(reloaded).Segments.OfType<MetadataBinding>(),
            binding => binding.Formatter is GpsCoordinatesFormatter);
    }

    private static GalleryFieldEditorViewModel Editor(DesignTextContent content)
    {
        var rule = new CapabilityRule
        {
            Target = new TemplateCapabilityTarget(), Property = "text.content", Mode = CapabilityMode.Editable
        };
        return new(new(rule.Target, rule), new GalleryValue<DesignTextContent>(content), _ => Task.CompletedTask,
            _ => Task.CompletedTask, new LocalizationService("en-US", preferencePath: null));
    }

    private static DesignTextContent Capture(GalleryFieldEditorViewModel editor) =>
        Assert.IsType<GalleryValue<DesignTextContent>>(editor.Capture().Value).Value;

    private static string Evaluate(DesignTextContent content, ImageMetadata metadata) =>
        Assert.IsType<ContainerTextPaint>(Assert.Single(Evaluation(content, metadata).Document.Leaves).Value).Text;

    private static TemplateEvaluationResult Evaluation(DesignTextContent content, ImageMetadata metadata)
    {
        var serializer = new TemplateDocumentSerializer();
        var evaluator = new TemplateDefinitionEvaluator(serializer, new FontRegistry(), new LogoRegistry(),
            new StubTextMeasurementService());
        var definition = WithContent(content);
        // The coordinate formatter is invariant even when other template values use a comma decimal separator.
        definition = definition with { Formatting = definition.Formatting with { Locale = "fr-FR" } };
        return evaluator.Evaluate(serializer.CreateSnapshot(definition), metadata,
            new ContainerOutputContext(new RasterImageSize(1000, 600), new RasterImageSize(1000, 600)));
    }

    private static TemplateDefinition WithContent(DesignTextContent content)
    {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var bar        = definition.InfoBars[0];
        var root       = (ContainerNode)bar.Root;
        return definition with
        {
            InfoBars = definition.InfoBars.SetItem(0,
                bar with
                {
                    Root = root with
                    {
                        Children =
                        [
                            root.Children[0] with
                            {
                                Node = ((TextNode)root.Children[0].Node) with { Content = content }
                            }
                        ]
                    },
                })
        };
    }
}
