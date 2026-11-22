using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>A text may carry a caption that is drawn with it and belongs to it.</summary>
public sealed class TextLabelTests
{
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void A_label_is_written_only_when_present_and_survives_a_round_trip()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        Assert.DoesNotContain("\"label\"", _serializer.SerializeSnapshot(_serializer.CreateSnapshot(source)));

        var json = _serializer.SerializeSnapshot(
            _serializer.CreateSnapshot(WithTexts(source, Labelled("aperture", "F", TextLabelBox.Outline))));
        var restored = (TextNode)Root(_serializer.DeserializeSnapshot(json).Definition).Children[0].Node;
        Assert.Equal("F", restored.Label!.Text);
        Assert.Equal(TextLabelBox.Outline, restored.Label.Box);
        using var document = JsonDocument.Parse(json);
        var label = document.RootElement.GetProperty("definition").GetProperty("frame").GetProperty("bottom")
            .GetProperty("bar")
            .GetProperty("root").GetProperty("children")[0].GetProperty("node").GetProperty("label");
        Assert.Equal("outline", label.GetProperty("box").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("F\n")]
    public void A_label_needs_visible_text(string text)
    {
        var source     = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var definition = WithTexts(source, Labelled("aperture", text, TextLabelBox.None));
        Assert.Contains(new TemplateDocumentValidator().Validate(definition),
            error => error.Path.EndsWith(".label.text", StringComparison.Ordinal));
        Assert.Contains(
            new TemplateDocumentValidator().Validate(WithTexts(source, Labelled("aperture", "F", (TextLabelBox)9))),
            error => error.Path.EndsWith(".label.box", StringComparison.Ordinal));
    }

    [Fact]
    public void The_caption_is_drawn_before_the_value_smaller_upright_and_in_the_same_colour()
    {
        using var services = Services();
        var       source   = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var value = Labelled("aperture", "F", TextLabelBox.Outline) with
        {
            TextStyle = new TextStyle
            {
                FontSize   = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value  = 40 }),
                Foreground = StyleValue<ForegroundSpec>.Explicit(new SolidForeground { Color = "#FF336699" }),
            },
        };
        var plan    = Plan(services, WithTexts(source, value));
        var texts   = Texts(plan);
        var caption = texts.Single(item => item.Text == "F");
        var number  = texts.Single(item => item.Text == "VALUE");

        Assert.Equal(number.FontSizePx * 0.8, caption.FontSizePx, 6);
        Assert.Equal(number.Color, caption.Color);
        Assert.True(caption.Bounds.X + caption.Bounds.Width < number.Bounds.X);
        // One design object: selecting it covers the caption and the value together.
        var region =
            Assert.Single(
                GalleryPreviewObjectLocator.GetRegions(plan, new NodeCapabilityTarget { NodeId = "aperture" }));
        var scale = plan.OutputContext.PixelsPerDu;
        Assert.True(region.X * scale <= caption.Bounds.X + 0.5 &&
                    region.Right * scale >= number.Bounds.X + number.Bounds.Width - 0.5);
    }

    [Fact]
    public void A_label_disappears_with_a_value_that_is_hidden()
    {
        using var services = Services();
        var       source   = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var missing = Labelled("iso", "ISO", TextLabelBox.Outline) with
        {
            Content = new DesignTextContent { Segments = [new MetadataBinding { Field = "exposure.iso" }] },
        };
        var plan = Plan(services, WithTexts(source, missing, Labelled("aperture", "F", TextLabelBox.None)));
        Assert.Equal(["F", "VALUE"], Texts(plan).Select(item => item.Text).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Framed_labels_in_one_column_share_a_width_so_their_values_line_up()
    {
        using var services = Services();
        var       source   = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var       first    = Labelled("aperture", "F", TextLabelBox.Outline);
        var       second   = Labelled("sensitivity", "ISO 12800", TextLabelBox.Outline);

        var column = Texts(Plan(services, WithTexts(source, StackDirection.Vertical, first, second)));
        var values = column.Where(item => item.Text == "VALUE").ToArray();
        Assert.Equal(2, values.Length);
        Assert.Equal(values[0].Bounds.X, values[1].Bounds.X, 6);

        // Side by side there is no column to align, so each frame keeps its own width.
        var row       = Texts(Plan(services, WithTexts(source, StackDirection.Horizontal, first, second)));
        var captions  = row.Where(item => item.Text != "VALUE").OrderBy(item => item.Bounds.X).ToArray();
        var rowValues = row.Where(item => item.Text == "VALUE").OrderBy(item => item.Bounds.X).ToArray();
        Assert.True(rowValues[1].Bounds.X - captions[1].Bounds.X > rowValues[0].Bounds.X - captions[0].Bounds.X);
    }

    [Fact]
    public void A_labelled_text_is_one_gallery_object_with_the_ordinary_text_fields()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var rules = TemplateCapabilityCatalog.Derive(WithTexts(source, Labelled("aperture", "F", TextLabelBox.Outline)))
            .Rules;
        Assert.Equal(7, rules.Count(rule => rule.Target is NodeCapabilityTarget { NodeId: "aperture" }));
        Assert.All(rules, rule => Assert.IsType<NodeCapabilityTarget>(rule.Target));
    }

    private static TextNode Labelled(string id, string caption, TextLabelBox box) => new()
    {
        NodeId  = id,
        Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "VALUE" }] },
        Label   = new TextLabel { Text             = caption, Box = box },
    };

    private static ContainerNode Root(TemplateDefinition definition) => (ContainerNode)definition.InfoBars[0].Root;

    private static TemplateDefinition WithTexts(TemplateDefinition definition, params TextNode[] texts) =>
        WithTexts(definition, StackDirection.Horizontal, texts);

    private static TemplateDefinition WithTexts(TemplateDefinition definition, StackDirection direction,
        params TextNode[] texts)
    {
        var root = Root(definition);
        return definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with
                {
                    Root = root with
                    {
                        Layout = new StackLayout { Direction = direction, Gap = 10 },
                        Children = [.. texts.Select(text => new ChildSlot { Node = text })],
                    }
                }
            ]
        };
    }

    private static ServiceProvider Services() =>
        new ServiceCollection().AddWatermarkApplication().BuildServiceProvider();

    private ContainerNativePlan Plan(IServiceProvider services, TemplateDefinition definition)
    {
        var source = new LoadedImage("source.png", ImageFileFormat.Png, new RasterImageSize(6000, 4000), null,
            new ImageMetadata());
        return V8PipelineTestFixtures.Plan(services, source, _serializer.CreateSnapshot(definition));
    }

    private static NativeTextInfoBarItem[] Texts(ContainerNativePlan plan) =>
        plan.Composition.InfoBarPlacements.SelectMany(placement => placement.Items).OfType<NativeTextInfoBarItem>()
            .ToArray();
}
