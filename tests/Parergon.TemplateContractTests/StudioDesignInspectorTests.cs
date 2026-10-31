using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioDesignInspectorTests {
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Groups_expose_design_policy_and_parent_slot_but_keep_structural_ownership_out_of_properties() {
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var inspector = Create(snapshot);
        var template = inspector.FindSection("template")!;
        Assert.NotNull(template.Find("Canvas", "PhotoCornerRadius"));
        Assert.NotNull(template.Find("Background"));
        Assert.NotNull(template.Find("RootTextStyle", "FontSize"));
        Assert.NotNull(template.Find("TextStyles"));
        Assert.NotNull(template.Find("Formatting", "OnMissing"));
        Assert.NotNull(template.Find("Frame", "Bottom"));
        Assert.Null(template.Find("InfoBars"));
        Assert.Null(template.Find("Placements"));
        Assert.Null(template.Find("FormatVersion"));
        Assert.Null(inspector.FindSection("metadata")!.Find("ThumbnailId"));
        Assert.Null(inspector.FindSection("metadata")!.Find("Origin"));
        var node = inspector.FindSection("node.camera-model")!;
        Assert.NotNull(node.Find("Content", "Segments"));
        Assert.Null(node.Find("NodeId"));
        Assert.NotNull(inspector.FindSection("childLayout.camera-model")!.Find("AlignSelf"));
        Assert.False(inspector.FindSection("placement.bottom-placement")!.HasTypeOptions);
        Assert.NotNull(inspector.FindSection("capabilities")!.Find("Rules"));
        var candidate = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        Assert.Same(snapshot.Definition, candidate.Definition);
        Assert.Same(snapshot.Capabilities, candidate.Capabilities);
    }

    [Fact]
    public void Nested_edits_merge_into_the_supplied_candidate_and_preserve_complex_dynamic_content() {
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var root = (ContainerNode)snapshot.Definition.InfoBars[0].Root;
        var text = (TextNode)root.Children[0].Node;
        text = text with { Content = new DesignTextContent { Segments = [
            new LiteralSegment { Value = "ISO" },
            new MetadataBinding { Field = "exposure.iso", Prefix = "[", Suffix = "]", Formatter = new NumberFormatter { Format = "F0" } },
        ], Separator = " " } };
        var definition = WithText(snapshot.Definition, text);
        snapshot = _serializer.CreateSnapshot(definition, snapshot.Capabilities);
        var inspector = Create(snapshot);
        inspector.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!.TextValue = "12.5";
        var style = inspector.FindSection("node.camera-model")!.Find("TextStyle")!;
        style.IsPresent = true;
        var size = style.Find("FontSize")!;
        size.IsPresent = true;
        size.Find("Value", "Value")!.TextValue = "14";
        Select(size.Find("Value", "Unit")!, "Pt");
        var basicCandidate = WithText(snapshot.Definition, text with { Enabled = false });
        var result = inspector.BuildCandidate(basicCandidate, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        var actual = Text(result.Definition);
        Assert.False(actual.Enabled);
        Assert.Equal(12.5, result.Definition.Canvas.PhotoCornerRadius);
        Assert.Equal(14, actual.TextStyle!.FontSize!.Value!.Value);
        Assert.Equal(FontSizeUnit.Pt, actual.TextStyle.FontSize.Value.Unit);
        Assert.Equal(JsonSerializer.Serialize(text.Content, TemplateDocumentSerializer.Options),
            JsonSerializer.Serialize(actual.Content, TemplateDocumentSerializer.Options));
        _serializer.CreateSnapshot(result.Definition, result.Capabilities);
    }

    [Fact]
    public void Invalid_numeric_text_survives_rebinding_and_never_changes_the_source() {
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string key, string value, string original) {
            if (value == original) buffers.Remove(key); else buffers[key] = value;
        }
        var inspector = Create(snapshot, Set, buffers);
        inspector.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!.TextValue = "NaN";
        Assert.Single(buffers);
        var rebound = Create(snapshot, Set, buffers);
        Assert.Equal("NaN", rebound.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!.TextValue);
        Assert.ThrowsAny<InvalidOperationException>(() => rebound.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document)));
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash, _serializer.ComputeContentHash(snapshot.Definition, snapshot.Capabilities));
        Assert.Single(buffers);
    }

    [Fact]
    public void Removing_a_segment_cannot_silently_replace_a_basic_edit_to_the_collection() {
        var document = StudioTestFixtures.Document();
        var source = document.CurrentRevision.Snapshot;
        var text = Text(source.Definition) with { Content = new DesignTextContent { Segments = [
            new LiteralSegment { Value = "Before" }, new MetadataBinding { Field = "camera.model" }, new LiteralSegment { Value = "After" },
        ] } };
        source = _serializer.CreateSnapshot(WithText(source.Definition, text), source.Capabilities);
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(source, (key, value, _) => buffers[key] = value);
        var segments = inspector.FindSection("node.camera-model")!.Find("Content", "Segments")!;
        segments.Children[1].RemoveItemCommand.Execute(null);
        var basic = WithText(source.Definition, text with { Content = text.Content with {
            Segments = [new LiteralSegment { Value = "Basic replacement" }],
        } });
        var error = Assert.ThrowsAny<InvalidOperationException>(() => inspector.BuildCandidate(basic, source.Capabilities, TemplateEntryMetadata.FromDocument(document)));
        Assert.Contains("both editors", error.Message);
        Assert.Single(buffers);
        Assert.Equal(source.ContentHash, _serializer.ComputeContentHash(source.Definition, source.Capabilities));

        var matching = WithText(source.Definition, text with { Content = text.Content with {
            Segments = [text.Content.Segments[0], text.Content.Segments[2]],
        } });
        var result = inspector.BuildCandidate(matching, source.Capabilities, TemplateEntryMetadata.FromDocument(document));
        Assert.Equal(2, Text(result.Definition).Content.Segments.Length);
        _serializer.CreateSnapshot(result.Definition, result.Capabilities);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("gap")]
    public void Different_scalar_writes_from_basic_and_full_editors_are_rejected(string property) {
        var document = StudioTestFixtures.Document();
        var source = document.CurrentRevision.Snapshot;
        var metadata = TemplateEntryMetadata.FromDocument(document);
        var inspector = new StudioDesignInspectorViewModel(source.Definition, source.Capabilities, metadata,
            "camera-root", "bottom-placement", (_, _, _) => { });
        var definition = source.Definition;
        if (property == "name") {
            inspector.FindSection("metadata")!.Find("Name")!.TextValue = "Full editor name";
            metadata = metadata with { Name = "Basic editor name" };
        } else {
            inspector.FindSection("node.camera-root")!.Find("Layout", "Gap")!.TextValue = "12";
            definition = WithGap(definition, 16);
        }
        var error = Assert.ThrowsAny<InvalidOperationException>(() => inspector.BuildCandidate(definition, source.Capabilities, metadata));
        Assert.Contains("both editors", error.Message);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("gap")]
    public void Matching_scalar_writes_from_both_editors_are_allowed(string property) {
        var document = StudioTestFixtures.Document();
        var source = document.CurrentRevision.Snapshot;
        var metadata = TemplateEntryMetadata.FromDocument(document);
        var inspector = new StudioDesignInspectorViewModel(source.Definition, source.Capabilities, metadata,
            "camera-root", "bottom-placement", (_, _, _) => { });
        var definition = source.Definition;
        if (property == "name") {
            inspector.FindSection("metadata")!.Find("Name")!.TextValue = "Shared intent";
            metadata = metadata with { Name = "Shared intent" };
        } else {
            inspector.FindSection("node.camera-root")!.Find("Layout", "Gap")!.TextValue = "12";
            definition = WithGap(definition, 12);
        }
        var candidate = inspector.BuildCandidate(definition, source.Capabilities, metadata);
        Assert.Equal(property == "name" ? "Shared intent" : document.Name, candidate.Metadata.Name);
        Assert.Equal(property == "gap" ? 12 : ((StackLayout)((ContainerNode)source.Definition.InfoBars[0].Root).Layout).Gap,
            ((StackLayout)((ContainerNode)candidate.Definition.InfoBars[0].Root).Layout).Gap);
        _serializer.CreateSnapshot(candidate.Definition, candidate.Capabilities);
    }

    [Fact]
    public void Optional_removal_and_union_switches_preserve_conflicting_external_values() {
        var document = StudioTestFixtures.Document();
        var source = document.CurrentRevision.Snapshot;
        var text = Text(source.Definition) with { TextStyle = new TextStyle {
            FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 24, Unit = FontSizeUnit.Du }),
        } };
        source = _serializer.CreateSnapshot(WithText(source.Definition, text), source.Capabilities);
        var inspector = Create(source);
        inspector.FindSection("node.camera-model")!.Find("TextStyle")!.IsPresent = false;
        var external = WithText(source.Definition, text with { TextStyle = text.TextStyle! with {
            FontSize = StyleValue<DesignFontSize>.Explicit(new DesignFontSize { Value = 30, Unit = FontSizeUnit.Du }),
        } });
        Assert.ThrowsAny<InvalidOperationException>(() => inspector.BuildCandidate(external, source.Capabilities, TemplateEntryMetadata.FromDocument(document)));

        inspector = Create(source);
        Select(inspector.FindSection("node.camera-model")!.Find("Visibility")!, nameof(MetadataPresentVisibility));
        external = WithText(source.Definition, text with { Visibility = new MetadataPresentVisibility("lens.model") });
        Assert.ThrowsAny<InvalidOperationException>(() => inspector.BuildCandidate(external, source.Capabilities, TemplateEntryMetadata.FromDocument(document)));
    }

    [Fact]
    public void Capability_values_are_typed_by_the_property_and_support_units_ranges_and_inherit() {
        var document = StudioTestFixtures.Document();
        var snapshot = _serializer.CreateSnapshot(document.CurrentRevision.Snapshot.Definition,
            document.CurrentRevision.Snapshot.Capabilities with { Rules = [] });
        var inspector = Create(snapshot);
        var rules = inspector.FindSection("capabilities")!.Find("Rules")!;
        rules.AddItemCommand.Execute(null);
        var rule = Assert.Single(rules.Children);
        var target = rule.Find("Target")!;
        Select(target, nameof(NodeCapabilityTarget));
        Select(target.Find("NodeId")!, "camera-model");
        Select(rule.Find("Property")!, "text.fontSize");
        Select(rule.Find("Mode")!, "Editable");
        var units = rule.Find("AllowedUnits")!;
        units.AddItemCommand.Execute(null);
        Select(Assert.Single(units.Children), "Pt");
        var values = rule.Find("AllowedValues")!;
        values.AddItemCommand.Execute(null);
        var value = Assert.Single(values.Children);
        Assert.False(value.ShowText);
        value.Find("Value")!.TextValue = "14";
        Select(value.Find("Unit")!, "Pt");
        values.AddItemCommand.Execute(null);
        values.Children[1].IsInherited = true;
        var ranges = rule.Find("Ranges")!;
        ranges.IsPresent = true;
        var pt = ranges.Find("Pt")!;
        pt.IsPresent = true;
        pt.Find("Min")!.IsPresent = true;
        pt.Find("Min")!.TextValue = "10";
        pt.Find("Max")!.IsPresent = true;
        pt.Find("Max")!.TextValue = "20";
        var candidate = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        var captured = _serializer.CreateSnapshot(candidate.Definition, candidate.Capabilities);
        var actual = Assert.Single(captured.Capabilities.Rules);
        Assert.Equal("camera-model", Assert.IsType<NodeCapabilityTarget>(actual.Target).NodeId);
        Assert.Equal(FontSizeUnit.Pt, Assert.Single(actual.AllowedUnits));
        Assert.Equal(14, actual.AllowedValues[0].GetProperty("value").GetDouble());
        Assert.Equal("inherit", actual.AllowedValues[1].GetProperty("mode").GetString());
        Assert.Equal(10, actual.Ranges!.Pt!.Min);
        Assert.Equal(20, actual.Ranges.Pt.Max);
    }

    [Fact]
    public void Shared_style_collection_creates_fresh_readonly_identities_and_removes_only_selected_items() {
        var document = StudioTestFixtures.Document();
        var snapshot = _serializer.CreateSnapshot(document.CurrentRevision.Snapshot.Definition with { TextStyles = [] }, document.CurrentRevision.Snapshot.Capabilities);
        var inspector = Create(snapshot);
        var styles = inspector.FindSection("template")!.Find("TextStyles")!;
        styles.AddItemCommand.Execute(null);
        styles.AddItemCommand.Execute(null);
        Assert.Equal(2, styles.Children.Count);
        Assert.All(styles.Children, style => Assert.True(style.Find("StyleId")!.IsReadOnly));
        var before = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        Assert.NotEqual(before.Definition.TextStyles[0].StyleId, before.Definition.TextStyles[1].StyleId);
        styles.Children[1].RemoveItemCommand.Execute(null);
        var after = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        Assert.Equal(before.Definition.TextStyles[0].StyleId, Assert.Single(after.Definition.TextStyles).StyleId);
        _serializer.CreateSnapshot(after.Definition, after.Capabilities);
    }

    [Fact]
    public void Buffered_new_styles_keep_their_identity_and_typed_policy_values_survive_rebinding() {
        var document = StudioTestFixtures.Document();
        var snapshot = _serializer.CreateSnapshot(document.CurrentRevision.Snapshot.Definition with { TextStyles = [] },
            document.CurrentRevision.Snapshot.Capabilities with { Rules = [] });
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        void Set(string key, string value, string original) {
            if (value == original) buffers.Remove(key); else buffers[key] = value;
        }
        var inspector = Create(snapshot, Set, buffers);
        inspector.FindSection("template")!.Find("TextStyles")!.AddItemCommand.Execute(null);
        var rules = inspector.FindSection("capabilities")!.Find("Rules")!;
        rules.AddItemCommand.Execute(null);
        var rule = Assert.Single(rules.Children);
        Select(rule.Find("Target")!, nameof(NodeCapabilityTarget));
        Select(rule.Find("Target", "NodeId")!, "camera-model");
        Select(rule.Find("Property")!, "text.fontSize");
        var values = rule.Find("AllowedValues")!;
        values.AddItemCommand.Execute(null);
        Assert.Single(values.Children).Find("Value")!.TextValue = "18";
        var initial = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        var rebound = Create(snapshot, Set, buffers);
        var candidate = rebound.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        Assert.Equal(Assert.Single(initial.Definition.TextStyles).StyleId, Assert.Single(candidate.Definition.TextStyles).StyleId);
        Assert.Equal(18, Assert.Single(Assert.Single(candidate.Capabilities.Rules).AllowedValues).GetProperty("value").GetDouble());
        _serializer.CreateSnapshot(candidate.Definition, candidate.Capabilities);
    }

    [Fact]
    public void Inherited_style_can_become_an_explicit_default_without_editing_the_payload() {
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var definition = WithText(snapshot.Definition, Text(snapshot.Definition) with {
            TextStyle = new TextStyle { FontSize = StyleValue<DesignFontSize>.Inherited(),
                Font = new FontRequest { FamilyId = StyleValue<string>.Inherited(), Weight = StyleValue<int>.Inherited() } },
        });
        snapshot = _serializer.CreateSnapshot(definition, snapshot.Capabilities);
        var inspector = Create(snapshot);
        var style = inspector.FindSection("node.camera-model")!.Find("TextStyle")!;
        style.Find("FontSize")!.IsInherited = false;
        style.Find("Font", "FamilyId")!.IsInherited = false;
        style.Find("Font", "Weight")!.IsInherited = false;
        var candidate = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        var actual = Text(candidate.Definition).TextStyle!;
        Assert.Equal(24, actual.FontSize!.Value!.Value);
        Assert.Equal(FontSizeUnit.Du, actual.FontSize.Value.Unit);
        Assert.Equal("montserrat", actual.Font!.FamilyId!.Value);
        Assert.Equal(400, actual.Font.Weight!.Value);
        _serializer.CreateSnapshot(candidate.Definition, candidate.Capabilities);
    }

    [Fact]
    public void Slot_edits_are_explicit_and_keep_the_selected_node_identity() {
        var document = StudioTestFixtures.Document();
        var snapshot = document.CurrentRevision.Snapshot;
        var inspector = Create(snapshot);
        var align = inspector.FindSection("childLayout.camera-model")!.Find("AlignSelf")!;
        align.IsPresent = true;
        Select(align, "End");
        var candidate = inspector.BuildCandidate(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document));
        var child = Assert.Single(((ContainerNode)candidate.Definition.InfoBars[0].Root).Children);
        Assert.Equal("camera-model", child.Node.NodeId);
        Assert.Equal(CrossAlignment.End, child.Layout.AlignSelf);
        _serializer.CreateSnapshot(candidate.Definition, candidate.Capabilities);
    }

    [Fact]
    public void Missing_content_groups_do_not_prevent_editing_template_policy() {
        var document = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition with {
            InfoBars = [], Placements = [], Frame = new DesignFrame {
                Top = new NoFrameEdge(), Right = new NoFrameEdge(), Bottom = new NoFrameEdge(), Left = new NoFrameEdge(),
            },
        };
        var inspector = new StudioDesignInspectorViewModel(definition, document.CurrentRevision.Snapshot.Capabilities with { Rules = [] },
            TemplateEntryMetadata.FromDocument(document), null, null, (_, _, _) => { });
        var rules = inspector.FindSection("capabilities")!.Find("Rules")!;
        rules.AddItemCommand.Execute(null);
        Select(Assert.Single(rules.Children).Find("Target")!, nameof(NodeCapabilityTarget));
        Assert.NotNull(inspector.FindSection("template"));
        Assert.Equal("", Assert.Single(rules.Children).Find("Target", "NodeId")!.TextValue);
    }

    [Fact]
    public Task Typed_inspector_materializes_nested_controls_only_when_the_group_is_expanded() => AvaloniaTestRuntime.RunAsync(() => {
        var inspector = Create(StudioTestFixtures.Document().CurrentRevision.Snapshot);
        inspector.ShowGroupCommand.Execute("all");
        Assert.All(inspector.Sections, section => Assert.Empty(section.VisibleChildren));
        var view = new StudioDesignInspectorView { DataContext = inspector };
        var window = new Window { Content = new ScrollViewer { Content = view }, Width = 400, Height = 800, ShowInTaskbar = false };
        try {
            window.Show();
            window.UpdateLayout();
            var group = inspector.FindSection("template")!;
            group.IsExpanded = true;
            window.UpdateLayout();
            Assert.NotEmpty(group.VisibleChildren);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Canvas / 画布");
            group.IsExpanded = false;
            Assert.Empty(group.VisibleChildren);
        } finally { window.Close(); }
    });

    private static StudioDesignInspectorViewModel Create(TemplateSnapshot snapshot,
        Action<string, string, string>? setInput = null, IReadOnlyDictionary<string, string>? inputs = null) => new(
            snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(StudioTestFixtures.Document()),
            "camera-model", "bottom-placement", setInput ?? ((_, _, _) => { }), inputs);

    private static void Select(StudioPropertyEditorViewModel editor, string value) =>
        editor.SelectedOption = Assert.Single(editor.Options, option => option.Value == value);

    private static TextNode Text(TemplateDefinition definition) => (TextNode)((ContainerNode)definition.InfoBars[0].Root).Children[0].Node;
    private static TemplateDefinition WithGap(TemplateDefinition definition, double gap) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with {
            Root = ((ContainerNode)definition.InfoBars[0].Root) with { Layout = ((StackLayout)((ContainerNode)definition.InfoBars[0].Root).Layout) with { Gap = gap } },
        }),
    };
    private static TemplateDefinition WithText(TemplateDefinition definition, TextNode text) => definition with {
        InfoBars = definition.InfoBars.SetItem(0, definition.InfoBars[0] with {
            Root = ((ContainerNode)definition.InfoBars[0].Root) with { Children = [new ChildSlot { Node = text }] },
        }),
    };
}
