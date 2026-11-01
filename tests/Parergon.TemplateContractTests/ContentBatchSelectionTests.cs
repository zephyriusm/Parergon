using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentBatchSelectionTests {
    [Fact]
    public void Apply_to_toggles_share_highlights_and_notify_when_primary_focus_does_not_change() {
        var loaded = LoadClassic();
        var changes = new List<WatermarkPropertyTarget?>();
        using var editor = CreateEditor(loaded, target => changes.Add(target));
        var primary = editor.ApplyToOptions[0];
        var secondary = editor.ApplyToOptions[1];
        var initialNotifications = changes.Count;

        secondary.ToggleApplyToCommand.Execute(null);

        Assert.Equal([primary.Target, secondary.Target], editor.SelectedContentTargets);
        Assert.Equal(primary.Target, editor.SelectedContentTarget);
        Assert.Equal(initialNotifications + 1, changes.Count);
        Assert.True(primary.IsSelected);
        Assert.True(secondary.IsSelected);
        Assert.All(editor.ApplyToOptions.Skip(2), slot => Assert.False(slot.IsSelected));
        Assert.False(editor.IsDirty);

        primary.ToggleApplyToCommand.Execute(null);

        Assert.Equal(secondary.Target, Assert.Single(editor.SelectedContentTargets));
        Assert.Equal(secondary, editor.SelectedSlot);
        secondary.ToggleApplyToCommand.Execute(null);
        Assert.Equal(secondary.Target, Assert.Single(editor.SelectedContentTargets));
    }

    [Fact]
    public void Clicking_a_selected_lower_region_clears_all_other_apply_to_targets() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        var primary = editor.ApplyToOptions[0];
        var secondary = editor.ApplyToOptions[1];
        editor.ToggleContentTarget(secondary.Target);

        primary.SelectCommand.Execute(null);

        Assert.Equal(primary.Target, Assert.Single(editor.SelectedContentTargets));
        Assert.True(primary.IsSelected);
        Assert.False(secondary.IsSelected);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Configure_and_session_restore_preserve_multiple_targets_without_creating_a_draft() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        editor.ToggleContentTarget(editor.ApplyToOptions[2].Target);
        var selected = editor.SelectedContentTargets.ToArray();
        var state = editor.CaptureSessionState().Clone();

        Configure(editor, loaded);
        Assert.Equal(selected, editor.SelectedContentTargets);
        Configure(editor, loaded, resetSelection: true);
        Assert.Single(editor.SelectedContentTargets);
        editor.RestoreSessionState(state);

        Assert.Equal(selected, editor.SelectedContentTargets);
        Assert.All(editor.ApplyToOptions, slot => Assert.Equal(selected.Contains(slot.Target), slot.IsSelected));
        Assert.Null(editor.CaptureSessionState().Draft);
        Assert.False(editor.IsDirty);
        state.SelectedTargets!.Clear();
        Assert.Equal(selected, editor.SelectedContentTargets);
    }

    [Fact]
    public void Configure_discards_missing_targets_and_does_not_leave_invalid_apply_to_options() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        var primary = editor.ApplyToOptions[0].Target;
        var removedTarget = editor.ApplyToOptions[2].Target;
        editor.ToggleContentTarget(removedTarget);
        loaded.Template.InfoBars.Single().Items.OfType<CombinationInfoBarItem>().Single()
            .Items.RemoveAll(item => item.Id == removedTarget.LeafId);

        Configure(editor, loaded);

        Assert.Equal(primary, Assert.Single(editor.SelectedContentTargets));
        Assert.DoesNotContain(editor.ApplyToOptions, slot => slot.Target == removedTarget);
        editor.Configure(null, null, new RuntimeTemplateOverrides(), loaded.Capabilities);
        Assert.Empty(editor.ApplyToOptions);
        Assert.Empty(editor.SelectedContentTargets);
        Assert.Null(editor.SelectedSlot);
    }

    [Fact]
    public void Delimiter_reports_mixed_policy_and_applies_only_explicit_choice_to_selected_regions() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        var slots = editor.ApplyToOptions.ToArray();
        var secondary = slots[1];
        secondary.SelectedSeparator = secondary.SeparatorOptions.Single(option =>
            option.Override == new SeparatorOverride(SeparatorOverrideMode.Explicit, " "));
        editor.ApplyCommand.Execute(null);
        var before = slots.Select(static slot => slot.BuildDraft()).ToArray();
        editor.ToggleContentTarget(secondary.Target);

        Assert.True(editor.IsSeparatorMixed);
        Assert.Equal("Mixed", editor.SelectedSeparator!.DisplayName);
        Assert.False(editor.IsDirty);
        editor.SelectedSeparator = editor.SelectedSeparator;
        Assert.False(editor.IsDirty);

        editor.SelectedSeparator = editor.SeparatorOptions.Single(option =>
            option.Override == new SeparatorOverride(SeparatorOverrideMode.Explicit, " | "));

        Assert.False(editor.IsSeparatorMixed);
        Assert.True(editor.IsDirty);
        Assert.All(slots.Take(2), slot => Assert.Equal(" | ", slot.BuildDraft().Separator.Value));
        Assert.Equal(before[2].Separator, slots[2].BuildDraft().Separator);
        Assert.Equal(before[3].Separator, slots[3].BuildDraft().Separator);
        for (var index = 0; index < slots.Length; index++) {
            var after = slots[index].BuildDraft();
            Assert.True(TextContentUtilities.AreTokensEqual(before[index].Content, after.Content));
            Assert.Equal(before[index].Mode, after.Mode);
            Assert.Equal(before[index].IsActive, after.IsActive);
        }
    }

    [Fact]
    public void Equal_inherit_policies_with_different_effective_defaults_are_mixed() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        var secondary = editor.ApplyToOptions[1];
        secondary.UpdateDefaultSeparator(" / ");

        editor.ToggleContentTarget(secondary.Target);

        Assert.True(editor.IsSeparatorMixed);
        Assert.Equal("Mixed", editor.SelectedSeparator!.DisplayName);
        Assert.Contains(editor.SeparatorOptions, option => option.DisplayName == "Default(Mixed)");
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Custom_delimiter_batch_preserves_content_and_localization_refresh_ignores_stale_selections() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        editor.ToggleContentTarget(editor.ApplyToOptions[3].Target);
        editor.SelectedSeparator = editor.SeparatorOptions.Single(static option => option.IsCustom);
        editor.CustomSeparator = " # ";
        editor.ApplyCommand.Execute(null);
        Assert.All(editor.SelectedSlots, slot => Assert.Equal(" # ", slot.BuildDraft().Separator.Value));
        var previousSelection = editor.SelectedSeparator;
        editor.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(editor.SeparatorOptions)) {
                editor.SelectedSeparator = null;
                editor.SelectedSeparator = previousSelection;
            }
        };

        editor.RefreshLocalization();

        Assert.False(editor.IsDirty);
        Assert.False(editor.IsSeparatorMixed);
        Assert.Contains(editor.SelectedSeparator!, editor.SeparatorOptions);
        Assert.True(editor.IsCustomSeparatorVisible);
        Assert.Equal(" # ", editor.CustomSeparator);
    }

    private static ContentSectionEditorViewModel CreateEditor(
        TemplateLoadResult loaded,
        Action<WatermarkPropertyTarget?>? selectionChanged = null) {
        var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { }, selectionChanged);
        Configure(editor, loaded);
        return editor;
    }

    private static void Configure(
        ContentSectionEditorViewModel editor,
        TemplateLoadResult loaded,
        bool resetSelection = false) {
        editor.Configure(loaded.Template,
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template),
            new RuntimeTemplateOverrides(), loaded.Capabilities, resetSelection);
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
