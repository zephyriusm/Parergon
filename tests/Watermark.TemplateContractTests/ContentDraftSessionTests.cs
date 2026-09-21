using Watermark.App.Models.Templates;
using Watermark.App.Models.WatermarkEditing;
using Watermark.App.Services.Fonts;
using Watermark.App.Services.Templates;
using Watermark.App.ViewModels;
using Xunit;

namespace Watermark.TemplateContractTests;

public sealed class ContentDraftSessionTests {
    [Fact]
    public void Switching_entries_restores_invalid_drafts_and_errors_without_applying_them() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        var applyCount = 0;
        using var editor = new ContentSectionEditorViewModel(
            _ => {
                applyCount++;
                return ContentSectionEditResult.ValidationFailed(
                    "Invalid date format",
                    new WatermarkPropertyTarget("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shoot-time"));
            },
            () => throw new InvalidOperationException("Restore must not discard the draft."));
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var group = Assert.Single(editor.InfoBars);
        var primary = group.Slots.Single(slot => slot.Target.ItemId == "lens-model");
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        primary.SimpleCustomText = string.Empty;
        var secondary = group.Slots.Single(slot => slot.Target.ItemId == "camera-model");
        secondary.ClearAllCommand.Execute(null);
        var caption = group.Slots.Single(slot => slot.Target.LeafId == "shoot-time");
        caption.Tokens.Single(token => token.IsCaptureDate).DateFormat = "yyyy-'";
        caption.SelectedSeparator = caption.SeparatorOptions.Single(option => option.IsCustom);
        caption.CustomSeparator = string.Empty;
        group.SelectedDefaultSeparator = group.DefaultSeparatorOptions.Single(option => option.IsCustom);
        group.CustomDefaultSeparator = " # ";
        editor.SelectContentTarget(caption.Target);
        editor.ApplyCommand.Execute(null);
        group.SetError("Unfinished group separator");
        var state = editor.CaptureSessionState();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(state);

        Assert.Equal(1, applyCount);
        Assert.True(editor.IsDirty);
        Assert.True(editor.CanApply);
        Assert.Equal("Invalid date format", editor.Error);
        group = Assert.Single(editor.InfoBars);
        Assert.Equal("Unfinished group separator", group.Error);
        Assert.Equal(" # ", group.CustomDefaultSeparator);
        Assert.True(group.IsCustomDefaultSeparatorVisible);
        primary = group.Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.True(primary.IsSimpleCustomTextVisible);
        Assert.Equal(string.Empty, primary.SimpleCustomText);
        Assert.Equal(ContentMode.Custom, primary.BuildDraft().Mode);
        Assert.Empty(group.Slots.Single(slot => slot.Target.ItemId == "camera-model").Tokens);
        caption = group.Slots.Single(slot => slot.Target.LeafId == "shoot-time");
        Assert.Equal("yyyy-'", caption.Tokens.Single(token => token.IsCaptureDate).DateFormat);
        Assert.Equal("Invalid date format", caption.Error);
        Assert.True(caption.IsCustomSeparatorVisible);
        Assert.Equal(string.Empty, caption.CustomSeparator);
        Assert.Equal(SeparatorOverrideMode.Explicit, caption.BuildDraft().Separator.Mode);
        Assert.Equal(caption.Target, editor.SelectedContentTarget);
        Assert.Empty(current.InfoBars);
        var appliedLens = effective.InfoBars.Single().Items.OfType<EffectiveTextInfoBarItem>()
            .Single(item => item.Id == "lens-model");
        Assert.IsType<MetadataField>(Assert.Single(appliedLens.Content.Segments));
    }

    [Fact]
    public void Capture_and_restore_own_their_draft_data() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var primary = editor.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        primary.SimpleCustomText = "Saved draft";
        var state = editor.CaptureSessionState();
        var clone = state.Clone();
        primary.SimpleCustomText = "Later edit";
        var captured = state.Draft!.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.Equal("Saved draft", Assert.IsType<LiteralText>(Assert.Single(captured.Content.Segments)).Value);
        state.Draft.InfoBars.Clear();
        state.InfoBars.Clear();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        editor.RestoreSessionState(clone);
        primary = editor.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.Equal("Saved draft", primary.SimpleCustomText);
        clone.Draft!.InfoBars.Single().Slots.Clear();
        clone.InfoBars.Clear();
        Assert.Equal("Saved draft", primary.SimpleCustomText);
        Assert.Single(primary.Tokens);
    }

    [Fact]
    public void Clean_session_restores_selection_without_creating_or_retaining_a_draft() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var target = new WatermarkPropertyTarget("bottom-info", "camera-model");
        editor.SelectContentTarget(target);
        var cleanState = editor.CaptureSessionState();
        Assert.Null(cleanState.Draft);
        editor.InfoBars.Single().Slots[0].ClearAllCommand.Execute(null);
        editor.SetError("Old draft error");

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(cleanState);

        Assert.False(editor.IsDirty);
        Assert.False(editor.CanApply);
        Assert.False(editor.CanDiscard);
        Assert.False(editor.HasError);
        Assert.Equal(target, editor.SelectedContentTarget);
        Assert.NotEmpty(editor.InfoBars.Single().Slots[0].Tokens);
        Assert.Null(editor.CaptureSessionState().Draft);
    }

    [Fact]
    public void Text_style_and_advanced_editor_expansion_survive_a_template_switch() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var primary = editor.InfoBars.Single().Slots[0];
        using var typography = new TypographyTargetEditorViewModel("Primary", primary.Target, new FontRegistry(), static _ => { });
        editor.SetTextStyleEditor(typography);
        editor.OpenTextStyleEditor(primary.Target);
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomTemplate));
        var state = editor.CaptureSessionState();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(state);
        editor.SetTextStyleEditor(typography);

        primary = editor.InfoBars.Single().Slots[0];
        Assert.True(primary.IsAdvancedEditorVisible);
        Assert.True(primary.IsTextStyleEditorOpen);
        Assert.True(primary.IsSelected);
        Assert.Equal(ContentMode.Custom, primary.BuildDraft().Mode);
        Assert.True(editor.CaptureSessionState().IsTextStyleEditorOpen);
    }

    [Fact]
    public void Without_draft_clears_errors_and_separator_input_but_preserves_selection_and_expansion() {
        var target = new WatermarkPropertyTarget("bottom-info", "lens-model");
        var state = new ContentEditorSessionState {
            Draft = new ContentSectionDraft(),
            SelectedTarget = target,
            IsTextStyleEditorOpen = true,
            Error = "Unvalidated content",
            InfoBars = [new ContentInfoBarSessionState {
                InfoBarId = "bottom-info",
                Error = "Group error",
                CustomDefaultSeparator = "invalid",
                IsCustomDefaultSeparatorSelected = true,
                Slots = [new ContentSlotSessionState {
                    Target = target,
                    Error = "Slot error",
                    CustomSeparator = "unfinished",
                    IsCustomSeparatorSelected = true,
                    IsAdvancedEditorVisible = true,
                }],
            }],
        };

        var cleared = state.WithoutDraft();

        Assert.Null(cleared.Draft);
        Assert.Null(cleared.Error);
        Assert.Equal(target, cleared.SelectedTarget);
        Assert.True(cleared.IsTextStyleEditorOpen);
        var group = Assert.Single(cleared.InfoBars);
        Assert.Null(group.Error);
        Assert.Null(group.CustomDefaultSeparator);
        Assert.False(group.IsCustomDefaultSeparatorSelected);
        var slot = Assert.Single(group.Slots);
        Assert.Null(slot.Error);
        Assert.Null(slot.CustomSeparator);
        Assert.False(slot.IsCustomSeparatorSelected);
        Assert.True(slot.IsAdvancedEditorVisible);
        Assert.NotNull(state.Draft);
        Assert.NotNull(state.Error);
        Assert.NotSame(state.InfoBars, cleared.InfoBars);
        Assert.NotSame(state.InfoBars[0].Slots, group.Slots);
    }

    [Fact]
    public void Restoring_a_draft_for_another_template_fails_before_mutating_the_editor() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var tokenCount = editor.InfoBars.Single().Slots[0].Tokens.Count;

        Assert.Throws<ArgumentException>(() => editor.RestoreSessionState(new ContentEditorSessionState {
            Draft = new ContentSectionDraft(),
        }));

        Assert.False(editor.IsDirty);
        Assert.Equal(tokenCount, editor.InfoBars.Single().Slots[0].Tokens.Count);
    }

    [Fact]
    public void Fresh_session_keeps_the_configured_default_selection() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        var defaultTarget = editor.SelectedContentTarget;

        editor.RestoreSessionState(new ContentEditorSessionState());

        Assert.NotNull(defaultTarget);
        Assert.Equal(defaultTarget, editor.SelectedContentTarget);
        Assert.False(editor.IsDirty);
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json"));
    }
}
