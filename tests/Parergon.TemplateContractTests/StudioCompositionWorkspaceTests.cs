using Avalonia.Controls;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioCompositionWorkspaceTests {
    [Fact]
    public void Copy_uses_the_explicit_side_and_history_restores_the_selected_infoBar() {
        using var workspace = Open();
        var originalRoot = workspace.SelectedNode!.NodeId;
        var originalBar = workspace.SelectedPlacement!.InfoBarId;
        workspace.TargetFrameSide = FrameSide.Bottom;
        Assert.False(workspace.DuplicatePlacementCommand.CanExecute(null));
        workspace.TargetFrameSide = FrameSide.Top;
        workspace.DuplicatePlacementCommand.Execute(null);
        var copiedBar = workspace.SelectedPlacement!.InfoBarId;
        var copiedRoot = workspace.SelectedNode!.NodeId;
        Assert.NotEqual(originalRoot, copiedRoot);
        Assert.NotEqual(originalBar, copiedBar);
        Assert.Equal(copiedBar, Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft!.WorkingDefinition.Frame.Top).Bar.Id);

        workspace.SelectedPlacement = workspace.PlacementOptions.Single(option => option.InfoBarId == originalBar);
        Assert.Equal(originalRoot, workspace.SelectedNode!.NodeId);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(originalBar, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(originalRoot, workspace.SelectedNode!.NodeId);
        Assert.Single(workspace.PlacementOptions);
        workspace.RedoCommand.Execute(null);
        Assert.Equal(copiedBar, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(copiedRoot, workspace.SelectedNode!.NodeId);
    }

    [Fact]
    public void An_added_infoBar_is_selected_and_removing_it_takes_its_content_with_it() {
        using var workspace = Open();
        var originalRoot = workspace.SelectedNode!.NodeId;
        workspace.TargetFrameSide = FrameSide.Right;
        workspace.AddFramePlacementCommand.Execute(null);
        var barId = workspace.SelectedNode!.InfoBarId;
        var rootId = workspace.SelectedNode.NodeId;
        Assert.Equal(barId, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(barId, Assert.IsType<InfoBarFrameEdge>(workspace.ActiveDraft!.WorkingDefinition.Frame.Right).Bar.Id);
        Assert.False(workspace.AddFramePlacementCommand.CanExecute(null));
        Assert.Equal(2, workspace.ActiveDraft.WorkingDefinition.InfoBars.Length);

        workspace.RemovePlacementCommand.Execute(null);
        Assert.DoesNotContain(workspace.PlacementOptions, option => option.InfoBarId == barId);
        Assert.DoesNotContain(workspace.RootNodes, node => node.InfoBarId == barId);
        Assert.IsType<NoFrameEdge>(workspace.ActiveDraft.WorkingDefinition.Frame.Right);
        Assert.Equal(originalRoot, workspace.SelectedNode!.NodeId);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(rootId, workspace.SelectedNode!.NodeId);
        Assert.Equal(barId, workspace.SelectedPlacement!.InfoBarId);

        workspace.AddOverlayPlacementCommand.Execute(null);
        var overlay = Assert.Single(workspace.ActiveDraft.WorkingDefinition.Overlays);
        Assert.Equal(overlay.Id, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(3, workspace.PlacementOptions.Count);
    }

    [Fact]
    public void Copying_a_node_keeps_the_selection_in_its_infoBar() {
        using var workspace = Open();
        var bar = workspace.SelectedPlacement!.InfoBarId;
        workspace.SelectedNode = workspace.RootNodes[0].Children[0];
        Assert.Equal(bar, workspace.SelectedPlacement!.InfoBarId);
        workspace.DestinationIndex = "1";
        workspace.DuplicateNodeCommand.Execute(null);
        var copiedId = workspace.SelectedNode!.NodeId;
        Assert.NotEqual("camera-model", copiedId);
        Assert.Equal(bar, workspace.SelectedPlacement!.InfoBarId);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(bar, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal("camera-model", workspace.SelectedNode!.NodeId);
        workspace.RedoCommand.Execute(null);
        Assert.Equal(bar, workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(copiedId, workspace.SelectedNode!.NodeId);
    }

    [Fact]
    public void Node_copy_cross_parent_move_and_explicit_Grid_conversion_preserve_the_intended_tree() {
        using var workspace = Open();
        var rootId = workspace.SelectedNode!.NodeId;
        workspace.AddContainerCommand.Execute(null);
        var groupId = workspace.SelectedNode!.NodeId;
        workspace.SelectedNode = workspace.RootNodes[0].Children.Single(node => node.NodeId == "camera-model");
        workspace.MoveDestination = workspace.ContainerOptions.Single(option => option.NodeId == groupId);
        workspace.DestinationIndex = "0";
        workspace.DuplicateNodeCommand.Execute(null);
        var copiedId = workspace.SelectedNode!.NodeId;
        Assert.NotEqual("camera-model", copiedId);
        Assert.Equal(groupId, workspace.SelectedNode.ParentNodeId);
        Assert.Equal(2, Assert.IsType<ContainerNode>(workspace.ActiveDraft!.WorkingDefinition.InfoBars[0].Root).Children.Length);

        workspace.SelectedNode = workspace.RootNodes[0].Children.Single(node => node.NodeId == "camera-model");
        workspace.MoveDestination = workspace.ContainerOptions.Single(option => option.NodeId == groupId);
        workspace.DestinationIndex = "1";
        workspace.MoveToContainerCommand.Execute(null);
        Assert.Equal("camera-model", workspace.SelectedNode!.NodeId);
        Assert.Equal(groupId, workspace.SelectedNode.ParentNodeId);
        workspace.SelectedNode = workspace.RootNodes[0].Children.Single(node => node.NodeId == groupId);
        workspace.GridColumnCount = "2";
        workspace.ConvertToGridCommand.Execute(null);
        var grid = Assert.IsType<ContainerNode>(workspace.SelectedNode!.Node);
        Assert.IsType<GridLayout>(grid.Layout);
        Assert.Equal(new[] { copiedId, "camera-model" }, grid.Children.Select(slot => slot.Node.NodeId));
        Assert.Equal(0, grid.Children[0].Layout.Row);
        Assert.Equal(0, grid.Children[0].Layout.Column);
        Assert.Equal(1, grid.Children[1].Layout.Column);
        workspace.ConvertToStackCommand.Execute(null);
        var stack = Assert.IsType<ContainerNode>(workspace.SelectedNode.Node);
        Assert.IsType<StackLayout>(stack.Layout);
        Assert.All(stack.Children, slot => Assert.Null(slot.Layout.Row));
        Assert.Equal(rootId, workspace.RootNodes[0].NodeId);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
    }

    [Fact]
    public void Invalid_layout_commands_preserve_the_draft_and_pending_property_inputs_publish_before_composition_commands() {
        using var workspace = Open();
        workspace.SelectedNode = workspace.RootNodes[0].Children[0];
        workspace.DestinationIndex = "-1";
        var revision = workspace.ActiveDraft!.EditRevision;
        var original = workspace.ActiveDraft.WorkingDefinition;
        workspace.DuplicateNodeCommand.Execute(null);
        Assert.True(workspace.HasError);
        Assert.Equal(revision, workspace.ActiveDraft.EditRevision);
        Assert.Same(original, workspace.ActiveDraft.WorkingDefinition);
        workspace.SelectedNode = workspace.RootNodes[0];
        workspace.GridColumnCount = "0";
        workspace.ConvertToGridCommand.Execute(null);
        Assert.Equal(revision, workspace.ActiveDraft.EditRevision);
        Assert.IsType<StackLayout>(Assert.IsType<ContainerNode>(workspace.SelectedNode!.Node).Layout);
        // Live editing: pending input never blocks a command; the command publishes it first.
        workspace.MetadataDescription = "Buffered description";
        Assert.True(workspace.AddOverlayPlacementCommand.CanExecute(null));
        var bars = workspace.ActiveDraft.WorkingDefinition.InfoBars.Length;
        workspace.AddOverlayPlacementCommand.Execute(null);
        Assert.False(workspace.HasPendingInputs);
        Assert.Equal("Buffered description", workspace.ActiveDraft.Metadata.Description);
        Assert.Equal(bars + 1, workspace.ActiveDraft.WorkingDefinition.InfoBars.Length);

        // Input that cannot be used is dropped, leaving the last valid design.
        workspace.SelectedNode = workspace.RootNodes[0];
        workspace.NodeEditor!.StackGap = "not a number";
        var beforeInvalid = workspace.ActiveDraft.WorkingDefinition;
        workspace.AddOverlayPlacementCommand.Execute(null);
        Assert.False(workspace.HasPendingInputs);
        Assert.Equal(Assert.IsType<StackLayout>(Assert.IsType<ContainerNode>(beforeInvalid.InfoBars[0].Root).Layout).Gap,
            Assert.IsType<StackLayout>(Assert.IsType<ContainerNode>(workspace.ActiveDraft.WorkingDefinition.InfoBars[0].Root).Layout).Gap);
        Assert.Equal(bars + 2, workspace.ActiveDraft.WorkingDefinition.InfoBars.Length);
    }

    [Fact]
    public void Referencing_Overlay_deletion_is_explicit_and_failure_preserves_selection_and_history() {
        var serializer = new TemplateDocumentSerializer();
        var source = StudioTestFixtures.Document();
        var definition = source.CurrentRevision.Snapshot.Definition;
        definition = definition with { Overlays = [StudioTestFixtures.Overlay("dependent") with {
            Reference = new FrameSideOverlayReference { Side = FrameSide.Bottom },
        }] };
        source = source with { CurrentRevision = source.CurrentRevision with {
            Snapshot = serializer.CreateSnapshot(definition, source.CurrentRevision.Snapshot.Capabilities),
        } };
        using var workspace = Open(source);
        workspace.RemovePlacementCommand.Execute(null);
        Assert.True(workspace.HasError);
        Assert.Equal("camera-info", workspace.SelectedPlacement!.InfoBarId);
        Assert.Equal(0, workspace.ActiveDraft!.EditRevision);
        Assert.False(workspace.CanUndo);
        workspace.RemovePlacementWithDependentsCommand.Execute(null);
        Assert.Empty(workspace.PlacementOptions);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        workspace.UndoCommand.Execute(null);
        Assert.Equal(2, workspace.PlacementOptions.Count);
        Assert.Equal("camera-info", workspace.SelectedPlacement!.InfoBarId);
    }

    [Fact]
    public async Task New_Icon_and_composition_properties_keep_their_ids_through_save_and_reopen() {
        var repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        using var workspace = StudioMinimumLoopTests.CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(repository.Latest));
        workspace.AddIconCommand.Execute(null);
        var iconId = workspace.SelectedNode!.NodeId;
        var icon = Assert.IsType<IconNode>(workspace.SelectedNode.Node);
        Assert.False(string.IsNullOrWhiteSpace(icon.AssetId));
        Assert.NotNull(icon.Size);
        workspace.SelectedNode = workspace.RootNodes[0];
        workspace.NodeEditor!.StackGap = "27.5";
        Assert.True(workspace.TryApplyInputs());
        workspace.TargetFrameSide = FrameSide.Left;
        workspace.DuplicatePlacementCommand.Execute(null);
        var barId = workspace.SelectedPlacement!.InfoBarId;
        var copiedRootId = workspace.SelectedNode!.NodeId;
        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.False(workspace.HasError, workspace.ErrorMessage);
        Assert.False(workspace.HasUnsavedChanges);
        var savedHash = repository.Latest.CurrentRevision.Snapshot.ContentHash;
        workspace.CloseDraftCommand.Execute(null);
        workspace.SelectedLibraryEntry = Assert.Single(workspace.LibraryEntries);
        await workspace.OpenSelectedCommand.ExecuteAsync(null);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal(savedHash, new TemplateDocumentSerializer().ComputeContentHash(
            workspace.ActiveDraft!.WorkingDefinition, workspace.ActiveDraft.WorkingCapabilities));
        workspace.SelectedPlacement = workspace.PlacementOptions.Single(option => option.InfoBarId == barId);
        Assert.Equal(barId, workspace.SelectedNode!.InfoBarId);
        Assert.Equal(copiedRootId, workspace.SelectedNode.NodeId);
        var copiedRoot = Assert.IsType<ContainerNode>(workspace.SelectedNode.Node);
        Assert.Equal(27.5, Assert.IsType<StackLayout>(copiedRoot.Layout).Gap);
        Assert.Contains(Assert.IsType<ContainerNode>(workspace.RootNodes.Single(node => node.InfoBarId == "camera-info").Node).Children, slot => slot.Node.NodeId == iconId);
        Assert.IsType<IconNode>(copiedRoot.Children.Single(slot => slot.Node is IconNode).Node);
    }

    [Fact]
    public Task Composition_view_keeps_the_placement_selector_bound_after_copy_and_history() => AvaloniaTestRuntime.RunAsync(async () => {
        using var workspace = Open();
        var view = new StudioCompositionView { DataContext = workspace };
        var window = new Window { Content = view, Width = 500, Height = 800, ShowInTaskbar = false };
        try {
            window.Show();
            window.UpdateLayout();
            var selector = view.FindControl<ComboBox>("StudioPlacementSelector")!;
            Assert.Equal(workspace.SelectedPlacement, selector.SelectedItem);
            workspace.TargetFrameSide = FrameSide.Top;
            workspace.AddFramePlacementCommand.Execute(null);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            Assert.Equal(workspace.SelectedPlacement, selector.SelectedItem);
            var selectedId = workspace.SelectedPlacement!.InfoBarId;
            workspace.UndoCommand.Execute(null);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            Assert.Equal("camera-info", Assert.IsType<StudioPlacementOption>(selector.SelectedItem).InfoBarId);
            workspace.RedoCommand.Execute(null);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { }, Avalonia.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            Assert.Equal(selectedId, Assert.IsType<StudioPlacementOption>(selector.SelectedItem).InfoBarId);
        } finally {
            window.Close();
        }
    });

    private static StudioWorkspaceViewModel Open(TemplateLibraryDocument? source = null) {
        source ??= StudioTestFixtures.Document();
        var workspace = StudioMinimumLoopTests.CreateWorkspace(new ControlledStudioRepository(source));
        workspace.OpenDraft(StudioDraft.FromLibrary(source));
        return workspace;
    }
}
