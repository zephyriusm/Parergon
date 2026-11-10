using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioDraftTests {
    [Fact]
    public void Library_opening_captures_source_baseline_and_independent_working_objects() {
        var document = StudioTestFixtures.Document();
        var first = StudioDraft.FromLibrary(document);
        var second = StudioDraft.FromLibrary(document);

        Assert.NotEqual(first.DraftId, second.DraftId);
        Assert.NotSame(document.CurrentRevision.Snapshot.Definition, first.WorkingDefinition);
        Assert.NotSame(first.WorkingDefinition, second.WorkingDefinition);
        Assert.Equal(document.TemplateId, first.Source.TemplateId);
        Assert.Equal(document.CurrentRevision.ContentRevision, first.Source.ContentRevision);
        Assert.Equal(new StudioSaveTarget(document.TemplateId, document.EntryVersion), first.SaveTarget);
        Assert.False(first.HasUnsavedChanges);
        first.UpdateMetadata(first.Metadata with { Name = "Edited" });
        Assert.True(first.HasUnsavedChanges);
        Assert.False(second.HasUnsavedChanges);
        Assert.Equal("Camera", document.Name);
    }

    [Fact]
    public void New_drafts_are_unbound_and_do_not_reinitialize_published_design_defaults() {
        var document = StudioTestFixtures.Document();
        var draft = StudioDraft.Create(document.CurrentRevision.Snapshot, TemplateEntryMetadata.FromDocument(document));

        Assert.Null(draft.SaveTarget);
        Assert.Null(draft.Baseline);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(draft.DraftId, draft.Source.DraftId);
        Assert.Equal(document.CurrentRevision.Snapshot.ContentHash,
            new TemplateDocumentSerializer().ComputeContentHash(draft.WorkingDefinition, draft.WorkingCapabilities));
    }

    [Fact]
    public void Uppercase_source_hashes_do_not_make_an_unchanged_draft_dirty() {
        var source = StudioTestFixtures.Document();
        source = source with { CurrentRevision = source.CurrentRevision with {
            Snapshot = source.CurrentRevision.Snapshot with { ContentHash = source.CurrentRevision.Snapshot.ContentHash.ToUpperInvariant() },
        } };
        var draft = StudioDraft.FromLibrary(source);
        Assert.False(draft.HasUnsavedChanges);
        draft.UpdateContent(draft.WorkingDefinition, draft.WorkingCapabilities);
        Assert.Equal(0, draft.EditRevision);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Committed_edits_advance_revision_but_input_buffers_only_affect_dirty_state() {
        var document = StudioTestFixtures.Document();
        var draft = StudioDraft.FromLibrary(document);
        draft.UpdateContent(draft.WorkingDefinition, draft.WorkingCapabilities);
        draft.UpdateMetadata(draft.Metadata with { });
        Assert.Equal(0, draft.EditRevision);

        draft.SetInputBuffer("name", "");
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(0, draft.EditRevision);
        draft.RemoveInputBuffer("name");
        Assert.False(draft.HasUnsavedChanges);

        draft.UpdateMetadata(draft.Metadata with { Name = "Later" });
        Assert.Equal(1, draft.EditRevision);
        draft.UpdateMetadata(TemplateEntryMetadata.FromDocument(document));
        Assert.Equal(2, draft.EditRevision);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Incomplete_designs_remain_working_state_and_can_be_repaired() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var original = draft.WorkingDefinition;
        draft.UpdateContent(original with { Canvas = original.Canvas with { PhotoCornerRadius = -1 } }, draft.WorkingCapabilities);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(-1, draft.WorkingDefinition.Canvas.PhotoCornerRadius);
        draft.UpdateContent(original, draft.WorkingCapabilities);
        Assert.False(draft.HasUnsavedChanges);
    }

    [Fact]
    public void Draft_capture_detaches_allowed_values_from_caller_json_documents() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        using (var document = JsonDocument.Parse("\"demo\"")) {
            draft.UpdateContent(draft.WorkingDefinition, draft.WorkingCapabilities with {
                Rules = draft.WorkingCapabilities.Rules.Add(new CapabilityRule {
                    Target = new NodeCapabilityTarget { NodeId = "camera-model" },
                    Property = "text.font.familyId",
                    Mode = CapabilityMode.Editable,
                    AllowedValues = [document.RootElement],
                }),
            });
        }
        Assert.Equal("demo", draft.WorkingCapabilities.Rules[^1].AllowedValues[0].GetString());
    }

    [Fact]
    public void Explicit_binding_changes_and_closure_invalidate_callbacks_without_editing_the_content() {
        var draft = StudioDraft.FromLibrary(StudioTestFixtures.Document());
        var target = draft.SaveTarget;
        draft.RebindSaveTarget(target);
        Assert.Equal(1, draft.BindingGeneration);
        Assert.Equal(0, draft.EditRevision);
        Assert.False(draft.HasUnsavedChanges);
        draft.Close();
        draft.Close();
        Assert.True(draft.IsClosed);
        Assert.Equal(2, draft.BindingGeneration);
        Assert.Throws<ObjectDisposedException>(() => draft.SetInputBuffer("name", "new"));
        Assert.Throws<ObjectDisposedException>(() => draft.UpdateMetadata(draft.Metadata));
    }
}
