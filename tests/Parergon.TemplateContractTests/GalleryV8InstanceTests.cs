using System.Collections.Immutable;
using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryV8InstanceTests {
    private readonly TemplateDocumentSerializer _serializer = new();
    private GalleryInstanceService Service => new(_serializer);
    private const string BarId = "camera-info";
    private const string NodeId = "camera-model";
    private const string PlacementId = "bottom-placement";

    [Fact]
    public void Missing_local_style_and_explicit_inherit_are_distinct_and_reset_restores_missing() {
        var service = Service;
        var instance = service.Apply(Document(), "photo");
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        service.Commit(instance, service.CaptureCandidate(instance, [new(Node(), "text.fontSize", new GalleryInheritValue())]));
        Assert.IsType<GalleryInheritValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        Assert.True(TextNode(service.Materialize(instance).Snapshot.Definition).TextStyle!.FontSize!.Inherit);
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [new(Node(), "text.fontSize", new GalleryMissingValue())]));
        service.Commit(instance, service.CaptureCandidate(instance, [], [new(Node(), "text.fontSize")]));
        Assert.IsType<GalleryMissingValue>(service.GetDeclaredValue(instance, Node(), "text.fontSize"));
        Assert.Empty(instance.Overrides);
    }

    [Fact]
    public void Applying_a_published_snapshot_creates_photo_owned_identities_and_empty_independent_overrides() {
        var service = Service;
        var document = Document();
        var first = service.Apply(document, "photo-one");
        var second = service.Apply(document, "photo-two");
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
    public void Fields_expand_occurrences_show_readonly_and_omit_hidden_without_granting_write_access() {
        var document = Document(shared: true);
        var rules = document.CurrentRevision.Snapshot.Capabilities.Rules.Add(new CapabilityRule {
            Target = new TemplateCapabilityTarget(), Property = "formatting.locale", Mode = CapabilityMode.Readonly,
        }).Add(new CapabilityRule {
            Target = new TemplateCapabilityTarget(), Property = "formatting.cameraModelSymbols", Mode = CapabilityMode.Hidden,
        });
        document = WithSnapshot(document, document.CurrentRevision.Snapshot.Definition, rules);
        var service = Service;
        var instance = service.Apply(document, "photo");
        var fields = service.GetFields(instance);
        Assert.Equal(2, fields.Count(field => field.Rule.Property == "text.content"));
        Assert.Contains(fields, field => field.Rule.Property == "formatting.locale" && field.Rule.Mode == CapabilityMode.Readonly);
        Assert.DoesNotContain(fields, field => field.Rule.Property == "formatting.cameraModelSymbols");
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [new(new TemplateCapabilityTarget(), "formatting.locale", new GalleryValue<string>("en-US"))]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [new(new TemplateCapabilityTarget(), "formatting.cameraModelSymbols", new GalleryValue<bool>(false))]));
    }

    [Fact]
    public void Explicit_equal_values_and_inherit_remain_sparse_intent_until_reset_removes_the_field() {
        var service = Service;
        var instance = service.Apply(Document(), "photo");
        var target = Node();
        var explicitSize = new GalleryFieldOverride(target, "text.fontSize", new GalleryValue<DesignFontSize>(new() { Value = 24, Unit = FontSizeUnit.Du }));
        service.Commit(instance, service.CaptureCandidate(instance, [explicitSize]));
        Assert.Single(instance.Overrides);
        service.Commit(instance, service.CaptureCandidate(instance, [explicitSize]));
        Assert.Equal(1, instance.EditRevision);
        service.Commit(instance, service.CaptureCandidate(instance, [explicitSize with { Value = new GalleryInheritValue() }]));
        Assert.IsType<GalleryInheritValue>(Assert.Single(instance.Overrides).Value);
        Assert.True(TextNode(service.Materialize(instance).Snapshot.Definition).TextStyle!.FontSize!.Inherit);
        service.Commit(instance, service.CaptureCandidate(instance, [], [new(target, "text.fontSize")]));
        Assert.Empty(instance.Overrides);
        Assert.Equal(instance.Snapshot.ContentHash, service.Materialize(instance).Snapshot.ContentHash);
        Assert.Equal(3, instance.EditRevision);
    }

    [Fact]
    public void Typed_values_capability_units_ranges_and_allowed_values_are_checked_before_any_state_changes() {
        var service = Service;
        var instance = service.Apply(Document(), "photo");
        var size = new GalleryFieldOverride(Node(), "text.fontSize", new GalleryValue<DesignFontSize>(new() { Value = 5, Unit = FontSizeUnit.Pt }));
        Assert.Throws<JsonException>(() => service.CaptureCandidate(instance, [size]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [size with { Value = new GalleryValue<double>(24) }]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [size with { Target = Node("wrong-placement") }]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [Text("one"), Text("two")]));
        Assert.Empty(instance.Overrides);
        Assert.Equal(0, instance.EditRevision);
        // Inherit is an intent marker; a per-unit numeric minimum does not apply to it.
        var inherited = service.CaptureCandidate(instance, [size with { Value = new GalleryInheritValue() }]);
        Assert.Single(inherited.Overrides);
    }

    [Fact]
    public void A_stale_candidate_prevents_every_instance_in_a_batch_from_publishing() {
        var service = Service;
        var first = service.Apply(Document(), "one");
        var second = service.Apply(Document(), "two");
        var firstCandidate = service.CaptureCandidate(first, [Text("batch first")]);
        var stale = service.CaptureCandidate(second, [Text("batch second")]);
        service.Commit(second, service.CaptureCandidate(second, [Text("newer") ]));
        Assert.Throws<InvalidOperationException>(() => service.CommitBatch([(first, firstCandidate), (second, stale)]));
        Assert.Empty(first.Overrides);
        Assert.Equal(0, first.EditRevision);
        Assert.Equal("newer", Literal(service.Materialize(second).Snapshot.Definition));
        Assert.Throws<InvalidOperationException>(() => service.Commit(first, stale));
    }

    [Fact]
    public void Different_appearance_configurations_split_shared_trees_and_rewrite_global_and_scoped_capabilities_stably() {
        var service = Service;
        var document = Document(shared: true);
        document = WithSnapshot(document, document.CurrentRevision.Snapshot.Definition,
            document.CurrentRevision.Snapshot.Capabilities.Rules.Add(new CapabilityRule {
                Target = new InfoBarCapabilityTarget { InfoBarId = BarId, PlacementId = PlacementId },
                Property = "text.font.weight", Mode = CapabilityMode.Readonly,
            }));
        var instance = service.Apply(document, "photo");
        service.Commit(instance, service.CaptureCandidate(instance, [Text("Only bottom")]));
        var first = service.Materialize(instance);
        var second = service.Materialize(instance);
        Assert.Equal(first.Snapshot.ContentHash, second.Snapshot.ContentHash);
        Assert.Equal(first.NodeIds.OrderBy(pair => pair.Key.PlacementId), second.NodeIds.OrderBy(pair => pair.Key.PlacementId));
        Assert.Equal(2, first.Snapshot.Definition.InfoBars.Length);
        var bottomNode = NodeAt(first, PlacementId);
        var overlayNode = NodeAt(first, "overlay");
        Assert.NotEqual(bottomNode.NodeId, overlayNode.NodeId);
        Assert.Equal("Only bottom", Assert.IsType<LiteralSegment>(Assert.Single(bottomNode.Content.Segments)).Value);
        Assert.IsType<MetadataBinding>(Assert.Single(overlayNode.Content.Segments));
        Assert.Equal(2, first.Snapshot.Capabilities.Rules.Count(rule => rule.Property == "text.content"));
        var scoped = Assert.IsType<InfoBarCapabilityTarget>(Assert.Single(first.Snapshot.Capabilities.Rules,
            rule => rule.Property == "text.font.weight").Target);
        Assert.Equal(PlacementId, scoped.PlacementId);
        Assert.Equal(first.InfoBarIds[PlacementId], scoped.InfoBarId);
        Assert.Empty(new TemplateDocumentValidator().Validate(first.Snapshot.Definition, first.Snapshot.Capabilities));
        Assert.Single(instance.Snapshot.Definition.InfoBars);
        Assert.IsType<MetadataBinding>(Assert.Single(TextNode(instance.Snapshot.Definition).Content.Segments));
    }

    [Fact]
    public void Identical_appearance_overrides_continue_to_share_one_content_tree() {
        var service = Service;
        var instance = service.Apply(Document(shared: true), "photo");
        service.Commit(instance, service.CaptureCandidate(instance, [Text("Same"), Text("Same", "overlay")]));
        var materialized = service.Materialize(instance);
        Assert.Single(materialized.Snapshot.Definition.InfoBars);
        Assert.Equal(materialized.InfoBarIds[PlacementId], materialized.InfoBarIds["overlay"]);
        Assert.Equal(materialized.NodeIds[new(PlacementId, NodeId)], materialized.NodeIds[new("overlay", NodeId)]);
        Assert.Single(materialized.Snapshot.Capabilities.Rules.Where(rule => rule.Property == "text.content"));
    }

    [Fact]
    public void Node_disable_and_numeric_zero_are_real_values_and_do_not_remove_overrides() {
        var document = Document();
        var root = (ContainerNode)document.CurrentRevision.Snapshot.Definition.InfoBars[0].Root;
        var rules = document.CurrentRevision.Snapshot.Capabilities.Rules.Add(new CapabilityRule {
            Target = new NodeCapabilityTarget { NodeId = root.NodeId }, Property = "stack.gap", Mode = CapabilityMode.Editable,
        }).Add(new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = NodeId }, Property = "node.enabled", Mode = CapabilityMode.Editable });
        document = WithSnapshot(document, document.CurrentRevision.Snapshot.Definition, rules);
        var service = Service;
        var instance = service.Apply(document, "photo");
        service.Commit(instance, service.CaptureCandidate(instance, [
            new(new NodeCapabilityTarget { NodeId = root.NodeId, PlacementId = PlacementId }, "stack.gap", new GalleryValue<double>(0)),
            new(Node(), "node.enabled", new GalleryValue<bool>(false)),
        ]));
        var materialized = service.Materialize(instance);
        Assert.Equal(2, instance.Overrides.Length);
        Assert.False(TextNode(materialized.Snapshot.Definition).Enabled);
        Assert.Equal(0, ((StackLayout)((ContainerNode)materialized.Snapshot.Definition.InfoBars[0].Root).Layout).Gap);
    }

    [Fact]
    public void Stack_direction_and_cross_alignment_are_photo_overrides_that_rearrange_the_container() {
        var document = Document();
        var root = (ContainerNode)document.CurrentRevision.Snapshot.Definition.InfoBars[0].Root;
        var target = new NodeCapabilityTarget { NodeId = root.NodeId };
        var rules = document.CurrentRevision.Snapshot.Capabilities.Rules
            .Add(new CapabilityRule { Target = target, Property = "stack.direction", Mode = CapabilityMode.Editable })
            .Add(new CapabilityRule { Target = target, Property = "stack.crossAlign", Mode = CapabilityMode.Editable });
        document = WithSnapshot(document, document.CurrentRevision.Snapshot.Definition, rules);
        var service = Service;
        var instance = service.Apply(document, "photo");
        var scoped = target with { PlacementId = PlacementId };
        var stack = (StackLayout)root.Layout;
        Assert.Contains(service.GetFields(instance), field => field.Rule.Property == "stack.direction");
        Assert.Equal(stack.Direction, Assert.IsType<GalleryValue<StackDirection>>(service.GetDeclaredValue(instance, scoped, "stack.direction")).Value);
        var flipped = stack.Direction == StackDirection.Vertical ? StackDirection.Horizontal : StackDirection.Vertical;
        service.Commit(instance, service.CaptureCandidate(instance, [
            new(scoped, "stack.direction", new GalleryValue<StackDirection>(flipped)),
            new(scoped, "stack.crossAlign", new GalleryValue<CrossAlignment>(CrossAlignment.End)),
        ]));
        var layout = (StackLayout)((ContainerNode)service.Materialize(instance).Snapshot.Definition.InfoBars[0].Root).Layout;
        Assert.Equal(flipped, layout.Direction);
        Assert.Equal(CrossAlignment.End, layout.CrossAlign);
    }

    [Fact]
    public void Opening_a_photo_effect_in_studio_materializes_only_template_intent_without_a_library_save_binding() {
        var service = Service;
        var instance = service.Apply(Document(), "photo");
        var candidate = service.CaptureCandidate(instance, [new(Node(), "text.fontSize",
            new GalleryValue<DesignFontSize>(new() { Value = 18, Unit = FontSizeUnit.Pt }))]);
        service.Commit(instance, candidate);
        var draft = service.CreateDraft(instance);
        Assert.Null(draft.Baseline);
        Assert.Null(draft.SaveTarget);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(instance.InstanceId, draft.Source.InstanceId);
        Assert.IsType<MetadataBinding>(Assert.Single(TextNode(draft.WorkingDefinition).Content.Segments));
        Assert.Equal(FontSizeUnit.Pt, TextNode(draft.WorkingDefinition).TextStyle!.FontSize!.Value!.Unit);
        Assert.NotSame(instance.Snapshot.Definition, draft.WorkingDefinition);
        Assert.Equal(1, instance.EditRevision);
    }

    [Fact]
    public void Allowed_values_compare_complete_typed_intent_and_do_not_allow_an_unlisted_inherit_marker() {
        var document = Document();
        var rules = document.CurrentRevision.Snapshot.Capabilities.Rules.Select(rule => rule.Property == "text.fontSize"
            ? rule with { AllowedValues = [JsonSerializer.SerializeToElement(new { value = 12, unit = "pt" })] } : rule).ToImmutableArray();
        var service = Service;
        var instance = service.Apply(WithSnapshot(document, document.CurrentRevision.Snapshot.Definition, rules), "photo");
        var edit = new GalleryFieldOverride(Node(), "text.fontSize", new GalleryValue<DesignFontSize>(new() { Value = 12, Unit = FontSizeUnit.Pt }));
        service.CaptureCandidate(instance, [edit]);
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [edit with {
            Value = new GalleryValue<DesignFontSize>(new() { Value = 12, Unit = FontSizeUnit.Du }),
        }]));
        Assert.Throws<InvalidOperationException>(() => service.CaptureCandidate(instance, [edit with { Value = new GalleryInheritValue() }]));
        Assert.Empty(instance.Overrides);
    }

    private TemplateLibraryDocument Document(bool shared = false) {
        var document = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition;
        if (shared) definition = definition with { Placements = definition.Placements.Add(new OverlayPlacement {
            PlacementId = "overlay", InfoBarId = BarId, Reference = new PhotoOverlayReference(),
            Width = new FixedAxisSize { Value = new AbsoluteLength(400) }, Height = new FixedAxisSize { Value = new AbsoluteLength(100) },
        }) };
        return WithSnapshot(document, definition, [
            new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = NodeId }, Property = "text.content", Mode = CapabilityMode.Editable },
            new CapabilityRule { Target = new NodeCapabilityTarget { NodeId = NodeId }, Property = "text.fontSize", Mode = CapabilityMode.Editable,
                AllowedUnits = [FontSizeUnit.Du, FontSizeUnit.Pt], Ranges = new FontSizeRanges {
                    Du = new NumericRange { Min = 8, Max = 48 }, Pt = new NumericRange { Min = 6, Max = 36 },
                } },
        ]);
    }

    private TemplateLibraryDocument WithSnapshot(TemplateLibraryDocument document, TemplateDefinition definition, ImmutableArray<CapabilityRule> rules) =>
        document with { CurrentRevision = document.CurrentRevision with { Snapshot = _serializer.CreateSnapshot(definition,
            new TemplateCapabilities { FormatVersion = 2, Rules = rules }) } };
    private static NodeCapabilityTarget Node(string placement = PlacementId) => new() { NodeId = NodeId, PlacementId = placement };
    private static GalleryFieldOverride Text(string value, string placement = PlacementId) => new(Node(placement), "text.content",
        new GalleryValue<DesignTextContent>(new() { Segments = [new LiteralSegment { Value = value }] }));
    private static TextNode TextNode(TemplateDefinition definition) => (TextNode)((ContainerNode)definition.InfoBars[0].Root).Children[0].Node;
    private static TextNode NodeAt(GalleryMaterialization materialized, string placement) => (TextNode)((ContainerNode)materialized.Snapshot.Definition.InfoBars
        .Single(bar => bar.InfoBarId == materialized.InfoBarIds[placement]).Root).Children[0].Node;
    private static string Literal(TemplateDefinition definition) => ((LiteralSegment)TextNode(definition).Content.Segments[0]).Value;
}
