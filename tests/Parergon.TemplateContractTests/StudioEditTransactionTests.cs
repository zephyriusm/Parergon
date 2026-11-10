using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioEditTransactionTests {
    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public void Content_capabilities_and_metadata_commit_as_one_undoable_revision() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var baseline = draft.Baseline;
        var capture = draft.CaptureEdit("camera-model");
        draft.SetInputBuffer("studio.name", "Changed");
        capture = draft.CaptureEdit("camera-model");
        Assert.True(draft.CommitEdit(capture, capture.Definition with {
            Canvas = capture.Definition.Canvas with { PhotoCornerRadius = 9 },
        }, capture.Capabilities with { Rules = [] }, capture.Metadata with { Name = "Changed" }, "camera-model"));

        Assert.Equal(1, draft.EditRevision);
        Assert.Empty(draft.InputBuffers);
        Assert.Empty(draft.WorkingCapabilities.Rules);
        Assert.Equal("Changed", draft.Metadata.Name);
        Assert.True(draft.CanUndo);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal("camera-model", draft.Undo()!.SelectedNodeId);
        Assert.Equal(2, draft.EditRevision);
        Assert.Equal(capture.Definition.Canvas.PhotoCornerRadius, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        Assert.Equal(capture.Capabilities.Rules.Length, draft.WorkingCapabilities.Rules.Length);
        Assert.Equal(capture.Metadata.Name, draft.Metadata.Name);
        Assert.Same(baseline, draft.Baseline);
        Assert.False(draft.HasUnsavedChanges);
        Assert.Equal("camera-model", draft.Redo()!.SelectedNodeId);
        Assert.Equal(3, draft.EditRevision);
        Assert.Equal("Changed", draft.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Failed_joint_validation_preserves_inputs_content_and_existing_history() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        EditRadius(draft, 4);
        draft.SetInputBuffer("studio.name", "");
        var capture = draft.CaptureEdit();
        var hash = _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities);
        Assert.Throws<JsonException>(() => draft.CommitEdit(capture,
            capture.Definition with { Canvas = capture.Definition.Canvas with { PhotoCornerRadius = 8 } },
            capture.Capabilities, capture.Metadata with { Name = "" }));
        Assert.Throws<JsonException>(() => draft.CommitEdit(capture, capture.Definition with { Canvas = capture.Definition.Canvas with { PhotoCornerRadius = -1 } },
            capture.Capabilities, capture.Metadata with { Name = "Valid" }));
        Assert.Equal(1, draft.EditRevision);
        Assert.Equal("", draft.InputBuffers["studio.name"]);
        Assert.Equal(hash, _serializer.ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
        Assert.False(draft.CanUndo);
        Assert.Throws<InvalidOperationException>(() => draft.Undo());
        draft.RemoveInputBuffer("studio.name");
        Assert.NotNull(draft.Undo());
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Captures_reject_other_drafts_edits_input_round_trips_and_rebound_targets() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var capture = draft.CaptureEdit();
        var other = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        Assert.Throws<InvalidOperationException>(() => Commit(other, capture));
        EditRadius(draft, 3);
        Assert.Throws<InvalidOperationException>(() => Commit(draft, capture));
        capture = draft.CaptureEdit();
        draft.SetInputBuffer("field", "a");
        draft.RemoveInputBuffer("field");
        Assert.Throws<InvalidOperationException>(() => Commit(draft, capture));
        capture = draft.CaptureEdit();
        draft.RebindSaveTarget(draft.SaveTarget);
        Assert.Throws<InvalidOperationException>(() => Commit(draft, capture));
        Assert.Equal(1, draft.EditRevision);
        Assert.Equal(3, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
    }

    [Fact]
    public void No_op_clears_only_captured_inputs_and_preserves_redo_and_revision() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        EditRadius(draft, 3);
        draft.Undo();
        draft.SetInputBuffer("field", "unchanged");
        var capture = draft.CaptureEdit();
        Assert.False(Commit(draft, capture));
        Assert.Empty(draft.InputBuffers);
        Assert.Equal(2, draft.EditRevision);
        Assert.True(draft.CanRedo);
        draft.Redo();
        Assert.Equal(3, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
    }

    [Fact]
    public void New_edit_after_undo_replaces_redo_branch_and_direct_mutation_invalidates_history() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        EditRadius(draft, 3);
        EditRadius(draft, 6);
        draft.Undo();
        EditRadius(draft, 9);
        Assert.False(draft.CanRedo);
        Assert.Null(draft.Redo());
        draft.Undo();
        Assert.Equal(3, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        draft.UpdateMetadata(draft.Metadata with { Description = "External edit" });
        Assert.False(draft.CanUndo);
        Assert.False(draft.CanRedo);
    }

    [Fact]
    public async Task Undo_and_redo_compare_with_latest_saved_baseline_without_reverting_save_target() {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source);
        var save = new StudioSaveService(repository);
        var draft = StudioDraft.FromLibrary(source);
        EditRadius(draft, 3);
        await save.SaveAsync(draft, TestContext.Current.CancellationToken);
        var baseline = draft.Baseline;
        var target = draft.SaveTarget;
        Assert.False(draft.HasUnsavedChanges);
        draft.Undo();
        Assert.True(draft.HasUnsavedChanges);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        draft.Redo();
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_as_adopted_name_is_preserved_when_undoing_a_content_only_command() {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source);
        var draft = StudioDraft.FromLibrary(source);
        EditRadius(draft, 3);
        await new StudioSaveService(repository).SaveAsAsync(draft, "Adopted name", TestContext.Current.CancellationToken);
        var target = draft.SaveTarget;
        draft.Undo();
        Assert.Equal("Adopted name", draft.Metadata.Name);
        Assert.Equal(target, draft.SaveTarget);
        Assert.True(draft.HasUnsavedChanges);
        draft.Redo();
        Assert.Equal("Adopted name", draft.Metadata.Name);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Metadata_undo_during_a_save_counts_as_a_newer_edit_for_callback_merging() {
        var source = StudioTestFixtures.Document();
        var repository = new ControlledStudioRepository(source) { PauseWrites = true };
        var draft = StudioDraft.FromLibrary(source);
        var capture = draft.CaptureEdit();
        draft.CommitEdit(capture, capture.Definition, capture.Capabilities, capture.Metadata with { Name = "Edited" });
        var saving = new StudioSaveService(repository).SaveAsAsync(draft, "Saved copy", TestContext.Current.CancellationToken);
        await repository.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        draft.Undo();
        repository.Release.SetResult();
        await saving;
        Assert.Equal(source.Name, draft.Metadata.Name);
        Assert.Equal("Saved copy", draft.Baseline!.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Closed_sessions_release_history_and_reject_commands() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        EditRadius(draft, 3);
        var capture = draft.CaptureEdit();
        draft.Close();
        Assert.False(draft.CanUndo);
        Assert.False(draft.CanRedo);
        Assert.Throws<ObjectDisposedException>(() => draft.CaptureEdit());
        Assert.Throws<ObjectDisposedException>(() => Commit(draft, capture));
        Assert.Throws<ObjectDisposedException>(() => draft.Undo());
    }

    [Fact]
    public void Studio_can_change_gallery_readonly_policy_and_detaches_allowed_values() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var capture = draft.CaptureEdit();
        using (var json = JsonDocument.Parse("false")) {
            var capabilities = capture.Capabilities with { Rules = [new CapabilityRule {
                Target = new NodeCapabilityTarget { NodeId = "camera-model" }, Property = "node.enabled",
                Mode = CapabilityMode.Readonly, AllowedValues = [json.RootElement],
            }] };
            draft.CommitEdit(capture, capture.Definition, capabilities, capture.Metadata);
        }
        Assert.False(draft.WorkingCapabilities.Rules[0].AllowedValues[0].GetBoolean());
        draft.Undo();
        draft.Redo();
        Assert.False(draft.WorkingCapabilities.Rules[0].AllowedValues[0].GetBoolean());
    }

    [Fact]
    public async Task Successful_save_invalidates_an_older_metadata_capture_even_without_a_rebind() {
        var source = StudioTestFixtures.Document();
        var draft = StudioDraft.FromLibrary(source);
        EditRadius(draft, 3);
        var capture = draft.CaptureEdit();
        await new StudioSaveService(new ControlledStudioRepository(source)).SaveAsync(draft, TestContext.Current.CancellationToken);
        Assert.Throws<InvalidOperationException>(() => Commit(draft, capture));
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Metadata_history_round_trips_the_actual_name_adopted_by_save_as() {
        var source = StudioTestFixtures.Document();
        var draft = StudioDraft.FromLibrary(source);
        var capture = draft.CaptureEdit();
        draft.CommitEdit(capture, capture.Definition, capture.Capabilities, capture.Metadata with { Name = "Edited" });
        Assert.Same(capture.Definition, draft.WorkingDefinition);
        Assert.Same(capture.Capabilities, draft.WorkingCapabilities);
        await new StudioSaveService(new ControlledStudioRepository(source)).SaveAsAsync(draft, "Saved name", TestContext.Current.CancellationToken);
        draft.Undo();
        Assert.Equal(source.Name, draft.Metadata.Name);
        draft.Redo();
        Assert.Equal("Saved name", draft.Metadata.Name);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public async Task Saving_between_undo_and_redo_preserves_that_boundary_in_both_directions() {
        var source = StudioTestFixtures.Document();
        var draft = StudioDraft.FromLibrary(source);
        var capture = draft.CaptureEdit();
        draft.CommitEdit(capture, capture.Definition, capture.Capabilities, capture.Metadata with { Name = "Edited" });
        draft.Undo();
        await new StudioSaveService(new ControlledStudioRepository(source)).SaveAsAsync(draft, "Saved name", TestContext.Current.CancellationToken);
        draft.Redo();
        Assert.Equal("Edited", draft.Metadata.Name);
        Assert.True(draft.HasUnsavedChanges);
        draft.Undo();
        Assert.Equal("Saved name", draft.Metadata.Name);
        Assert.False(draft.HasUnsavedChanges);
    }

    private static bool Commit(StudioDraft draft, StudioEditCapture capture) =>
        draft.CommitEdit(capture, capture.Definition, capture.Capabilities, capture.Metadata);

    private static void EditRadius(StudioDraft draft, double radius) {
        var capture = draft.CaptureEdit();
        draft.CommitEdit(capture, capture.Definition with { Canvas = capture.Definition.Canvas with { PhotoCornerRadius = radius } },
            capture.Capabilities, capture.Metadata);
    }
}
