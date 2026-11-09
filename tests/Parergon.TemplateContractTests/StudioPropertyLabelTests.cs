using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioPropertyLabelTests {
    [Theory]
    [InlineData("zh-CN", "当前对象", "排列", "间距", "横向", "模板设计")]
    [InlineData("en-US", "Selected object", "Layout", "Gap", "Horizontal", "Template")]
    public void Inspector_labels_use_the_interface_language_alone(string culture, string node, string layout,
        string gap, string horizontal, string template) {
        var localization = new LocalizationService(culture, preferencePath: null);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var definition = draft.WorkingDefinition;
        var root = definition.InfoBars[0].Root;
        var inspector = new StudioDesignInspectorViewModel(definition, draft.WorkingCapabilities, draft.Metadata,
            root.NodeId, null, (_, _, _) => { }, localization: localization);

        var section = inspector.FindSection("node." + root.NodeId)!;
        Assert.Equal(node, section.Label);
        var layoutEditor = section.Find("Layout")!;
        Assert.Equal(layout, layoutEditor.Label);
        Assert.Equal(gap, layoutEditor.Find("Gap")!.Label);
        Assert.Equal(horizontal, layoutEditor.Find("Direction")!.Options.Single(option => option.Value == nameof(StackDirection.Horizontal)).Label);
        Assert.Equal(template, inspector.FindSection("template")!.Label);
        Assert.DoesNotContain(inspector.Sections.SelectMany(Descendants), editor => editor.Label.Contains(" / ", StringComparison.Ordinal));
    }

    private static IEnumerable<StudioPropertyEditorViewModel> Descendants(StudioPropertyEditorViewModel editor) =>
        new[] { editor }.Concat(editor.Children.SelectMany(Descendants));
}
