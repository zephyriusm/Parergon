using Parergon.App.Models.Templates.Documents;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioInspectorInteractionTests {
    [Fact]
    public void Group_navigation_and_search_reuse_editors_without_creating_or_discarding_input() {
        var document = StudioTestFixtures.Document();
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(document, buffers);
        var radius = inspector.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!;
        radius.TextValue = "8.5";
        var savedBuffer = Assert.Single(buffers).Value;

        inspector.ShowGroupCommand.Execute("layout");
        inspector.SearchText = "photo corner";
        var canvas = Assert.Single(inspector.VisibleSections);
        Assert.Same(inspector.FindSection("template")!.Find("Canvas"), canvas);
        Assert.True(canvas.IsExpanded);
        Assert.Same(radius, canvas.Find("PhotoCornerRadius"));
        Assert.Equal(savedBuffer, Assert.Single(buffers).Value);
        inspector.SearchText = "no-such-design-property";
        Assert.True(inspector.HasNoVisibleSections);
        inspector.ClearSearchCommand.Execute(null);
        Assert.Equal("layout", inspector.SelectedGroup!.Key);
        Assert.Equal("8.5", radius.TextValue);
        Assert.Equal(savedBuffer, Assert.Single(buffers).Value);
    }

    [Fact]
    public void Search_keeps_optional_and_inherited_gates_above_the_matched_payload() {
        var document = StudioTestFixtures.Document();
        var definition = document.CurrentRevision.Snapshot.Definition;
        var bar = definition.InfoBars[0];
        var root = (ContainerNode)bar.Root;
        var text = (TextNode)root.Children[0].Node;
        definition = definition with { InfoBars = definition.InfoBars.SetItem(0, bar with {
            Root = root with { Children = root.Children.SetItem(0, root.Children[0] with { Node = text with { TextStyle = null } }) },
        }) };
        document = document with { CurrentRevision = document.CurrentRevision with {
            Snapshot = document.CurrentRevision.Snapshot with { Definition = definition },
        } };
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(document, buffers);
        var style = inspector.FindSection("node.camera-model")!.Find("TextStyle")!;
        inspector.SearchText = "font size";

        Assert.Contains(style, inspector.VisibleSections);
        Assert.False(style.IsPresent);
        Assert.Empty(style.VisibleChildren);
        Assert.DoesNotContain(style.Find("FontSize")!, inspector.VisibleSections);
        Assert.Empty(buffers);
        var unchanged = inspector.BuildCandidate(definition, document.CurrentRevision.Snapshot.Capabilities,
            TemplateEntryMetadata.FromDocument(document));
        Assert.Same(definition, unchanged.Definition);

        style.IsPresent = true;
        var size = style.Find("FontSize")!;
        size.IsPresent = true;
        size.IsInherited = true;
        inspector.SearchText = "font size value";
        Assert.Contains(style, inspector.VisibleSections);
        Assert.Empty(size.VisibleChildren);
        Assert.True(size.IsInherited);
    }

    [Fact]
    public void A_numeric_failure_identifies_the_deepest_editor_and_navigation_preserves_its_input() {
        var document = StudioTestFixtures.Document();
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(document, buffers);
        var radius = inspector.FindSection("template")!.Find("Canvas", "PhotoCornerRadius")!;
        radius.TextValue = "unfinished radius";
        var snapshot = document.CurrentRevision.Snapshot;
        var error = Assert.Throws<StudioPropertyInputException>(() => inspector.BuildCandidate(snapshot.Definition,
            snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document)));
        Assert.Same(radius, error.Editor);
        inspector.SearchText = "irrelevant filter";
        var requests = 0;
        inspector.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(inspector.FocusedEditor) && inspector.FocusedEditor is not null) requests++; };

        Assert.True(inspector.RevealEditor(error.Editor, error.Message));
        Assert.True(inspector.RevealEditor(error.Editor, error.Message));
        Assert.Equal(2, requests);
        Assert.Equal("template", inspector.SelectedGroup!.Key);
        Assert.Empty(inspector.SearchText);
        Assert.Same(radius, inspector.FocusedEditor);
        Assert.True(radius.HasError);
        Assert.True(inspector.FindSection("template")!.Find("Canvas")!.IsExpanded);
        Assert.Contains("Canvas", radius.Breadcrumb);
        inspector.ClearErrors();
        Assert.False(radius.HasError);
        Assert.Null(inspector.FocusedEditor);
        Assert.Equal("unfinished radius", radius.TextValue);
        Assert.Single(buffers);
    }

    [Theory]
    [InlineData("$.definition.rootTextStyle.foreground.color", "Foreground", "Color")]
    [InlineData("$.definition.rootTextStyle.fontSize.unit", "FontSize", "Unit")]
    [InlineData("$.definition.rootTextStyle.fontSize.value", "FontSize", "Value")]
    public void Style_declaration_paths_transparently_cross_the_editor_only_value_wrapper(string path, string declaration, string field) {
        var document = StudioTestFixtures.Document();
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(document, buffers);
        var expected = inspector.FindSection("template")!.Find("RootTextStyle", declaration, "Value", field)!;

        Assert.True(inspector.TryRevealPath(path, "An invalid style payload"));

        Assert.Same(expected, inspector.FocusedEditor);
        Assert.True(expected.HasError);
        Assert.Empty(buffers);
    }

    [Theory]
    [InlineData("$.definition.canvas.photoCornerRadius", "template", "Canvas", "PhotoCornerRadius")]
    [InlineData("$.metadata.name", "metadata", "Name", "")]
    [InlineData("$.definition.frame.bottom.bar.root.children[0].node.enabled", "node.camera-model", "Enabled", "")]
    [InlineData("$.definition.frame.bottom.bar.root.children[0].layout.alignSelf", "childLayout.camera-model", "AlignSelf", "")]
    [InlineData("$.capabilities.rules[0].property", "capabilities", "Rules", "")]
    public void Document_paths_reveal_the_current_field_without_applying_an_edit(string path, string section, string field, string nested) {
        var document = StudioTestFixtures.Document();
        var buffers = new Dictionary<string, string>(StringComparer.Ordinal);
        var inspector = Create(document, buffers);
        Assert.True(inspector.TryRevealPath(path, "A contextual diagnostic"));
        var expected = inspector.FindSection(section)!.Find(field)!;
        if (nested.Length != 0) expected = expected.Find(nested)!;
        if (field == "Rules") expected = expected.Children[0].Find("Property")!;
        Assert.Same(expected, inspector.FocusedEditor);
        Assert.True(expected.HasError);
        Assert.Empty(buffers);
    }

    private static StudioDesignInspectorViewModel Create(TemplateLibraryDocument document, Dictionary<string, string> buffers) {
        var snapshot = document.CurrentRevision.Snapshot;
        return new(snapshot.Definition, snapshot.Capabilities, TemplateEntryMetadata.FromDocument(document),
            "camera-model", "camera-info", (key, value, original) => {
                if (value == original) buffers.Remove(key); else buffers[key] = value;
            }, buffers);
    }
}
