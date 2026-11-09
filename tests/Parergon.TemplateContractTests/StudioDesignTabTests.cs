using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Phase 4: the design tab's plain fields and the Gallery tab's exposures.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioDesignTabTests {
    private static readonly TemplateDocumentSerializer Serializer = new();

    [Fact]
    public async Task Text_style_fields_write_only_what_changed_and_empty_inherits() {
        using var workspace = Open();
        Select(workspace, "camera-model");
        var style = workspace.TextStyleEditor!;
        var before = Node(workspace, "camera-model").TextStyle;

        style.FontSize = "30";
        style.Color = "#ff0000";
        style.Weight = style.WeightOptions.Single(option => option.Value == "700");
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        var text = Node(workspace, "camera-model").TextStyle!;
        Assert.Equal(30, text.FontSize!.Value!.Value);
        Assert.Equal("#FFFF0000", Assert.IsType<SolidForeground>(text.Foreground!.Value).Color);
        Assert.Equal(700, text.Font!.Weight!.Value);
        Assert.Equal(before?.Font?.FamilyId, text.Font.FamilyId);
        Assert.Same(style, workspace.TextStyleEditor);

        style.FontSize = "";
        await workspace.LiveApplyWork;
        Assert.Null(Node(workspace, "camera-model").TextStyle!.FontSize);

        style.Color = "red";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.Equal("#FFFF0000", Assert.IsType<SolidForeground>(Node(workspace, "camera-model").TextStyle!.Foreground!.Value).Color);
    }

    [Fact]
    public async Task Arrangement_sets_both_alignments_of_a_stack() {
        using var workspace = Open();
        Select(workspace, "metadata-group");
        var editor = workspace.NodeEditor!;
        editor.MainAlign = editor.MainAlignOptions.Single(option => option.Value == nameof(MainAlignment.End));
        editor.CrossAlign = editor.CrossAlignOptions.Single(option => option.Value == nameof(CrossAlignment.Start));
        await workspace.LiveApplyWork;
        var stack = Assert.IsType<StackLayout>(((ContainerNode)Node(workspace, "metadata-group")).Layout);
        Assert.Equal(MainAlignment.End, stack.MainAlign);
        Assert.Equal(CrossAlignment.Start, stack.CrossAlign);
    }

    [Fact]
    public void The_design_tab_groups_content_and_box_editors_from_the_inspector() {
        using var workspace = Open();
        Select(workspace, "camera-logo");
        Assert.Contains(workspace.ContentEditors, editor => editor.Name == "Source");
        Assert.False(workspace.HasTextStyle);
        Assert.Equal("Logo · Logo", workspace.InspectorTitle);

        Select(workspace, "identity-group");
        Assert.True(workspace.HasTextStyle);
        Assert.Contains(workspace.BoxEditors, editor => editor.Name == "Padding");
        Assert.Contains(workspace.BoxEditors, editor => editor.Name == "Background");
        Assert.All(workspace.BoxEditors, editor => Assert.Contains(editor, workspace.DesignInspector!.Sections.SelectMany(Descendants)));
        Assert.Equal("型号 · 卡片", workspace.InspectorTitle);
    }

    [Fact]
    public void The_gallery_tab_lists_a_card_and_its_rows_and_edits_permission_range_and_membership() {
        using var workspace = Open();
        Select(workspace, "identity-group");
        Assert.True(workspace.HasExposures);
        Assert.Contains(workspace.Exposures, row => !row.HasObjectName && row.Rule.Property == "stack.gap");
        Assert.Contains(workspace.Exposures, row => row.HasObjectName);
        var rules = workspace.ActiveDraft!.WorkingCapabilities.Rules.Length;

        var gap = workspace.Exposures.Single(row => !row.HasObjectName && row.Rule.Property == "stack.gap");
        Assert.True(gap.HasRange);
        gap.Max = "40";
        Assert.Equal(40, Rule(workspace, "identity-group", "stack.gap").Range!.Max);

        gap = workspace.Exposures.Single(row => !row.HasObjectName && row.Rule.Property == "stack.gap");
        gap.Mode = gap.ModeOptions.Single(option => option.Value == nameof(CapabilityMode.Readonly));
        Assert.Equal(CapabilityMode.Readonly, Rule(workspace, "identity-group", "stack.gap").Mode);

        Assert.DoesNotContain(workspace.ExposureChoices, option => option.Value == "stack.gap");
        workspace.ExposureToAdd = workspace.ExposureChoices.Single(option => option.Value == "container.radius");
        workspace.AddExposureCommand.Execute(null);
        Assert.Equal(rules + 1, workspace.ActiveDraft.WorkingCapabilities.Rules.Length);
        Assert.Equal(CapabilityMode.Editable, Rule(workspace, "identity-group", "container.radius").Mode);

        workspace.Exposures.Single(row => row.Rule.Property == "container.radius").RemoveCommand.Execute(null);
        Assert.Equal(rules, workspace.ActiveDraft.WorkingCapabilities.Rules.Length);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(rules + 1, workspace.ActiveDraft.WorkingCapabilities.Rules.Length);
    }

    private static CapabilityRule Rule(StudioWorkspaceViewModel workspace, string nodeId, string property) =>
        workspace.ActiveDraft!.WorkingCapabilities.Rules.Single(rule => rule.Property == property
            && rule.Target is NodeCapabilityTarget { PlacementId: null } target && target.NodeId == nodeId);

    private static StudioWorkspaceViewModel Open() {
        var repository = new ControlledStudioRepository(Classic());
        var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(Serializer, new ApplicationConfigurationService(null, null)), new StudioStructureEditor(Serializer),
            Serializer, new LocalizationService("zh-CN", preferencePath: null)) { LiveApplyDelay = TimeSpan.FromMilliseconds(1) };
        workspace.OpenDraft(StudioDraft.FromLibrary(Classic()));
        return workspace;
    }

    private static TemplateLibraryDocument Classic() {
        var directory = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera");
        var snapshot = Serializer.CreateSnapshot(
            Serializer.DeserializeDefinition(File.ReadAllText(Path.Combine(directory, "template.json"))),
            Serializer.DeserializeCapabilities(File.ReadAllText(Path.Combine(directory, "capabilities.json"))));
        var document = StudioTestFixtures.Document();
        return document with { CurrentRevision = document.CurrentRevision with { Snapshot = snapshot } };
    }

    private static IEnumerable<StudioNodeViewModel> All(IEnumerable<StudioNodeViewModel> nodes) =>
        nodes.SelectMany(node => new[] { node }.Concat(All(node.Children)));

    private static void Select(StudioWorkspaceViewModel workspace, string id) =>
        workspace.SelectedNode = All(workspace.RootNodes).Single(node => node.NodeId == id);

    private static DesignNode Node(StudioWorkspaceViewModel workspace, string id) => All(workspace.RootNodes).Single(node => node.NodeId == id).Node;

    private static IEnumerable<StudioPropertyEditorViewModel> Descendants(StudioPropertyEditorViewModel editor) =>
        new[] { editor }.Concat(editor.Children.SelectMany(Descendants));
}
