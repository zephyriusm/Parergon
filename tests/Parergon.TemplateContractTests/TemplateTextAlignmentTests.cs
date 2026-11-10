using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Icons;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateTextAlignmentTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private static TemplateDefinition Source => StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
    private static TemplateCapabilities Policy => new() { FormatVersion = 3, Rules = [] };

    [Fact]
    public void Older_v8_documents_omit_new_optional_declarations_and_keep_their_left_alignment() {
        var snapshot = _serializer.CreateSnapshot(Source, Policy);
        var json = _serializer.SerializeSnapshot(snapshot);
        var roundTrip = _serializer.DeserializeSnapshot(json);

        Assert.DoesNotContain("\"alignment\"", json);
        Assert.DoesNotContain("\"displayName\"", json);
        Assert.Equal(snapshot.ContentHash, roundTrip.ContentHash);
        Assert.Equal(TextAlignment.Left, Paint(roundTrip).Alignment);
    }

    [Theory]
    [InlineData(TextAlignment.Left, "left")]
    [InlineData(TextAlignment.Center, "center")]
    [InlineData(TextAlignment.Right, "right")]
    public void Explicit_alignment_round_trips_as_a_strict_style_and_reaches_evaluated_paint(TextAlignment alignment, string jsonValue) {
        var source = Source;
        source = source with { RootTextStyle = source.RootTextStyle with { Alignment = StyleValue<TextAlignment>.Explicit(alignment) } };
        var snapshot = _serializer.CreateSnapshot(source, Policy);
        var json = _serializer.SerializeSnapshot(snapshot);

        Assert.Contains("\"alignment\": \"" + jsonValue + "\"", json);
        Assert.Equal(alignment, Paint(_serializer.DeserializeSnapshot(json)).Alignment);
    }

    [Fact]
    public void Explicit_inherit_skips_shared_alignment_and_each_ancestor_cascades_independently() {
        var source = Source;
        var root = (ContainerNode)source.InfoBars[0].Root;
        var text = (TextNode)root.Children[0].Node;
        var shared = new SharedTextStyle { StyleId = "shared-right", Alignment = StyleValue<TextAlignment>.Explicit(TextAlignment.Right) };
        root = root with {
            TextStyle = new TextStyle { Alignment = StyleValue<TextAlignment>.Explicit(TextAlignment.Center) },
            Children = [root.Children[0] with { Node = text with {
                StyleId = shared.StyleId, TextStyle = new TextStyle { Alignment = StyleValue<TextAlignment>.Inherited() },
            } }],
        };
        source = WithRoot(source with { TextStyles = [shared] }, root);
        Assert.Equal(TextAlignment.Center, Paint(_serializer.CreateSnapshot(source, Policy)).Alignment);

        var child = (TextNode)root.Children[0].Node;
        root = root with { Children = [root.Children[0] with { Node = child with { TextStyle = null } }] };
        Assert.Equal(TextAlignment.Right, Paint(_serializer.CreateSnapshot(WithRoot(source, root), Policy)).Alignment);
    }

    [Fact]
    public void Invalid_enums_and_root_inherit_are_rejected_without_requiring_a_new_property_on_old_roots() {
        var source = Source;
        Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(source with {
            RootTextStyle = source.RootTextStyle with { Alignment = StyleValue<TextAlignment>.Inherited() },
        }, Policy));
        Assert.Throws<JsonException>(() => _serializer.CreateSnapshot(source with {
            RootTextStyle = source.RootTextStyle with { Alignment = StyleValue<TextAlignment>.Explicit((TextAlignment)99) },
        }, Policy));
    }

    [Fact]
    public void Gallery_alignment_obeys_allowed_values_inherit_and_reset_and_keeps_the_published_snapshot_isolated() {
        var document = StudioTestFixtures.Document();
        var source = document.CurrentRevision.Snapshot.Definition;
        source = source with { RootTextStyle = source.RootTextStyle with { Alignment = StyleValue<TextAlignment>.Explicit(TextAlignment.Center) } };
        var policy = Policy with { Rules = [new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = "camera-model" }, Property = "text.align", Mode = CapabilityMode.Editable,
            AllowedValues = [JsonSerializer.SerializeToElement("right"), JsonSerializer.SerializeToElement(new { mode = "inherit" })],
        }] };
        var snapshot = _serializer.CreateSnapshot(source, policy);
        document = document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
        var service = new GalleryInstanceService(_serializer);
        var instance = service.Apply(document, "photo");
        var target = Assert.Single(service.GetFields(instance)).Target;

        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, target, "text.align"));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance,
            [new(target, "text.align", new GalleryValue<TextAlignment>(TextAlignment.Left))]));
        service.Commit(instance, service.CaptureCandidate(instance,
            [new(target, "text.align", new GalleryValue<TextAlignment>(TextAlignment.Right))]));
        Assert.Equal(TextAlignment.Right, Paint(service.Materialize(instance).Snapshot).Alignment);
        Assert.Null(((ContainerNode)snapshot.Definition.InfoBars[0].Root).Children[0].Node.TextStyle?.Alignment);

        service.Commit(instance, service.CaptureCandidate(instance, [new(target, "text.align", new GalleryInheritValue())]));
        Assert.IsType<GalleryInheritValue>(service.GetDeclaredValue(instance, target, "text.align"));
        Assert.Equal(TextAlignment.Center, Paint(service.Materialize(instance).Snapshot).Alignment);
        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "text.align")]));
        Assert.Empty(instance.Overrides);
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, target, "text.align"));
        Assert.Equal(snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
    }

    [Fact]
    public void Studio_exposes_alignment_as_a_typed_optional_inheritable_enum() {
        var source = Source;
        var editor = new StudioPropertyEditorViewModel("Alignment", "Alignment", typeof(StyleValue<TextAlignment>), null,
            new StudioPropertyContext(source, []), () => { }, optional: true);
        editor.IsPresent = true;
        var alignment = Assert.Single(editor.Children);
        alignment.SelectedOption = Assert.Single(alignment.Options, option => option.Value == nameof(TextAlignment.Right));
        var value = Assert.IsType<StyleValue<TextAlignment>>(editor.BuildBufferedValue());
        Assert.Equal(TextAlignment.Right, value.Value);
        editor.IsInherited = true;
        Assert.True(Assert.IsType<StyleValue<TextAlignment>>(editor.BuildBufferedValue()).Inherit);
    }

    private ContainerTextPaint Paint(TemplateSnapshot snapshot) {
        var evaluator = new TemplateDefinitionEvaluator(_serializer, new FontRegistry(), new LogoRegistry(), new IconRegistry(), new Measurement());
        return Assert.IsType<ContainerTextPaint>(Assert.Single(evaluator.Evaluate(snapshot,
            new ImageMetadata { CameraModel = "Camera" }, new(new(1000, 600), new(1000, 600))).Document.Leaves).Value);
    }

    private static TemplateDefinition WithRoot(TemplateDefinition definition, ContainerNode root) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with { Root = root }),
    };

    private sealed class Measurement : ITextMeasurementService {
        public TextMeasurement Measure(string fontPath, string text, double fontSizePx, int fontFaceIndex = 0,
            bool syntheticItalic = false, bool syntheticBold = false, NativeFontFallbacks? fontFallbacks = null) =>
            new(fontSizePx * text.Length / 2, fontSizePx * .8, -fontSizePx * .2, fontSizePx, (uint)text.Length,
                new TextInkBounds(true, 0, -fontSizePx * .8, fontSizePx * text.Length / 2, fontSizePx * .2));
    }
}
