using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioSaveServiceTests
{
    [Fact]
    public async Task Save_accepts_the_written_baseline_and_entry_version()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source);
        var service    = new StudioSaveService(repository);
        draft.UpdateMetadata(draft.Metadata with { Description = "Updated" });

        var result = await service.SaveAsync(draft, TestContext.Current.CancellationToken);

        Assert.True(result.BaselineAccepted);
        Assert.Equal(source.TemplateId, draft.SaveTarget!.TemplateId);
        Assert.Equal(result.Document.EntryVersion, draft.SaveTarget.ExpectedEntryVersion);
        Assert.Equal(result.Document.CurrentRevision.Snapshot.ContentHash, draft.Baseline!.Snapshot.ContentHash);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_rebinds_to_a_new_identity_and_uses_direct_source_provenance()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source);
        var result =
            await new StudioSaveService(repository).SaveAsAsync(draft, "New name",
                TestContext.Current.CancellationToken);

        Assert.NotEqual(source.TemplateId, result.Document.TemplateId);
        Assert.Equal(result.Document.TemplateId, draft.SaveTarget!.TemplateId);
        Assert.Equal("New name", draft.Metadata.Name);
        Assert.Equal(source.TemplateId, draft.Metadata.Origin!.TemplateId);
        Assert.Equal(source.CurrentRevision.ContentRevision, draft.Metadata.Origin.ContentRevision);
        Assert.Equal(source.PreviewSample, draft.Metadata.PreviewSample);
        Assert.Equal(1, result.Document.CurrentRevision.ContentRevision);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_merges_metadata_by_field_and_preserves_newer_content_and_input()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var save = new StudioSaveService(repository).SaveAsAsync(draft, "Written name",
            TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        draft.UpdateMetadata(draft.Metadata with { Description = "Newer description", PreviewSample = "portrait" });
        draft.UpdateContent(draft.WorkingDefinition with
        {
            Canvas = draft.WorkingDefinition.Canvas with { PhotoCornerRadius = 9 },
        });
        draft.SetInputBuffer("text", "pending");
        repository.Release.SetResult();

        var result = await save;

        Assert.True(result.BaselineAccepted);
        Assert.Equal("Written name", draft.Metadata.Name);
        Assert.Equal("Newer description", draft.Metadata.Description);
        Assert.Equal("portrait", draft.Metadata.PreviewSample);
        Assert.Equal(source.TemplateId, draft.Metadata.Origin!.TemplateId);
        Assert.Equal(source.Description, result.Document.Description);
        Assert.Equal(source.PreviewSample, result.Document.PreviewSample);
        Assert.Equal(0, result.Document.CurrentRevision.Snapshot.Definition.Canvas.PhotoCornerRadius);
        Assert.Equal(9, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        Assert.Equal("pending", draft.InputBuffers["text"]);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_preserves_a_name_edited_while_writing()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var save = new StudioSaveService(repository).SaveAsAsync(draft, "Written name",
            TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        draft.UpdateMetadata(draft.Metadata with { Name = "Newer name" });
        repository.Release.SetResult();
        var result = await save;

        Assert.Equal("Written name", result.Document.Name);
        Assert.Equal("Written name", draft.Baseline!.Metadata.Name);
        Assert.Equal("Newer name", draft.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_preserves_metadata_edited_away_and_back_during_the_write()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var save = new StudioSaveService(repository).SaveAsAsync(draft, "Written name",
            TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        draft.UpdateMetadata(draft.Metadata with { Name = "Intermediate" });
        draft.UpdateMetadata(draft.Metadata with { Name = source.Name });
        repository.Release.SetResult();

        var result = await save;

        Assert.Equal("Written name", result.Document.Name);
        Assert.Equal("Written name", draft.Baseline!.Metadata.Name);
        Assert.Equal(source.Name, draft.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_copy_leaves_source_baseline_binding_metadata_and_dirty_state_untouched()
    {
        var source = StudioTestFixtures.Document();
        var draft  = StudioDraft.FromLibrary(source);
        draft.UpdateMetadata(draft.Metadata with { Name = "Working name" });
        var baseline   = draft.Baseline;
        var target     = draft.SaveTarget;
        var metadata   = draft.Metadata;
        var generation = draft.BindingGeneration;
        var revision   = draft.EditRevision;
        var repository = new ControlledStudioRepository(source);

        var result =
            await new StudioSaveService(repository).SaveCopyAsync(draft, "Copy", TestContext.Current.CancellationToken);

        Assert.False(result.BaselineAccepted);
        Assert.NotEqual(source.TemplateId, result.Document.TemplateId);
        Assert.Same(baseline, draft.Baseline);
        Assert.Same(metadata, draft.Metadata);
        Assert.Equal(target, draft.SaveTarget);
        Assert.Equal(generation, draft.BindingGeneration);
        Assert.Equal(revision, draft.EditRevision);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_or_conflicting_writes_keep_the_source_session(bool conflict)
    {
        var source = StudioTestFixtures.Document();
        var draft  = StudioDraft.FromLibrary(source);
        draft.UpdateMetadata(draft.Metadata with { Name = "Working" });
        var baseline = draft.Baseline;
        var target   = draft.SaveTarget;
        Exception failure = conflict
            ? new TemplateLibraryConflictException(source.TemplateId, 7, source)
            : new IOException("Injected write failure");
        var repository = new ControlledStudioRepository(source) { Failure = failure };

        var exception = await Record.ExceptionAsync(() =>
            new StudioSaveService(repository).SaveAsync(draft, TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        Assert.Equal("Working", draft.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closed_or_rebound_sessions_do_not_accept_a_successful_late_callback(bool close)
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var baseline   = draft.Baseline;
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var save = new StudioSaveService(repository).SaveAsAsync(draft, "Written",
            TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        if (close)
        {
            draft.Close();
        }
        else
        {
            draft.RebindSaveTarget(new StudioSaveTarget("e8f5110eac924d6da834de3af1cae311", 19));
        }

        var target = draft.SaveTarget;
        repository.Release.SetResult();

        var result = await save;

        Assert.False(result.BaselineAccepted);
        Assert.Equal("Written", result.Document.Name);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        Assert.Equal("Camera", draft.Metadata.Name);
    }

    [Fact]
    public async Task Queued_commands_never_silently_write_to_a_new_save_as_target()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var service    = new StudioSaveService(repository);
        var first      = service.SaveAsAsync(draft, "New identity", TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var second = service.SaveAsync(draft, TestContext.Current.CancellationToken);
        Assert.Equal(1, repository.Calls);
        repository.Release.SetResult();
        var written = await first;

        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.Equal(1, repository.Calls);
        Assert.Equal(written.Document.TemplateId, draft.SaveTarget!.TemplateId);
    }

    [Fact]
    public async Task Canceling_a_queued_save_never_starts_another_repository_write()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var service    = new StudioSaveService(repository);
        var first      = service.SaveAsync(draft, TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        var       second       = service.SaveAsync(draft, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.Equal(1, repository.Calls);
        repository.Release.SetResult();
        Assert.True((await first).BaselineAccepted);
    }

    [Fact]
    public async Task Cancellation_before_commit_keeps_baseline_and_after_commit_still_returns_success()
    {
        var       source = StudioTestFixtures.Document();
        var       draft = StudioDraft.FromLibrary(source);
        var       baseline = draft.Baseline;
        using var cancelBefore = new CancellationTokenSource();
        var       beforeRepository = new ControlledStudioRepository(source) { PauseWrites = true };
        var       before = new StudioSaveService(beforeRepository).SaveAsAsync(draft, "Cancelled", cancelBefore.Token);
        await beforeRepository.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        cancelBefore.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => before);
        Assert.Same(baseline, draft.Baseline);

        using var cancelAfter = new CancellationTokenSource();
        var afterRepository = new ControlledStudioRepository(source) { AfterCommit = cancelAfter.Cancel };
        var after = await new StudioSaveService(afterRepository).SaveAsAsync(draft, "Committed", cancelAfter.Token);
        Assert.True(cancelAfter.IsCancellationRequested);
        Assert.True(after.BaselineAccepted);
        Assert.Equal("Committed", draft.Metadata.Name);
    }

    [Fact]
    public async Task Invalid_designs_and_uncommitted_inputs_block_repository_writes()
    {
        var source     = StudioTestFixtures.Document();
        var draft      = StudioDraft.FromLibrary(source);
        var repository = new ControlledStudioRepository(source);
        var service    = new StudioSaveService(repository);
        draft.SetInputBuffer("fontSize", "2.");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAsync(draft, TestContext.Current.CancellationToken));
        draft.RemoveInputBuffer("fontSize");
        draft.UpdateContent(draft.WorkingDefinition with
        {
            Canvas = draft.WorkingDefinition.Canvas with { PhotoCornerRadius = -1 }
        });
        await Assert.ThrowsAsync<JsonException>(() => service.SaveAsync(draft, TestContext.Current.CancellationToken));
        Assert.Equal(0, repository.Calls);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task New_drafts_create_an_entry_and_built_in_drafts_require_save_as()
    {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source);
        var service = new StudioSaveService(repository);
        var fresh = StudioDraft.Create(source.CurrentRevision.Snapshot, TemplateEntryMetadata.FromDocument(source));
        var result = await service.SaveAsync(fresh, TestContext.Current.CancellationToken);
        Assert.NotEqual(source.TemplateId, result.Document.TemplateId);
        Assert.True(result.BaselineAccepted);
        Assert.False(fresh.HasUnsavedChanges);

        var builtIn = StudioDraft.FromLibrary(StudioTestFixtures.Document(builtIn: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAsync(builtIn, TestContext.Current.CancellationToken));
        var copied = await service.SaveAsAsync(builtIn, "User copy", TestContext.Current.CancellationToken);
        Assert.Equal(TemplateSourceKind.User, copied.Document.Source);
        Assert.Equal("builtin.classic-camera", copied.Document.Origin!.TemplateId);
        Assert.False(builtIn.HasUnsavedChanges);
    }
}
