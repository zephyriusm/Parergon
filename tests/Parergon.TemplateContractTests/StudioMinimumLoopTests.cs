using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioMinimumLoopTests
{
    internal static StudioWorkspaceViewModel CreateWorkspace(ITemplateLibraryRepository? repository = null)
    {
        repository ??= new ControlledStudioRepository(StudioTestFixtures.Document());
        var serializer = new TemplateDocumentSerializer();
        return new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(serializer), serializer, new LocalizationService("en-US", preferencePath: null));
    }

    [Fact]
    public async Task New_edit_structure_save_close_and_reopen_preserves_the_complete_design()
    {
        var       repository = new ControlledStudioRepository(StudioTestFixtures.Document());
        using var workspace  = CreateWorkspace(repository);
        workspace.NewCommand.Execute(null);
        var originalRoot = workspace.SelectedNode!.NodeId;
        workspace.MetadataName         = "Studio design";
        workspace.MetadataDescription  = "Edited in Studio";
        workspace.NodeEditor!.StackGap = "14.5";
        Assert.True(workspace.TryApplyInputs());
        workspace.AddTextCommand.Execute(null);
        var newTextId = workspace.SelectedNode!.NodeId;
        workspace.ContentEditor!.LiteralText = "Saved structure";
        Assert.True(workspace.TryApplyInputs());
        workspace.MoveUpCommand.Execute(null);
        await workspace.SaveCommand.ExecuteAsync(null);
        var saved = repository.Latest;
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal("Studio design", saved.Name);
        Assert.Equal("Edited in Studio", saved.Description);
        var root = Assert.IsType<ContainerNode>(saved.CurrentRevision.Snapshot.Definition.InfoBars[0].Root);
        Assert.Equal(originalRoot, root.NodeId);
        Assert.Equal(15, Assert.IsType<StackLayout>(root.Layout).Gap);
        // Added at the end of the starting layout's bar, then moved up past its last group.
        var moved = root.Children[^2].Node;
        Assert.Equal(newTextId, moved.NodeId);
        Assert.Equal("Saved structure",
            Assert.IsType<LiteralSegment>(Assert.IsType<TextNode>(moved).Content.Segments[0]).Value);

        workspace.CloseDraftCommand.Execute(null);
        Assert.False(workspace.HasDraft);
        workspace.SelectedLibraryEntry = Assert.Single(workspace.LibraryEntries);
        await workspace.OpenSelectedCommand.ExecuteAsync(null);
        Assert.False(workspace.HasUnsavedChanges);
        Assert.Equal(saved.CurrentRevision.Snapshot.ContentHash,
            new TemplateDocumentSerializer().ComputeContentHash(workspace.ActiveDraft!.WorkingDefinition));
    }

    [Fact]
    public void Invalid_node_input_is_never_partially_applied_and_is_dropped_when_leaving_the_object()
    {
        using var workspace = CreateWorkspace();
        var       draft     = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var original = draft.WorkingDefinition;
        workspace.MetadataName         = "Must stay buffered";
        workspace.NodeEditor!.StackGap = "NaN";
        Assert.False(workspace.TryApplyInputs());
        Assert.Same(original, draft.WorkingDefinition);
        Assert.Equal("Camera", draft.Metadata.Name);
        Assert.Equal(0, draft.EditRevision);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal("NaN", workspace.NodeEditor.StackGap);
        Assert.True(workspace.HasError);
        var child = workspace.RootNodes[0].Children[0].NodeId;
        workspace.SelectedNode = workspace.RootNodes[0].Children[0];
        Assert.Equal(child, workspace.SelectedNode!.NodeId);
        Assert.False(workspace.HasPendingInputs);
        Assert.Same(original, draft.WorkingDefinition);
        Assert.False(workspace.HasUnsavedChanges);
    }

    [Fact]
    public async Task Failed_save_preserves_dirty_working_design_and_published_baseline()
    {
        var       source     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(source) { Failure = new IOException("disk unavailable") };
        using var workspace  = CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(source));
        workspace.NodeEditor!.StackGap = "19";
        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.True(workspace.HasError);
        Assert.True(workspace.HasUnsavedChanges);
        Assert.Equal(source.EntryVersion, workspace.ActiveDraft!.SaveTarget!.ExpectedEntryVersion);
        Assert.Equal(source.CurrentRevision.Snapshot.ContentHash, workspace.ActiveDraft.Baseline!.Snapshot.ContentHash);
        Assert.Equal(19,
            Assert.IsType<StackLayout>(Assert
                .IsType<ContainerNode>(workspace.ActiveDraft.WorkingDefinition.InfoBars[0].Root).Layout).Gap);
        Assert.Same(source, repository.Latest);
    }

    [Fact]
    public async Task Stale_target_conflicts_without_automatic_rebinding_or_discard()
    {
        var       latest     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(latest);
        using var workspace  = CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(latest with { EntryVersion = latest.EntryVersion - 1 }));
        workspace.MetadataDescription = "My change";
        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.Contains("changed in the library", workspace.ErrorMessage);
        Assert.Equal(latest.EntryVersion - 1, workspace.ActiveDraft!.SaveTarget!.ExpectedEntryVersion);
        Assert.Equal("My change", workspace.ActiveDraft.Metadata.Description);
        Assert.True(workspace.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_as_rebinds_and_save_copy_preserves_the_source_session(bool saveCopy)
    {
        var       source     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(source);
        using var workspace  = CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(source));
        var target   = workspace.ActiveDraft!.SaveTarget;
        var baseline = workspace.ActiveDraft.Baseline;
        (saveCopy ? workspace.SaveCopyCommand : workspace.SaveAsCommand).Execute(null);
        workspace.SaveName = "Independent entry";
        Assert.Equal(source.Name, workspace.ActiveDraft.Metadata.Name);
        await workspace.ConfirmNameCommand.ExecuteAsync(null);
        Assert.False(workspace.IsModalOpen);
        Assert.NotEqual(source.TemplateId, repository.Latest.TemplateId);
        if (saveCopy)
        {
            Assert.Equal(target, workspace.ActiveDraft.SaveTarget);
            Assert.Same(baseline, workspace.ActiveDraft.Baseline);
            Assert.Equal(source.Name, workspace.ActiveDraft.Metadata.Name);
        }
        else
        {
            Assert.Equal(repository.Latest.TemplateId, workspace.ActiveDraft.SaveTarget!.TemplateId);
            Assert.Equal("Independent entry", workspace.ActiveDraft.Metadata.Name);
            Assert.False(workspace.HasUnsavedChanges);
        }
    }

    [Fact]
    public async Task Save_as_allows_buffering_during_write_and_applies_against_the_successful_baseline()
    {
        var       source     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(source) { PauseWrites = true };
        using var workspace  = CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(source));
        workspace.SaveAsCommand.Execute(null);
        workspace.SaveName = "Published copy";
        var save = workspace.ConfirmNameCommand.ExecuteAsync(null);
        await repository.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(workspace.IsSaving);
        Assert.True(workspace.CanEdit);
        Assert.False(workspace.CloseDraftCommand.CanExecute(null));
        workspace.NodeEditor!.StackGap = "37";
        Assert.False(workspace.ApplyInputsCommand.CanExecute(null));
        Assert.False(workspace.TryApplyInputs());
        repository.Release.SetResult();
        await save;
        Assert.True(workspace.HasPendingInputs);
        Assert.Equal("37", workspace.NodeEditor.StackGap);
        Assert.Equal("Published copy", workspace.MetadataName);
        Assert.True(workspace.TryApplyInputs());
        Assert.Equal("Published copy", workspace.ActiveDraft!.Metadata.Name);
        Assert.True(workspace.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_preserves_a_name_input_edited_away_and_back_during_the_write()
    {
        var       source     = StudioTestFixtures.Document();
        var       repository = new ControlledStudioRepository(source) { PauseWrites = true };
        using var workspace  = CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(source));
        workspace.SaveAsCommand.Execute(null);
        workspace.SaveName = "Published copy";
        var save = workspace.ConfirmNameCommand.ExecuteAsync(null);
        await repository.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        workspace.MetadataName = "Edited name";
        workspace.MetadataName = source.Name;
        Assert.Equal(source.Name, workspace.ActiveDraft!.InputBuffers["studio.name"]);
        repository.Release.SetResult();
        await save;

        Assert.Equal("Published copy", workspace.ActiveDraft.Metadata.Name);
        Assert.Equal(source.Name, workspace.MetadataName);
        Assert.True(workspace.HasPendingInputs);
        Assert.True(workspace.HasUnsavedChanges);
        Assert.True(workspace.TryApplyInputs());
        Assert.Equal(source.Name, workspace.ActiveDraft.Metadata.Name);
        Assert.Equal("Published copy", workspace.ActiveDraft.Baseline!.Metadata.Name);
        Assert.True(workspace.HasUnsavedChanges);
    }

    [Fact]
    public void New_and_close_require_explicit_discard_of_dirty_drafts()
    {
        using var workspace = CreateWorkspace();
        workspace.NewCommand.Execute(null);
        var draft = workspace.ActiveDraft!;
        workspace.NewCommand.Execute(null);
        Assert.True(workspace.IsDraftChangeConfirmationOpen);
        Assert.Same(draft, workspace.ActiveDraft);
        workspace.CancelDialogCommand.Execute(null);
        Assert.False(draft.IsClosed);
        workspace.CloseDraftCommand.Execute(null);
        workspace.ConfirmDiscardCommand.Execute(null);
        Assert.True(draft.IsClosed);
        Assert.False(workspace.HasDraft);
    }

    [Fact]
    public void Complex_binding_is_preserved_until_an_explicit_conversion_is_applied()
    {
        var source     = StudioTestFixtures.Document();
        var definition = source.CurrentRevision.Snapshot.Definition;
        var bar        = definition.InfoBars[0];
        var root       = (ContainerNode)bar.Root;
        var text       = (TextNode)root.Children[0].Node;
        var complexText = text with
        {
            Content = text.Content with
            {
                Segments =
                [
                    new LiteralSegment { Value  = "Camera:" },
                    new MetadataBinding { Field = "camera.model" },
                ]
            }
        };
        definition = definition with
        {
            InfoBars =
            [
                bar with { Root = root with { Children = [root.Children[0] with { Node = complexText }], } }
            ]
        };
        var serializer = new TemplateDocumentSerializer();
        var draft = StudioDraft.Create(serializer.CreateSnapshot(definition),
            TemplateEntryMetadata.FromDocument(source));
        using var workspace = CreateWorkspace();
        workspace.OpenDraft(draft);
        workspace.SelectedNode = workspace.RootNodes[0].Children[0];
        // Two pieces of content are two chips; changing something else leaves them as they are.
        Assert.Equal(2, workspace.ContentEditor!.TextChips.Count);
        workspace.NodeEditor!.Enabled = false;
        Assert.True(workspace.TryApplyInputs());
        var unchanged = (TextNode)((ContainerNode)draft.WorkingDefinition.InfoBars[0].Root).Children[0].Node;
        Assert.Equal(2, unchanged.Content.Segments.Length);
        workspace.ContentEditor!.MetadataField = "lens.model";
        Assert.True(workspace.TryApplyInputs());
        var converted = (TextNode)((ContainerNode)draft.WorkingDefinition.InfoBars[0].Root).Children[0].Node;
        Assert.Equal("lens.model", Assert.IsType<MetadataBinding>(Assert.Single(converted.Content.Segments)).Field);
    }
}
