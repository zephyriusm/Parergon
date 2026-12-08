using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class StudioEdgeDirectionTests
{
    [Theory]
    [InlineData(FrameSide.Left, StackDirection.Vertical)]
    [InlineData(FrameSide.Right, StackDirection.Vertical)]
    [InlineData(FrameSide.Top, StackDirection.Horizontal)]
    public void A_new_info_bar_runs_along_its_edge(FrameSide side, StackDirection expected)
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        workspace.TargetFrameSide = side;
        Assert.True(workspace.AddFramePlacementCommand.CanExecute(null));
        var before = draft.WorkingDefinition.InfoBars.Select(bar => bar.Id).ToHashSet();
        workspace.AddFramePlacementCommand.Execute(null);

        var added = Assert.Single(draft.WorkingDefinition.InfoBars, bar => !before.Contains(bar.Id));
        Assert.Equal(expected, Assert.IsType<StackLayout>(Assert.IsType<ContainerNode>(added.Root).Layout).Direction);
        Assert.False(workspace.HasDirectionSuggestion);
        Assert.False(workspace.HasDirectionHint);
    }

    [Fact]
    public void Moving_a_bar_to_the_other_axis_offers_to_turn_it_once_and_undo_does_not_ask_again()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var (bar, side) = FrameBar(draft.WorkingDefinition);
        var target   = side is FrameSide.Top or FrameSide.Bottom ? FrameSide.Left : FrameSide.Top;
        var expected = target is FrameSide.Left ? StackDirection.Vertical : StackDirection.Horizontal;
        Assert.NotEqual(expected, RootDirection(draft, bar));

        MoveBar(workspace, draft, side, target);
        Assert.True(workspace.HasDirectionSuggestion);
        Assert.Contains(target == FrameSide.Left ? "left" : "top", workspace.DirectionSuggestionText,
            StringComparison.OrdinalIgnoreCase);
        workspace.SelectedNode = workspace.RootNodes.First(node => node.InfoBarId == bar);
        Assert.True(workspace.HasDirectionHint);

        workspace.ApplyDirectionSuggestionCommand.Execute(null);
        Assert.Equal(expected, RootDirection(draft, bar));
        Assert.False(workspace.HasDirectionSuggestion);
        Assert.False(workspace.HasDirectionHint);

        workspace.UndoCommand.Execute(null);
        Assert.NotEqual(expected, RootDirection(draft, bar));
        Assert.False(workspace.HasDirectionSuggestion);
        Assert.True(workspace.HasDirectionHint);
    }

    [Fact]
    public void Keeping_the_direction_dismisses_the_offer_and_leaves_the_design_alone()
    {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var (bar, side) = FrameBar(draft.WorkingDefinition);
        var target    = side is FrameSide.Top or FrameSide.Bottom ? FrameSide.Right : FrameSide.Bottom;
        var direction = RootDirection(draft, bar);
        MoveBar(workspace, draft, side, target);
        var revision = draft.EditRevision;

        workspace.DismissDirectionSuggestionCommand.Execute(null);
        Assert.False(workspace.HasDirectionSuggestion);
        Assert.Equal(revision, draft.EditRevision);
        Assert.Equal(direction, RootDirection(draft, bar));
    }

    private static (string InfoBarId, FrameSide Side) FrameBar(TemplateDefinition definition)
    {
        foreach (var (side, edge) in new[]
                 {
                     (FrameSide.Top, definition.Frame.Top), (FrameSide.Right, definition.Frame.Right),
                     (FrameSide.Bottom, definition.Frame.Bottom), (FrameSide.Left, definition.Frame.Left)
                 })
        {
            if (edge is InfoBarFrameEdge frame)
            {
                return (frame.Bar.Id, side);
            }
        }

        throw new InvalidOperationException("The fixture has no frame info bar.");
    }

    private static void MoveBar(Parergon.App.ViewModels.Studio.StudioWorkspaceViewModel workspace, StudioDraft draft,
        FrameSide from, FrameSide to)
    {
        var capture = draft.CaptureEdit();
        var frame   = capture.Definition.Frame;
        var edge    = Edge(frame, from);
        frame = With(With(frame, from, new NoFrameEdge()), to, edge);
        draft.CommitEdit(capture, capture.Definition with { Frame = frame }, capture.Metadata);
        workspace.RefreshDraftState();
    }

    private static FrameEdge Edge(DesignFrame frame, FrameSide side) => side switch
    {
        FrameSide.Top => frame.Top,
        FrameSide.Right => frame.Right,
        FrameSide.Bottom => frame.Bottom,
        _ => frame.Left,
    };

    private static DesignFrame With(DesignFrame frame, FrameSide side, FrameEdge edge) => side switch
    {
        FrameSide.Top => frame with { Top = edge },
        FrameSide.Right => frame with { Right = edge },
        FrameSide.Bottom => frame with { Bottom = edge },
        _ => frame with { Left = edge },
    };

    private static StackDirection RootDirection(StudioDraft draft, string bar) => Assert.IsType<StackLayout>(Assert
        .IsType<ContainerNode>(
            draft.WorkingDefinition.InfoBars.Single(item => item.Id == bar).Root).Layout).Direction;
}
