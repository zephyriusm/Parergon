using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

/// <summary>Studio edits publish as they are typed, without Apply or Discard.</summary>
[Collection(LocalizationTestCollection.Name)]
public sealed class StudioLiveEditingTests
{
    [Fact]
    public async Task Typing_publishes_after_a_pause_and_one_run_is_one_undo_step()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var original = Gap(draft);

        workspace.NodeEditor!.StackGap = "2";
        await workspace.LiveApplyWork;
        Assert.Equal(2, Gap(draft));
        workspace.NodeEditor.StackGap = "24";
        await workspace.LiveApplyWork;
        Assert.Equal(24, Gap(draft));
        Assert.False(workspace.HasPendingInputs);

        workspace.UndoCommand.Execute(null);
        Assert.Equal(original, Gap(draft));
        Assert.False(workspace.UndoCommand.CanExecute(null));
        workspace.RedoCommand.Execute(null);
        Assert.Equal(24, Gap(draft));
    }

    [Fact]
    public async Task Leaving_a_field_closes_its_undo_step()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);

        workspace.NodeEditor!.StackGap = "10";
        workspace.CompleteTyping();
        Assert.Equal(10, Gap(draft));
        workspace.NodeEditor.StackGap = "20";
        await workspace.LiveApplyWork;
        Assert.Equal(20, Gap(draft));

        workspace.UndoCommand.Execute(null);
        Assert.Equal(10, Gap(draft));
    }

    [Fact]
    public async Task Publishing_keeps_the_editors_so_the_field_being_typed_in_keeps_focus()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var nodeEditor = workspace.NodeEditor!;

        nodeEditor.StackGap = "18.0";
        await workspace.LiveApplyWork;
        Assert.Equal(18, Gap(draft));
        Assert.Same(nodeEditor, workspace.NodeEditor);
        // The text stays as typed while it means the published value.
        Assert.Equal("18.0", nodeEditor.StackGap);

        workspace.SelectCanvasCommand.Execute(null);
        var layout = workspace.LayoutPanel!;
        layout.PhotoRadius = "6";
        await workspace.LiveApplyWork;
        Assert.Equal(6, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        Assert.Same(layout, workspace.LayoutPanel);
        Assert.False(layout.HasChanges);
        layout.PhotoRadius = "8";
        await workspace.LiveApplyWork;
        Assert.Equal(8, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
    }

    [Fact]
    public async Task Invalid_input_keeps_the_last_valid_design_and_its_text_until_fixed()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.LiveApplyDelay = TimeSpan.FromMilliseconds(1);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var focus = new List<string>();
        workspace.ErrorFocusRequested += focus.Add;
        var original = draft.WorkingDefinition;

        workspace.NodeEditor!.StackGap = "-";
        await workspace.LiveApplyWork;
        Assert.Same(original, draft.WorkingDefinition);
        Assert.True(workspace.HasError);
        Assert.True(workspace.HasPendingInputs);
        Assert.Equal("Input not valid", workspace.DraftStateText);
        Assert.Equal("-", workspace.NodeEditor.StackGap);
        // While typing, an error never moves focus.
        Assert.Empty(focus);

        workspace.NodeEditor.StackGap = "-4";
        await workspace.LiveApplyWork;
        Assert.Same(original, draft.WorkingDefinition);
        workspace.NodeEditor.StackGap = "4";
        await workspace.LiveApplyWork;
        Assert.Equal(4, Gap(draft));
        Assert.False(workspace.HasError);
        Assert.False(workspace.HasPendingInputs);

        workspace.NodeEditor.StackGap = "-1";
        await workspace.LiveApplyWork;
        Assert.True(workspace.HasError);
        Assert.True(workspace.HasPendingInputs);

        // Reverting the field back to its value before the error clears the error immediately.
        workspace.NodeEditor.StackGap = "4";
        Assert.False(workspace.HasError);
        Assert.Equal("", workspace.ErrorMessage);
        Assert.False(workspace.HasPendingInputs);
    }

    [Fact]
    public void A_run_typed_back_to_its_start_leaves_nothing_to_undo()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var original = Gap(draft);
        var capture  = draft.CaptureEdit();
        draft.CommitEdit(capture, WithGap(capture.Definition, original + 5), capture.Metadata, mergeKey: "run");
        capture = draft.CaptureEdit();
        draft.CommitEdit(capture, WithGap(capture.Definition, original), capture.Metadata, mergeKey: "run");
        Assert.False(draft.CanUndo);
        capture = draft.CaptureEdit();
        draft.CommitEdit(capture, WithGap(capture.Definition, original + 1), capture.Metadata, mergeKey: "run");
        Assert.True(draft.CanUndo);
        draft.Undo();
        Assert.Equal(original, Gap(draft));
        Assert.False(draft.CanUndo);
    }

    private static double Gap(StudioDraft draft) =>
        Assert.IsType<StackLayout>(Assert.IsType<ContainerNode>(draft.WorkingDefinition.InfoBars[0].Root).Layout).Gap;

    private static TemplateDefinition WithGap(TemplateDefinition definition, double gap)
    {
        var root  = Assert.IsType<ContainerNode>(definition.InfoBars[0].Root);
        var stack = Assert.IsType<StackLayout>(root.Layout);
        return definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with { Root = root with { Layout = stack with { Gap = gap } } },
                .. definition.InfoBars.Skip(1)
            ],
        };
    }
}
