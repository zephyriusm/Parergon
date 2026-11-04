using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioObjectNamingTests {
    [Fact]
    public void Object_names_round_trip_with_stable_identity_and_support_undo() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.SelectedNode = workspace.RootNodes[0].Children[0];
        var identity = workspace.SelectedNode.NodeId;
        workspace.NodeEditor!.DisplayName = "  旅行标题  ";

        Assert.True(workspace.HasPendingInputs);
        Assert.True(workspace.TryApplyInputs());
        Assert.Equal(identity, workspace.SelectedNode!.NodeId);
        Assert.Equal("旅行标题", workspace.SelectedNode.Node.DisplayName);
        Assert.Contains("旅行标题", workspace.SelectedNode.DisplayName);

        var serializer = new TemplateDocumentSerializer();
        var draft = workspace.ActiveDraft!;
        var snapshot = serializer.CreateSnapshot(draft.WorkingDefinition, draft.WorkingCapabilities);
        var restored = serializer.DeserializeSnapshot(serializer.SerializeSnapshot(snapshot));
        var child = Assert.IsType<ContainerNode>(restored.Definition.InfoBars[0].Root).Children[0].Node;
        Assert.Equal(identity, child.NodeId);
        Assert.Equal("旅行标题", child.DisplayName);

        workspace.UndoCommand.Execute(null);
        Assert.Null(workspace.SelectedNode!.Node.DisplayName);
        workspace.RedoCommand.Execute(null);
        Assert.Equal("旅行标题", workspace.SelectedNode!.Node.DisplayName);
    }

    [Fact]
    public void Empty_name_restores_automatic_label_and_invalid_input_keeps_the_design() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.NodeEditor!.DisplayName = "底部信息";
        Assert.True(workspace.TryApplyInputs());
        workspace.NodeEditor!.DisplayName = "   ";
        Assert.True(workspace.TryApplyInputs());
        Assert.Null(workspace.SelectedNode!.Node.DisplayName);

        workspace.NodeEditor!.DisplayName = "非法\n名称";
        Assert.False(workspace.TryApplyInputs());
        Assert.True(workspace.HasPendingInputs);
        Assert.Null(workspace.SelectedNode!.Node.DisplayName);
        Assert.True(workspace.CanLocateError);
    }
}
