using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryV8InstanceTests
{
    private readonly TemplateDocumentSerializer _serializer = new();
    private          GalleryInstanceService     Service => new(_serializer);
    private const    string                     BarId  = "camera-info";
    private const    string                     NodeId = "camera-model";

    [Fact]
    public void Missing_local_style_and_explicit_inherit_are_distinct_and_reset_restores_missing()
    {
        var service  = Service;
        var instance = service.Apply(Document(), "photo");
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        service.Commit(instance,
            service.CaptureCandidate(instance, [new(Node(), "text.fontSize", new GalleryInheritValue())]));
        Assert.IsType<GalleryInheritValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        Assert.True(TextNode(service.Materialize(instance).Snapshot.Definition).TextStyle!.FontSize!.Inherit);
        Assert.Throws<InvalidOperationException>(() =>
            service.CaptureCandidate(instance, [new(Node(), "text.fontSize", new GalleryMissingValue())]));
        service.Commit(instance, service.CaptureCandidate(instance, [], [new(Node(), "text.fontSize")]));
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        Assert.Empty(instance.Overrides);
    }

    [Fact]
    public void Applying_a_published_snapshot_creates_photo_owned_identities_and_empty_independent_overrides()
    {
        var service  = Service;
        var document = Document();
        var first    = service.Apply(document, "photo-one");
        var second   = service.Apply(document, "photo-two");
        Assert.NotEqual(first.InstanceId, second.InstanceId);
        Assert.NotSame(document.CurrentRevision.Snapshot, first.Snapshot);
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash, first.Snapshot.ContentHash);
        service.Commit(first, service.CaptureCandidate(first, [Text("Photo one")]));
        Assert.Single(first.Overrides);
        Assert.Empty(second.Overrides);
        Assert.Equal(0, second.EditRevision);
        Assert.IsType<MetadataBinding>(Assert.Single(TextNode(second.Snapshot.Definition).Content.Segments));
        Assert.Equal(document.TemplateId, first.Source.TemplateId);
        Assert.Equal(document.CurrentRevision.ContentRevision, first.Source.ContentRevision);
    }

    [Fact]
    public void Explicit_equal_values_and_inherit_remain_sparse_intent_until_reset_removes_the_field()
    {
        var service  = Service;
        var instance = service.Apply(Document(), "photo");
        var target   = Node();
        var explicitSize = new GalleryFieldOverride(target, "text.fontSize",
            new GalleryValue<DesignFontSize>(new() { Value = 24 }));
        service.Commit(instance, service.CaptureCandidate(instance, [explicitSize]));
        Assert.Single(instance.Overrides);
        service.Commit(instance, service.CaptureCandidate(instance, [explicitSize]));
        Assert.Equal(1, instance.EditRevision);
        service.Commit(instance,
            service.CaptureCandidate(instance, [explicitSize with { Value = new GalleryInheritValue() }]));
        Assert.IsType<GalleryInheritValue>(Assert.Single(instance.Overrides).Value);
        Assert.True(TextNode(service.Materialize(instance).Snapshot.Definition).TextStyle!.FontSize!.Inherit);
        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "text.fontSize")]));
        Assert.Empty(instance.Overrides);
        Assert.Equal(instance.Snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
        Assert.Equal(3, instance.EditRevision);
    }

    [Fact]
    public void Typed_values_capability_units_ranges_and_allowed_values_are_checked_before_any_state_changes()
    {
        var service  = Service;
        var instance = service.Apply(Document(), "photo");
        var size = new GalleryFieldOverride(Node(), "text.fontSize",
            new GalleryValue<DesignFontSize>(new() { Value = -1 }));
        Assert.Throws<JsonException>(() => service.CaptureCandidate(instance, [size]));
        Assert.Throws<InvalidOperationException>(() =>
            service.CaptureCandidate(instance, [size with { Value = new GalleryValue<double>(24) }]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance,
            [size with { Target = new NodeCapabilityTarget { NodeId = "missing-node" } }]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [Text("one"), Text("two")]));
        Assert.Empty(instance.Overrides);
        Assert.Equal(0, instance.EditRevision);
        // Inherit is an intent marker; a per-unit numeric minimum does not apply to it.
        var inherited = service.CaptureCandidate(instance, [size with { Value = new GalleryInheritValue() }]);
        Assert.Single(inherited.Overrides);
    }

    [Fact]
    public void A_stale_candidate_prevents_every_instance_in_a_batch_from_publishing()
    {
        var service        = Service;
        var first          = service.Apply(Document(), "one");
        var second         = service.Apply(Document(), "two");
        var firstCandidate = service.CaptureCandidate(first, [Text("batch first")]);
        var stale          = service.CaptureCandidate(second, [Text("batch second")]);
        service.Commit(second, service.CaptureCandidate(second, [Text("newer")]));
        Assert.Throws<InvalidOperationException>(() => service.CommitBatch([(first, firstCandidate), (second, stale)]));
        Assert.Empty(first.Overrides);
        Assert.Equal(0, first.EditRevision);
        Assert.Equal("newer", Literal(service.Materialize(second).Snapshot.Definition));
        Assert.Throws<InvalidOperationException>(() => service.Commit(first, stale));
    }

    [Fact]
    public void Stack_direction_and_cross_alignment_are_photo_overrides_that_rearrange_the_container()
    {
        var document = Document();
        var root     = (ContainerNode)document.CurrentRevision.Snapshot.Definition.InfoBars[0].Root;
        var target   = new NodeCapabilityTarget { NodeId = root.NodeId };
        document = WithSnapshot(document,
            document.CurrentRevision.Snapshot.Definition with
            {
                InfoBars =
                [
                    document.CurrentRevision.Snapshot.Definition.InfoBars[0] with
                    {
                        Root = root with { AsCard = true }
                    }
                ],
            });
        var service  = Service;
        var instance = service.Apply(document, "photo");
        var scoped   = target;
        var stack    = (StackLayout)root.Layout;
        Assert.Contains(service.GetFields(instance), field => field.Rule.Property == "stack.direction");
        Assert.Equal(stack.Direction,
            Assert.IsType<GalleryValue<StackDirection>>(service.GetDeclaredValue(instance, scoped, "stack.direction"))
                .Value);
        var flipped = stack.Direction == StackDirection.Vertical ? StackDirection.Horizontal : StackDirection.Vertical;
        service.Commit(instance, service.CaptureCandidate(instance, [
            new(scoped, "stack.direction", new GalleryValue<StackDirection>(flipped)),
            new(scoped, "stack.crossAlign", new GalleryValue<CrossAlignment>(CrossAlignment.End)),
        ]));
        var layout = (StackLayout)((ContainerNode)service.Materialize(instance).Snapshot.Definition.InfoBars[0].Root)
            .Layout;
        Assert.Equal(flipped, layout.Direction);
        Assert.Equal(CrossAlignment.End, layout.CrossAlign);
    }

    [Fact]
    public void Opening_a_photo_effect_in_studio_materializes_only_template_intent_without_a_library_save_binding()
    {
        var service  = Service;
        var instance = service.Apply(Document(), "photo");
        var candidate = service.CaptureCandidate(instance, [
            new(Node(), "text.fontSize",
                new GalleryValue<DesignFontSize>(new() { Value = 18 }))
        ]);
        service.Commit(instance, candidate);
        var draft = service.CreateDraft(instance);
        Assert.Null(draft.Baseline);
        Assert.Null(draft.SaveTarget);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(instance.InstanceId, draft.Source.InstanceId);
        Assert.IsType<MetadataBinding>(Assert.Single(TextNode(draft.WorkingDefinition).Content.Segments));
        Assert.Equal(18, TextNode(draft.WorkingDefinition).TextStyle!.FontSize!.Value!.Value);
        Assert.NotSame(instance.Snapshot.Definition, draft.WorkingDefinition);
        Assert.Equal(1, instance.EditRevision);
    }

    private TemplateLibraryDocument Document()
    {
        var document   = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition;
        return WithSnapshot(document, definition);
    }

    private TemplateLibraryDocument WithSnapshot(TemplateLibraryDocument document, TemplateDefinition definition) =>
        document with
        {
            CurrentRevision = document.CurrentRevision with { Snapshot = _serializer.CreateSnapshot(definition) }
        };

    private static NodeCapabilityTarget Node() => new() { NodeId = NodeId };

    private static GalleryFieldOverride Text(string value) => new(Node(), "text.content",
        new GalleryValue<DesignTextContent>(new() { Segments = [new LiteralSegment { Value = value }] }));

    private static TextNode TextNode(TemplateDefinition definition) =>
        (TextNode)((ContainerNode)definition.InfoBars[0].Root).Children[0].Node;

    private static string Literal(TemplateDefinition definition) =>
        ((LiteralSegment)TextNode(definition).Content.Segments[0]).Value;
}
