using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentInspectorRefreshContractTests {
    [Fact]
    public void Selected_slots_follow_display_order_and_remain_a_snapshot_after_selection_changes() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        var options = editor.ApplyToOptions;
        Assert.True(options.Count >= 4);
        Assert.NotNull(options[3].Target.LeafId);
        editor.SelectContentTarget(options[3].Target);
        editor.ToggleContentTarget(options[2].Target);
        editor.ToggleContentTarget(options[0].Target);

        var selected = editor.SelectedSlots;

        Assert.Equal(new[] { options[0], options[2], options[3] }, selected);
        Assert.Equal(options[3].Target, editor.SelectedContentTarget);
        editor.SelectContentTarget(options[1].Target);
        Assert.Same(options[1], Assert.Single(editor.SelectedSlots));
        Assert.Equal(new[] { options[0], options[2], options[3] }, selected);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Reading_selection_and_separator_bindings_preserves_drafts_popups_and_editor_identity() {
        var loaded = LoadClassic();
        var submissions = 0;
        using var editor = CreateEditor(loaded, submit: _ => {
            submissions++;
            return ContentSectionEditResult.NoChange();
        });
        var group = Assert.Single(editor.InfoBars);
        var primary = group.Slots.Single(slot => slot.Target.ItemId == "lens-model");
        var secondary = group.Slots.Single(slot => slot.Target.ItemId == "camera-model");
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        primary.SimpleCustomText = "Unfinished Inspector draft";
        var token = Assert.Single(primary.Tokens);
        editor.SelectContentTarget(primary.Target);
        editor.ToggleContentTarget(secondary.Target);
        editor.IsApplyToPopupOpen = true;
        primary.IsTokenPickerOpen = true;
        var selectedSeparator = editor.SelectedSeparator;
        var notifications = 0;
        editor.PropertyChanged += (_, _) => notifications++;
        group.PropertyChanged += (_, _) => notifications++;
        primary.PropertyChanged += (_, _) => notifications++;
        secondary.PropertyChanged += (_, _) => notifications++;
        token.PropertyChanged += (_, _) => notifications++;

        for (var index = 0; index < 5; index++) {
            Assert.Equal(new[] { primary, secondary }, editor.SelectedSlots);
            Assert.True(editor.IsSeparatorEditorVisible);
            Assert.True(editor.IsSeparatorEditable);
            _ = editor.IsCustomSeparatorVisible;
        }

        Assert.Equal(0, submissions);
        Assert.Equal(0, notifications);
        Assert.True(editor.IsDirty);
        Assert.True(editor.IsApplyToPopupOpen);
        Assert.True(primary.IsTokenPickerOpen);
        Assert.Same(group, Assert.Single(editor.InfoBars));
        Assert.Same(primary, group.Slots.Single(slot => slot.Target == primary.Target));
        Assert.Same(secondary, group.Slots.Single(slot => slot.Target == secondary.Target));
        Assert.Same(token, Assert.Single(primary.Tokens));
        Assert.Same(selectedSeparator, editor.SelectedSeparator);
        Assert.Equal("Unfinished Inspector draft", primary.SimpleCustomText);
        Assert.Equal(new[] { primary.Target, secondary.Target }, editor.SelectedContentTargets);
    }

    [Theory]
    [InlineData(CapabilityMode.Editable, null, true)]
    [InlineData(CapabilityMode.Editable, true, true)]
    [InlineData(CapabilityMode.Editable, false, false)]
    [InlineData(CapabilityMode.Fixed, true, false)]
    [InlineData(CapabilityMode.Hidden, true, false)]
    public void Separator_editability_requires_every_selected_slot_but_ignores_unselected_slots(
        CapabilityMode mode, bool? editable, bool expectedWhenSelected) {
        var loaded = LoadClassic();
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
            capability.PropertyKey is ContentSourceKey && capability.Target?.ItemId == "camera-model"
                ? capability with { Mode = mode, Editable = editable }
                : capability));
        using var editor = CreateEditor(loaded, capabilities);
        var primary = editor.ApplyToOptions.Single(slot => slot.Target.ItemId == "lens-model");
        var secondary = editor.ApplyToOptions.Single(slot => slot.Target.ItemId == "camera-model");
        editor.SelectContentTarget(primary.Target);

        Assert.True(editor.IsSeparatorEditorVisible);
        Assert.True(editor.IsSeparatorEditable);
        editor.ToggleContentTarget(secondary.Target);
        Assert.True(editor.IsSeparatorEditorVisible);
        Assert.Equal(expectedWhenSelected, editor.IsSeparatorEditable);
        editor.ToggleContentTarget(secondary.Target);
        Assert.True(editor.IsSeparatorEditable);
        Assert.False(editor.IsDirty);

        editor.Configure(null, null, new RuntimeTemplateOverrides(), capabilities);
        Assert.Empty(editor.SelectedSlots);
        Assert.False(editor.IsSeparatorEditorVisible);
        Assert.False(editor.IsSeparatorEditable);
        Assert.False(editor.IsCustomSeparatorVisible);
    }

    private static ContentSectionEditorViewModel CreateEditor(
        TemplateLoadResult loaded,
        ResolvedCapabilitySet? capabilities = null,
        Func<ContentSectionDraft, ContentSectionEditResult>? submit = null) {
        var editor = new ContentSectionEditorViewModel(
            submit ?? (_ => ContentSectionEditResult.NoChange()), static () => { });
        editor.Configure(loaded.Template,
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template),
            new RuntimeTemplateOverrides(), capabilities ?? loaded.Capabilities);
        return editor;
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
