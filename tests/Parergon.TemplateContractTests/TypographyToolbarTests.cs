using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TypographyToolbarTests {
    private static readonly WatermarkPropertyTarget Target = new("bottom-info", "camera-make");

    [Theory]
    [InlineData("font.montserrat.regular", "Montserrat", false, false)]
    [InlineData("font.montserrat.bold", "Montserrat", true, false)]
    [InlineData("font.montserrat.italic", "Montserrat", false, true)]
    [InlineData("font.montserrat.bold-italic", "Montserrat", true, true)]
    [InlineData("font.eb-garamond.regular", "EB Garamond", false, false)]
    [InlineData("font.eb-garamond.bold", "EB Garamond", true, false)]
    [InlineData("font.eb-garamond.italic", "EB Garamond", false, true)]
    [InlineData("font.eb-garamond.bold-italic", "EB Garamond", true, true)]
    public void Existing_faces_load_their_family_and_style_without_submitting_an_edit(
        string fontId, string family, bool bold, bool italic) {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor(fontId, edits);

        Assert.Equal(family, editor.SelectedFamily!.Family);
        Assert.Equal(bold, editor.IsBold);
        Assert.Equal(italic, editor.IsItalic);
        Assert.Equal(fontId, editor.SelectedFont!.FontId);
        Assert.Single(editor.FontFamilyOptions, option => option.Family == family);
        Assert.True(editor.CanToggleBold);
        Assert.True(editor.CanToggleItalic);
        Assert.Empty(edits);
    }

    [Fact]
    public void Bold_and_italic_switch_actual_faces_and_keep_the_same_text_target() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.montserrat.regular", edits);

        editor.IsBold = true;
        editor.IsItalic = true;
        editor.IsBold = false;
        editor.IsItalic = false;

        Assert.Equal(
            ["font.montserrat.bold", "font.montserrat.bold-italic", "font.montserrat.italic", "font.montserrat.regular"],
            edits.Select(edit => Assert.IsType<FontIdValue>(edit.Value).FontId).ToArray());
        Assert.All(edits, edit => {
            Assert.Equal(Target, edit.Target);
            Assert.IsType<TypographyFontKey>(edit.PropertyKey);
            Assert.False(Assert.IsType<FontIdValue>(edit.Value).Bold);
            Assert.False(Assert.IsType<FontIdValue>(edit.Value).Italic);
        });
        Assert.False(editor.IsBold);
        Assert.False(editor.IsItalic);
    }

    [Fact]
    public void Changing_family_preserves_italic_with_oblique_and_returns_to_a_native_italic_face() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.montserrat.bold-italic", edits);

        editor.SelectedFamily = editor.FontFamilyOptions.Single(option => option.Family == "Alibaba PuHuiTi 3.0");

        Assert.Equal("font.alibaba-puhuiti-3.bold", editor.SelectedFont!.FontId);
        Assert.True(editor.IsBold);
        Assert.True(editor.IsItalic);
        Assert.True(editor.IsSyntheticItalic);
        Assert.True(editor.CanToggleItalic);
        Assert.True(editor.CanToggleBold);
        Assert.True(Assert.IsType<FontIdValue>(Assert.Single(edits).Value).Italic);

        editor.SelectedFamily = editor.FontFamilyOptions.Single(option => option.Family == "Montserrat");
        Assert.Equal("font.montserrat.bold-italic", editor.SelectedFont.FontId);
        Assert.True(editor.IsItalic);
        Assert.False(editor.IsSyntheticItalic);
        Assert.False(Assert.IsType<FontIdValue>(edits[1].Value).Italic);
    }

    [Theory]
    [InlineData("font.alibaba-puhuiti-3")]
    [InlineData("font.source-han-sans-sc")]
    [InlineData("font.source-han-serif-sc")]
    public void Chinese_families_support_italic_and_bold_italic_without_virtual_font_ids(string familyId) {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor(familyId + ".regular", edits);

        Assert.True(editor.CanToggleItalic);
        editor.IsItalic = true;
        Assert.Equal(familyId + ".regular", editor.SelectedFont!.FontId);
        Assert.True(editor.IsSyntheticItalic);
        editor.IsBold = true;
        Assert.Equal(familyId + ".bold", editor.SelectedFont.FontId);
        Assert.True(editor.IsSyntheticItalic);
        editor.IsItalic = false;
        Assert.True(editor.IsBold);
        Assert.False(editor.IsItalic);
        Assert.Equal([true, true, false], edits.Select(edit => Assert.IsType<FontIdValue>(edit.Value).Italic).ToArray());
        Assert.All(edits, edit => Assert.Equal(Target, edit.Target));
    }

    [Fact]
    public void Saved_oblique_loads_without_submitting_an_edit() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.source-han-serif-sc.bold", edits, italic: true);

        Assert.True(editor.IsItalic);
        Assert.True(editor.IsBold);
        Assert.True(editor.IsSyntheticItalic);
        Assert.Contains("synthetic", editor.ItalicToolTip, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(edits);
    }

    [Fact]
    public void Style_controls_respect_the_allowed_font_ids_instead_of_bypassing_capabilities() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.montserrat.regular", edits,
            allowedFontIds: ["font.montserrat.regular", "font.montserrat.italic"]);

        Assert.True(editor.CanToggleBold);
        Assert.True(editor.CanToggleItalic);
        editor.IsBold = true;
        Assert.Equal("font.montserrat.regular", editor.SelectedFont!.FontId);
        Assert.True(editor.IsBold);
        Assert.True(editor.IsSyntheticBold);

        editor.IsItalic = true;
        Assert.Equal("font.montserrat.italic", editor.SelectedFont!.FontId);
        Assert.True(editor.IsSyntheticBold);
        Assert.False(editor.IsSyntheticItalic);
        Assert.Equal(2, edits.Count);
        Assert.True(editor.CanToggleBold);
        Assert.All(edits, edit => {
            var value = Assert.IsType<FontIdValue>(edit.Value);
            Assert.Contains(value.FontId, new[] { "font.montserrat.regular", "font.montserrat.italic" });
            Assert.True(value.Bold);
        });
    }

    [Theory]
    [InlineData(CapabilityMode.Fixed)]
    [InlineData(CapabilityMode.Editable)]
    public void Synthetic_styles_are_available_only_when_typography_is_editable(CapabilityMode mode) {
        var edits = new List<PropertyEditCommand>();
        // A single-face family keeps both style requests synthetic; PingFang
        // now has a native semibold face and no longer exercises this contract.
        using var editor = CreateEditor("font.italianno.regular", edits, mode);

        Assert.Equal(mode == CapabilityMode.Editable, editor.CanToggleBold);
        Assert.Equal(mode == CapabilityMode.Editable, editor.CanToggleItalic);
        editor.IsBold = true;
        editor.IsItalic = true;

        Assert.Equal(mode == CapabilityMode.Editable ? 2 : 0, edits.Count);
        Assert.Equal("font.italianno.regular", editor.SelectedFont!.FontId);
        Assert.Equal(mode == CapabilityMode.Editable, editor.IsBold);
        Assert.Equal(mode == CapabilityMode.Editable, editor.IsItalic);
        Assert.Equal(mode == CapabilityMode.Editable, editor.IsSyntheticBold);
        Assert.Equal(mode == CapabilityMode.Editable, editor.IsSyntheticItalic);
    }

    [Fact]
    public void A_single_face_supports_reversible_combined_synthetic_styles_without_virtual_font_ids() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.italianno.regular", edits);

        Assert.True(editor.CanToggleBold);
        Assert.True(editor.CanToggleItalic);
        Assert.Contains("synthetic", editor.BoldToolTip, StringComparison.OrdinalIgnoreCase);
        editor.IsBold = true;
        Assert.True(editor.IsSyntheticBold);
        editor.IsItalic = true;
        Assert.True(editor.IsSyntheticBold);
        Assert.True(editor.IsSyntheticItalic);
        editor.IsBold = false;
        Assert.True(editor.IsItalic);
        Assert.False(editor.IsBold);
        editor.IsItalic = false;

        Assert.Equal([true, true, false, false], edits.Select(edit => Assert.IsType<FontIdValue>(edit.Value).Bold).ToArray());
        Assert.Equal([false, true, true, false], edits.Select(edit => Assert.IsType<FontIdValue>(edit.Value).Italic).ToArray());
        Assert.All(edits, edit => {
            Assert.Equal("font.italianno.regular", Assert.IsType<FontIdValue>(edit.Value).FontId);
            Assert.Equal(Target, edit.Target);
        });
        Assert.False(editor.IsSyntheticBold);
        Assert.False(editor.IsSyntheticItalic);
    }

    [Fact]
    public void Saved_synthetic_bold_and_italic_load_without_submitting_an_edit() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.italianno.regular", edits, italic: true, bold: true);

        Assert.True(editor.IsBold);
        Assert.True(editor.IsItalic);
        Assert.True(editor.IsSyntheticBold);
        Assert.True(editor.IsSyntheticItalic);
        Assert.Contains("synthetic", editor.BoldToolTip, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(edits);
    }

    [Fact]
    public void Turning_off_synthetic_italic_preserves_synthetic_bold() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.italianno.regular", edits);

        editor.IsItalic = true;
        editor.IsBold = true;
        editor.IsItalic = false;

        Assert.True(editor.IsBold);
        Assert.True(editor.IsSyntheticBold);
        Assert.False(editor.IsItalic);
        Assert.False(editor.IsSyntheticItalic);
        var value = Assert.IsType<FontIdValue>(edits[^1].Value);
        Assert.Equal("font.italianno.regular", value.FontId);
        Assert.True(value.Bold);
        Assert.False(value.Italic);
    }

    [Fact]
    public void Family_changes_preserve_bold_intent_and_prefer_real_styles_when_available() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.montserrat.bold-italic", edits);

        editor.SelectedFamily = editor.FontFamilyOptions.Single(option => option.Family == "Italianno");
        Assert.Equal("font.italianno.regular", editor.SelectedFont!.FontId);
        Assert.True(editor.IsBold);
        Assert.True(editor.IsItalic);
        Assert.True(editor.IsSyntheticBold);
        Assert.True(editor.IsSyntheticItalic);

        editor.SelectedFamily = editor.FontFamilyOptions.Single(option => option.Family == "Montserrat");
        Assert.Equal("font.montserrat.bold-italic", editor.SelectedFont.FontId);
        Assert.True(editor.IsBold);
        Assert.True(editor.IsItalic);
        Assert.False(editor.IsSyntheticBold);
        Assert.False(editor.IsSyntheticItalic);
        Assert.True(Assert.IsType<FontIdValue>(edits[0].Value).Bold);
        Assert.True(Assert.IsType<FontIdValue>(edits[0].Value).Italic);
        Assert.False(Assert.IsType<FontIdValue>(edits[1].Value).Bold);
        Assert.False(Assert.IsType<FontIdValue>(edits[1].Value).Italic);
    }

    [Fact]
    public void Selecting_a_face_explicitly_clears_additional_bold_and_italic() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.italianno.regular", edits, italic: true, bold: true);

        editor.SelectedFont = editor.FontOptions.Single(option => option.FontId == "font.italianno.regular");

        Assert.False(editor.IsBold);
        Assert.False(editor.IsItalic);
        var value = Assert.IsType<FontIdValue>(Assert.Single(edits).Value);
        Assert.False(value.Bold);
        Assert.False(value.Italic);
    }

    [Fact]
    public void Selecting_a_native_bold_italic_face_uses_its_styles_without_synthetic_requests() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.montserrat.regular", edits, italic: true, bold: true);

        editor.SelectedFont = editor.FontOptions.Single(option => option.FontId == "font.montserrat.bold-italic");

        Assert.True(editor.IsBold);
        Assert.True(editor.IsItalic);
        Assert.False(editor.IsSyntheticBold);
        Assert.False(editor.IsSyntheticItalic);
        var value = Assert.IsType<FontIdValue>(Assert.Single(edits).Value);
        Assert.False(value.Bold);
        Assert.False(value.Italic);
    }

    [Fact]
    public void An_unavailable_saved_font_is_reported_without_selecting_or_saving_a_fallback_face() {
        var edits = new List<PropertyEditCommand>();
        using var editor = CreateEditor("font.missing", edits);

        Assert.True(editor.IsCurrentFontUnavailable);
        Assert.Null(editor.SelectedFamily);
        Assert.False(editor.CanToggleBold);
        Assert.False(editor.CanToggleItalic);
        Assert.Empty(edits);
    }

    private static TypographyTargetEditorViewModel CreateEditor(
        string fontId,
        List<PropertyEditCommand> edits,
        CapabilityMode mode = CapabilityMode.Editable,
        IReadOnlyList<string>? allowedFontIds = null,
        bool italic = false,
        bool bold = false) {
        var capabilityTarget = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            ItemKind = CapabilityItemKind.Text,
            InfoBarId = Target.InfoBarId,
            ItemId = Target.ItemId,
            DefaultFontId = fontId,
            DefaultFontSizePt = 12m,
        };
        var editor = new TypographyTargetEditorViewModel("Manufacturer", Target, new FontRegistry(), edits.Add);
        editor.Configure(new FontSpec { FontId = fontId, FontSizePt = 12m, Italic = italic, Bold = bold },
            new ResolvedCapability {
                PropertyKey = new TypographyFontKey(),
                Mode = mode,
                Target = capabilityTarget,
                AllowedFontIds = allowedFontIds,
            }, null, null, capabilityTarget);
        return editor;
    }
}
