using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioFeedbackTests {
    [Fact]
    public async Task Status_distinguishes_buffered_input_applied_edits_and_the_saved_baseline() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        Assert.Equal("No template open", workspace.DraftStateText);
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        Assert.Equal("All changes saved", workspace.DraftStateText);
        var updates = new List<string?>();
        workspace.PropertyChanged += (_, args) => updates.Add(args.PropertyName);

        workspace.NodeEditor!.StackGap = "31";
        Assert.Equal("Updating preview…", workspace.DraftStateText);
        Assert.Contains("last valid design", workspace.DraftStateHint);
        Assert.Equal(0, draft.EditRevision);
        Assert.Contains(nameof(StudioWorkspaceViewModel.DraftStateText), updates);
        Assert.Contains(nameof(StudioWorkspaceViewModel.DraftStateHint), updates);
        Assert.True(workspace.TryApplyInputs());
        Assert.Equal("Unsaved changes", workspace.DraftStateText);
        Assert.Equal(1, draft.EditRevision);

        await workspace.SaveCommand.ExecuteAsync(null);
        Assert.Equal("All changes saved", workspace.DraftStateText);
        Assert.False(workspace.HasUnsavedChanges);
    }

    [Fact]
    public void Builtin_and_new_drafts_describe_their_distinct_save_destinations() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        workspace.OpenDraft(StudioDraft.FromLibrary(StudioTestFixtures.Document(builtIn: true)));
        Assert.Equal("Built-in template", workspace.DraftStateText);
        Assert.Contains("personal copy", workspace.DraftStateHint);
        workspace.CloseDraftCommand.Execute(null);
        workspace.NewCommand.Execute(null);
        Assert.Equal("Unsaved changes", workspace.DraftStateText);
        Assert.Contains("new user template", workspace.DraftStateHint);
    }

    [Fact]
    public async Task Saving_reports_newer_pending_input_without_claiming_it_was_saved() {
        var document = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(document) { PauseWrites = true };
        using var workspace = StudioMinimumLoopTests.CreateWorkspace(repository);
        workspace.OpenDraft(StudioDraft.FromLibrary(document));
        var saving = workspace.SaveCommand.ExecuteAsync(null);
        await repository.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Saving…", workspace.DraftStateText);
        workspace.MetadataDescription = "Input after the save capture";
        Assert.Equal("Saving…", workspace.DraftStateText);
        Assert.Contains("remain pending", workspace.DraftStateHint);
        repository.Release.SetResult();
        await saving;
        // Input typed during the save is published by the live edit that follows it.
        Assert.Equal("Updating preview…", workspace.DraftStateText);
        Assert.Equal(document.Description, repository.Latest.Description);
        Assert.Equal("Input after the save capture", workspace.MetadataDescription);
        await workspace.LiveApplyWork;
        Assert.False(workspace.HasPendingInputs);
        Assert.Equal("Input after the save capture", workspace.ActiveDraft!.Metadata.Description);
        Assert.Equal("Unsaved changes", workspace.DraftStateText);
    }

    [Fact]
    public void Basic_input_errors_reveal_the_field_and_discard_removes_stale_navigation() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var focus = new List<string>();
        workspace.ErrorFocusRequested += focus.Add;
        workspace.MetadataName = " ";
        Assert.False(workspace.TryApplyInputs());
        Assert.True(workspace.CanLocateError);
        Assert.Equal("StudioTemplateNameInput", Assert.Single(focus));
        workspace.LocateErrorCommand.Execute(null);
        Assert.Equal(2, focus.Count);
        Assert.Equal(0, draft.EditRevision);
        Assert.Equal(" ", workspace.MetadataName);

        workspace.MetadataName = "Camera";
        Assert.False(workspace.CanLocateError);
        workspace.NodeEditor!.StackGap = "unfinished";
        Assert.False(workspace.TryApplyInputs());
        Assert.Equal("StudioStackGapInput", focus[^1]);
        Assert.True(workspace.CanLocateError);
        Assert.Equal("unfinished", workspace.NodeEditor.StackGap);
        workspace.DiscardInputsCommand.Execute(null);
        Assert.False(workspace.HasError);
        Assert.False(workspace.CanLocateError);
        Assert.False(workspace.LocateErrorCommand.CanExecute(null));
        Assert.False(workspace.HasPendingInputs);
        Assert.Equal(0, draft.EditRevision);
    }

    [Fact]
    public void Whole_layout_errors_point_at_their_field_without_committing_input() {
        using var workspace = StudioMinimumLoopTests.CreateWorkspace();
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        workspace.OpenDraft(draft);
        var focus = new List<string>();
        workspace.ErrorFocusRequested += focus.Add;
        workspace.SelectCanvasCommand.Execute(null);
        var layout = workspace.LayoutPanel!;
        layout.PhotoRadius = "NaN";
        Assert.False(workspace.TryApplyInputs());
        Assert.True(workspace.CanLocateError);
        Assert.Equal("StudioPhotoRadiusInput", focus.Last());
        Assert.Equal("NaN", workspace.LayoutPanel!.PhotoRadius);
        Assert.Equal(0, draft.EditRevision);

        workspace.LayoutPanel.PhotoRadius = "-1";
        Assert.False(workspace.CanLocateError);
        Assert.False(workspace.TryApplyInputs());
        Assert.True(workspace.CanLocateError);
        Assert.Equal("-1", workspace.LayoutPanel.PhotoRadius);
        Assert.Equal(0, draft.EditRevision);
        Assert.Equal(0, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        workspace.ReportGalleryApplyFailure("Unmapped resource error");
        Assert.False(workspace.CanLocateError);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("")]
    public async Task Preview_ppi_errors_have_separate_navigation_and_never_change_the_draft(string ppi) {
        var document = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(document);
        var serializer = new TemplateDocumentSerializer();
        var previews = new MissingPpiPreviews();
        using var workspace = new StudioWorkspaceViewModel(repository, new StudioSaveService(repository),
            new StudioDraftFactory(serializer, new ApplicationConfigurationService(null, null)),
            new StudioStructureEditor(serializer), serializer, new LocalizationService("en-US", preferencePath: null),
            previews);
        var draft = StudioDraft.FromLibrary(document);
        workspace.OpenDraft(draft);
        var focus = new List<string>();
        workspace.ErrorFocusRequested += focus.Add;
        workspace.PreviewPpiText = ppi;
        await workspace.SetPreviewPhotoAsync("preview.jpg", TestContext.Current.CancellationToken);
        Assert.True(workspace.HasPreviewError);
        Assert.True(workspace.CanLocatePreviewError);
        Assert.Equal(ppi.Length == 0 ? 1 : 0, previews.Calls);
        Assert.False(workspace.HasError);
        Assert.False(workspace.CanLocateError);
        workspace.LocatePreviewErrorCommand.Execute(null);
        Assert.Equal("StudioPreviewPpiInput", Assert.Single(focus));
        Assert.False(draft.HasUnsavedChanges);
        Assert.Equal(0, draft.EditRevision);
        workspace.NodeEditor!.StackGap = "unfinished";
        Assert.False(workspace.TryApplyInputs());
        Assert.True(workspace.CanLocatePreviewError);
        Assert.True(workspace.CanLocateError);
    }

    private sealed class MissingPpiPreviews : ITemplatePreviewService {
        public int Calls { get; private set; }
        public Task<TemplatePreviewResult> RenderAsync(TemplateSnapshot snapshot, string photoPath, double? outputPpi = null,
            int previewLongEdge = 1280, CancellationToken cancellationToken = default) {
            Calls++;
            return Task.FromException<TemplatePreviewResult>(new ContainerLayoutException("text.fontSize",
                "A participating pt font size requires an explicit output PPI."));
        }
    }
}
