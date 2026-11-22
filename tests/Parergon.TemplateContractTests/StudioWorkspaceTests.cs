using Parergon.App.Models.Templates.Studio;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioWorkspaceTests
{
    [Fact]
    public void Opening_and_refreshing_present_an_isolated_draft_without_editing_it()
    {
        var       source    = StudioTestFixtures.Document();
        var       draft     = StudioDraft.FromLibrary(source);
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        Assert.False(workspace.HasDraft);
        Assert.False(workspace.HasUnsavedChanges);

        workspace.OpenDraft(draft);
        workspace.OpenDraft(draft);
        workspace.RefreshDraftState();

        Assert.Same(draft, workspace.ActiveDraft);
        Assert.True(workspace.HasDraft);
        Assert.Equal(source.Name, workspace.DraftDisplayName);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal(0, draft.EditRevision);
        Assert.Equal(source.EntryVersion, draft.SaveTarget!.ExpectedEntryVersion);

        draft.UpdateMetadata(draft.Metadata with { Name = "Studio edit", Description = "Updated description" });
        workspace.RefreshDraftState();
        Assert.Equal("Studio edit", workspace.DraftDisplayName);
        Assert.Equal("Updated description", workspace.DraftDescription);
        Assert.True(workspace.HasUnsavedChanges);
        Assert.Equal("Camera", source.Name);
        Assert.Equal(1, draft.EditRevision);
    }

    [Fact]
    public void An_open_session_cannot_be_replaced_without_explicitly_closing_it()
    {
        var       first     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var       second    = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(first);

        Assert.Throws<InvalidOperationException>(() => workspace.OpenDraft(second));
        Assert.Same(first, workspace.ActiveDraft);
        Assert.False(first.IsClosed);
        Assert.False(second.IsClosed);

        first.Close();
        workspace.OpenDraft(second);
        Assert.Same(second, workspace.ActiveDraft);
        Assert.True(workspace.HasDraft);
    }

    [Fact]
    public void Closed_drafts_are_rejected_and_input_buffers_participate_in_close_protection()
    {
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(draft);
        draft.SetInputBuffer("name", "pending");
        workspace.RefreshDraftState();
        Assert.True(workspace.HasUnsavedChanges);
        Assert.Equal(0, draft.EditRevision);

        draft.Close();
        workspace.RefreshDraftState();
        Assert.False(workspace.HasDraft);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Throws<InvalidOperationException>(() => workspace.OpenDraft(draft));
    }
}
