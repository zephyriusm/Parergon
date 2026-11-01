using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateEditSessionTests {
    [Fact]
    public void Saved_overrides_are_clean_until_the_working_configuration_changes() {
        var saved = CreateOverrides("saved");
        var session = CreateSession(saved);

        Assert.False(session.HasUnsavedChanges);
        session.UpdateWorkingOverrides(CreateOverrides("edited"));
        Assert.True(session.HasUnsavedChanges);
        Assert.Equal("saved", ReadText(session.SavedOverrides));

        session.UpdateWorkingOverrides(CreateOverrides("saved"));
        Assert.False(session.HasUnsavedChanges);
    }

    [Fact]
    public void Saved_and_working_configurations_are_isolated_from_inputs_and_getters() {
        var saved = CreateOverrides("saved");
        var session = CreateSession(saved);
        saved.InfoBars[0].Items[0].ContentOverride!.Segments.Clear();
        saved.InfoBars.Clear();
        session.SavedOverrides.InfoBars.Clear();
        session.WorkingOverrides.InfoBars[0].Items[0].ContentOverride!.Segments.Clear();

        Assert.Equal("saved", ReadText(session.SavedOverrides));
        Assert.Equal("saved", ReadText(session.WorkingOverrides));
        Assert.False(session.HasUnsavedChanges);

        var working = CreateOverrides("edited");
        session.UpdateWorkingOverrides(working);
        working.InfoBars[0].DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None);
        working.InfoBars.Clear();

        Assert.Equal("edited", ReadText(session.WorkingOverrides));
        Assert.Null(session.WorkingOverrides.InfoBars[0].DefaultSeparatorOverride);
    }

    [Fact]
    public void Entries_with_the_same_preset_keep_independent_working_state() {
        var first = CreateSession(CreateOverrides("first"), "child-1");
        var second = CreateSession(CreateOverrides("second"), "child-2");
        first.UpdateWorkingOverrides(CreateOverrides("edited"));

        Assert.Equal(first.PresetId, second.PresetId);
        Assert.NotEqual(first.EntryId, second.EntryId);
        Assert.Equal("second", ReadText(second.WorkingOverrides));
        Assert.False(second.HasUnsavedChanges);
    }

    [Fact]
    public void Content_draft_is_isolated_and_restore_keeps_editor_selection() {
        var session = CreateSession(CreateOverrides("saved"));
        var draft = CreateDraft();
        var target = draft.InfoBars[0].Slots[0].Target;
        session.StoreContentEditorState(new ContentEditorSessionState {
            Draft = draft,
            SelectedTarget = target,
            IsTextStyleEditorOpen = true,
            Error = "invalid content",
        });
        draft.InfoBars[0].Slots[0].Content.Segments.Clear();
        draft.InfoBars.Clear();
        session.ContentDraft!.InfoBars.Clear();
        session.ContentEditorState.Draft!.InfoBars[0].Slots.Clear();

        Assert.Single(session.ContentDraft!.InfoBars[0].Slots[0].Content.Segments);
        Assert.True(session.HasUnsavedChanges);
        Assert.Throws<InvalidOperationException>(session.AcceptSavedOverrides);
        Assert.Equal("saved", ReadText(session.SavedOverrides));

        session.UpdateWorkingOverrides(CreateOverrides("edited"));
        session.RestoreSavedOverrides();

        Assert.False(session.HasUnsavedChanges);
        Assert.Null(session.ContentDraft);
        Assert.Null(session.ContentEditorState.Error);
        Assert.Equal(target, session.ContentEditorState.SelectedTarget);
        Assert.True(session.ContentEditorState.IsTextStyleEditorOpen);
        Assert.Equal("saved", ReadText(session.WorkingOverrides));
    }

    [Fact]
    public void Accept_updates_only_the_in_memory_baseline_after_draft_is_resolved() {
        var session = CreateSession(CreateOverrides("saved"));
        session.UpdateWorkingOverrides(CreateOverrides("edited"));
        session.StoreContentEditorState(new ContentEditorSessionState {
            SelectedTarget = new WatermarkPropertyTarget("bar", "text"),
            IsTextStyleEditorOpen = true,
        });

        session.AcceptSavedOverrides();

        Assert.False(session.HasUnsavedChanges);
        Assert.Equal("edited", ReadText(session.SavedOverrides));
        session.UpdateWorkingOverrides(CreateOverrides("another edit"));
        session.RestoreSavedOverrides();
        Assert.Equal("edited", ReadText(session.WorkingOverrides));
    }

    [Fact]
    public void Capability_collections_and_default_content_are_isolated() {
        var fields = new List<string> { "camera.model" };
        var defaultContent = new TextContent {
            Segments = [new LiteralText { Priority = 1, Value = "default" }],
        };
        var capabilities = new ResolvedCapabilitySet([
            new ResolvedCapability {
                PropertyKey = new InfoBarPositionKey(),
                Mode = CapabilityMode.Editable,
                AllowedMetadataFields = fields,
                Target = new WatermarkCapabilityTarget {
                    Kind = CapabilityTargetKind.InfoBarItem,
                    DefaultContent = defaultContent,
                },
            },
        ]);
        var session = new TemplateEditSession("entry", "preset", "Name", LoadClassic(), capabilities);
        fields.Clear();
        defaultContent.Segments.Clear();
        session.Capabilities[0].Target!.DefaultContent!.Segments.Clear();

        Assert.Single(session.Capabilities[0].AllowedMetadataFields!);
        Assert.Single(session.Capabilities[0].Target!.DefaultContent!.Segments);
    }

    private static TemplateEditSession CreateSession(
        RuntimeTemplateOverrides? saved = null,
        string entryId = "child") {
        return new TemplateEditSession(
            entryId,
            "classic_camera",
            entryId,
            LoadClassic(),
            ResolvedCapabilitySet.Empty,
            saved);
    }

    private static RuntimeTemplateOverrides CreateOverrides(string text) {
        return new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bar",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "text",
                    ContentOverride = new TextContent {
                        Segments = [new LiteralText { Priority = 1, Value = text }],
                    },
                }],
            }],
        };
    }

    private static ContentSectionDraft CreateDraft() {
        return new ContentSectionDraft {
            InfoBars = [new ContentInfoBarDraft {
                InfoBarId = "bar",
                DisplayName = "Bar",
                DefaultSeparator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
                Slots = [new ContentSlotDraft {
                    Target = new WatermarkPropertyTarget("bar", "text"),
                    Content = new TextContent {
                        Segments = [new LiteralText { Priority = 1, Value = "draft" }],
                    },
                    Mode = ContentMode.Custom,
                    Separator = new SeparatorOverride(SeparatorOverrideMode.None),
                    IsActive = true,
                }],
            }],
        };
    }

    private static string ReadText(RuntimeTemplateOverrides overrides) {
        return Assert.IsType<LiteralText>(overrides.InfoBars[0].Items[0].ContentOverride!.Segments[0]).Value;
    }

    private static WatermarkTemplate LoadClassic() {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json");
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator()).Load(path);
    }
}
