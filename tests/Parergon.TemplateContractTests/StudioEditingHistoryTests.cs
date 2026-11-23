using Avalonia.Controls;
using Avalonia.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioEditingHistoryTests
{
    [Fact]
    public void Applying_node_properties_and_metadata_is_one_undoable_edit()
    {
        var       document  = StudioTestFixtures.Document();
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(document);
        workspace.OpenDraft(draft);
        var originalGap = Assert.IsType<StackLayout>(Root(draft).Layout).Gap;
        var rootId      = workspace.SelectedNode!.NodeId;
        workspace.MetadataName         = "Edited name";
        workspace.NodeEditor!.StackGap = "12.5";

        Assert.True(workspace.TryApplyInputs());
        Assert.Equal(1, draft.EditRevision);
        Assert.False(workspace.HasPendingInputs);
        Assert.True(workspace.UndoCommand.CanExecute(null));
        workspace.UndoCommand.Execute(null);
        Assert.Equal(document.Name, workspace.MetadataName);
        Assert.Equal(originalGap, Assert.IsType<StackLayout>(Root(draft).Layout).Gap);
        Assert.Equal(rootId, workspace.SelectedNode!.NodeId);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.False(workspace.UndoCommand.CanExecute(null));

        workspace.RedoCommand.Execute(null);
        Assert.Equal("Edited name", workspace.MetadataName);
        Assert.Equal(13, Assert.IsType<StackLayout>(Root(draft).Layout).Gap);
        Assert.Equal(3, draft.EditRevision);
        Assert.True(workspace.HasUnsavedChanges);
    }

    [Fact]
    public void Undo_and_redo_restore_structure_identity_capabilities_and_selection()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var rootId        = workspace.SelectedNode!.NodeId;
        var originalRules = draft.WorkingCapabilities.Rules.Length;
        var originalChild = workspace.RootNodes[0].Children[0];
        workspace.SelectedNode = originalChild;
        workspace.RemoveNodeCommand.Execute(null);
        Assert.Empty(Root(draft).Children);
        Assert.Equal(rootId, workspace.SelectedNode!.NodeId);
        Assert.True(draft.WorkingCapabilities.Rules.Length < originalRules);

        workspace.UndoCommand.Execute(null);
        Assert.Equal(originalChild.NodeId, Assert.Single(Root(draft).Children).Node.NodeId);
        Assert.Equal(originalChild.NodeId, workspace.SelectedNode!.NodeId);
        Assert.Equal(originalRules, draft.WorkingCapabilities.Rules.Length);
        workspace.RedoCommand.Execute(null);
        Assert.Empty(Root(draft).Children);
        Assert.Equal(rootId, workspace.SelectedNode!.NodeId);
    }

    [Fact]
    public void Undo_drops_unusable_pending_input_and_undoes_the_last_valid_step()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.AddTextCommand.Execute(null);
        var addedId = workspace.SelectedNode!.NodeId;
        workspace.SelectedNode         = workspace.RootNodes[0];
        workspace.NodeEditor!.StackGap = "invalid";
        Assert.True(workspace.UndoCommand.CanExecute(null));
        Assert.False(workspace.RedoCommand.CanExecute(null));
        Assert.False(workspace.TryApplyInputs());
        Assert.Equal(1, workspace.ActiveDraft!.EditRevision);
        workspace.UndoCommand.Execute(null);
        Assert.False(workspace.HasPendingInputs);
        Assert.DoesNotContain(Root(workspace.ActiveDraft).Children, child => child.Node.NodeId == addedId);
        Assert.False(workspace.HasError);
    }

    [Fact]
    public async Task Saving_preserves_history_and_undo_redo_compare_against_the_saved_baseline()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(repository.Latest));
        workspace.MetadataDescription = "Saved description";
        Assert.True(workspace.TryApplyInputs());
        await workspace.SaveCommand.ExecuteAsync(null);
        var baseline = workspace.ActiveDraft!.Baseline;
        var target   = workspace.ActiveDraft.SaveTarget;
        Assert.False(workspace.HasUnsavedChanges);
        Assert.True(workspace.UndoCommand.CanExecute(null));

        workspace.UndoCommand.Execute(null);
        Assert.True(workspace.HasUnsavedChanges);
        Assert.Same(baseline, workspace.ActiveDraft.Baseline);
        Assert.Equal(target, workspace.ActiveDraft.SaveTarget);
        workspace.RedoCommand.Execute(null);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal("Saved description", workspace.MetadataDescription);
        Assert.Equal("Saved description", repository.Latest.Description);
    }

    [Fact]
    public async Task Saving_and_modal_dialogs_disable_history_commands()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document()) { PauseWrites = true };
        using var workspace  = StudioMinimumLoopTests.CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(repository.Latest));
        workspace.MetadataDescription = "In flight";
        Assert.True(workspace.TryApplyInputs());
        workspace.SaveAsCommand.Execute(null);
        Assert.True(workspace.IsModalOpen);
        Assert.False(workspace.UndoCommand.CanExecute(null));
        workspace.CancelDialogCommand.Execute(null);
        var save = workspace.SaveCommand.ExecuteAsync(null);
        await repository.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(workspace.IsSaving);
        Assert.False(workspace.UndoCommand.CanExecute(null));
        Assert.False(workspace.RedoCommand.CanExecute(null));
        workspace.UndoCommand.Execute(null);
        Assert.Equal("In flight", workspace.MetadataDescription);
        repository.Release.SetResult();
        await save;
        Assert.True(workspace.UndoCommand.CanExecute(null));
    }

    [Fact]
    public void Replacing_a_draft_has_independent_history_and_a_new_edit_discards_redo()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
        workspace.AddTextCommand.Execute(null);
        workspace.UndoCommand.Execute(null);
        Assert.True(workspace.RedoCommand.CanExecute(null));
        workspace.AddSpacerCommand.Execute(null);
        Assert.False(workspace.RedoCommand.CanExecute(null));

        var oldDraft = workspace.ActiveDraft!;
        workspace.NewCommand.Execute(null);
        Assert.True(workspace.IsDraftChangeConfirmationOpen);
        workspace.ConfirmDiscardCommand.Execute(null);
        Assert.True(oldDraft.IsClosed);
        Assert.NotSame(oldDraft, workspace.ActiveDraft);
        Assert.False(workspace.UndoCommand.CanExecute(null));
        Assert.False(workspace.RedoCommand.CanExecute(null));
    }

    [Fact]
    public Task History_buttons_and_shortcuts_use_draft_history_and_leave_text_editing_in_control() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var workspace = StudioMinimumLoopTests.CreateWorkspace();
            await workspace.InitializeAsync();
            workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document()));
            var view   = new StudioView { DataContext = workspace };
            var window = new Window { Content         = view, Width = 1360, Height = 900, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                var undo = view.FindStudioControl<Button>("StudioUndoButton")!;
                var redo = view.FindStudioControl<Button>("StudioRedoButton")!;
                Assert.Same(workspace.UndoCommand, undo.Command);
                Assert.Same(workspace.RedoCommand, redo.Command);
                workspace.AddTextCommand.Execute(null);
                Assert.True(undo.IsEffectivelyEnabled);
                Assert.False(redo.IsEffectivelyEnabled);
                undo.Focus();
                view.RaiseEvent(HistoryKey(Key.Z));
                Assert.Single(Root(workspace.ActiveDraft!).Children);
                view.RaiseEvent(HistoryKey(Key.Z, shift: true));
                Assert.Equal(2, Root(workspace.ActiveDraft!).Children.Length);

                var input = view.FindStudioControl<TextBox>("StudioTemplateNameInput")!;
                view.FindStudioControl<Expander>("StudioTemplateDetails")!.IsExpanded = true;
                window.UpdateLayout();
                input.BringIntoView();
                Assert.True(input.Focus());
                var revision = workspace.ActiveDraft!.EditRevision;
                view.RaiseEvent(HistoryKey(Key.Z));
                Assert.Equal(revision, workspace.ActiveDraft.EditRevision);
                // Leaving the field publishes the typed name as one step, which undo then reverts.
                var name = workspace.MetadataName;
                workspace.MetadataName = "Buffered";
                workspace.MetadataName = "Buffered text";
                undo.Focus();
                Assert.False(workspace.HasPendingInputs);
                Assert.Equal("Buffered text", workspace.ActiveDraft.Metadata.Name);
                view.RaiseEvent(HistoryKey(Key.Z));
                Assert.Equal(name, workspace.ActiveDraft.Metadata.Name);
                Assert.Equal(name, workspace.MetadataName);
            }
            finally
            {
                window.Close();
            }
        });

    private static KeyEventArgs HistoryKey(Key key, bool shift = false) => new()
    {
        RoutedEvent  = InputElement.KeyDownEvent,
        Key          = key,
        KeyModifiers = KeyModifiers.Control | (shift ? KeyModifiers.Shift : KeyModifiers.None),
    };

    private static ContainerNode Root(StudioDraft draft) =>
        Assert.IsType<ContainerNode>(draft.WorkingDefinition.InfoBars[0].Root);
}
