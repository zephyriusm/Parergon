using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentDraftSessionTests {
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
}
