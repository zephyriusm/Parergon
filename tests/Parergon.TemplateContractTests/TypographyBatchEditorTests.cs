using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TypographyBatchEditorTests {
    private static readonly WatermarkPropertyTarget Primary = new("bottom-info", "lens-model");
    private static readonly WatermarkPropertyTarget Secondary = new("bottom-info", "camera-model");
    private static readonly WatermarkPropertyTarget[] Selection = [Primary, Secondary];

    [Fact]
    public void Mixed_properties_are_visible_without_submitting_any_edit() {
        var fixture = CreateFixture("font.montserrat.bold", "font.eb-garamond.italic", 12m, 18m);
        using var editor = CreateEditor(fixture, out var batches);
        var toolbar = Assert.Single(editor.Targets);

        Assert.True(toolbar.IsFontMixed);
        Assert.Equal("Mixed", toolbar.FontPlaceholder);
        Assert.Null(toolbar.SelectedFamily);
        Assert.True(toolbar.IsBoldMixed);
        Assert.True(toolbar.IsItalicMixed);
        Assert.Null(toolbar.BoldState);
        Assert.Null(toolbar.ItalicState);
        Assert.True(toolbar.SizeEditor!.IsMixed);
        Assert.Null(toolbar.SizeEditor.SelectedOption);
        Assert.Equal("Mixed", toolbar.SizeEditor.Text);
        Assert.True(toolbar.ColorEditor!.IsMixed);
        Assert.Equal("Mixed", toolbar.ColorEditor.DisplayLabel);
        Assert.False(toolbar.ColorEditor.IsManual);
        Assert.False(toolbar.ColorEditor.IsAutomatic);
        toolbar.SizeEditor.Commit();
        Assert.Empty(batches);
    }

    [Fact]
    public void Different_faces_in_one_family_do_not_make_the_family_mixed() {
        var fixture = CreateFixture("font.montserrat.regular", "font.montserrat.bold");
        using var editor = CreateEditor(fixture, out var batches);

        Assert.False(editor.CurrentTarget!.IsFontMixed);
        Assert.Equal("Montserrat", editor.CurrentTarget.SelectedFamily!.Family);
        Assert.Null(editor.CurrentTarget.FontPlaceholder);
        Assert.True(editor.CurrentTarget.IsBoldMixed);
        Assert.Equal("Mixed", editor.CurrentTarget.CurrentFaceName);
        Assert.Empty(batches);
    }

    [Fact]
    public void Batch_bold_preserves_each_family_and_italic_value() {
        var fixture = CreateFixture("font.montserrat.italic", "font.eb-garamond.regular");
        using var editor = CreateEditor(fixture, out var batches);

        editor.CurrentTarget!.BoldState = true;

        var commands = Assert.Single(batches);
        Assert.Equal([Primary, Secondary], commands.Select(command => command.Target!).ToArray());
        Assert.Equal(["font.montserrat.bold-italic", "font.eb-garamond.bold"],
            commands.Select(command => Assert.IsType<FontIdValue>(command.Value).FontId).ToArray());
        Assert.All(commands, command => Assert.IsType<TypographyFontKey>(command.PropertyKey));
        Assert.True(editor.CurrentTarget.IsItalicMixed);
        Assert.False(editor.CurrentTarget.IsBoldMixed);
        Assert.True(editor.CurrentTarget.BoldState);
    }

    [Fact]
    public void Batch_italic_preserves_each_family_and_bold_value() {
        var fixture = CreateFixture("font.montserrat.bold", "font.eb-garamond.regular");
        using var editor = CreateEditor(fixture, out var batches);

        editor.CurrentTarget!.ItalicState = true;

        Assert.Equal(["font.montserrat.bold-italic", "font.eb-garamond.italic"],
            Assert.Single(batches).Select(command => Assert.IsType<FontIdValue>(command.Value).FontId).ToArray());
        Assert.True(editor.CurrentTarget.IsBoldMixed);
        Assert.False(editor.CurrentTarget.IsItalicMixed);
        Assert.True(editor.CurrentTarget.ItalicState);
    }

    [Fact]
    public void Batch_family_preserves_individual_bold_and_italic_intent() {
        var fixture = CreateFixture("font.montserrat.bold-italic", "font.eb-garamond.regular");
        using var editor = CreateEditor(fixture, out var batches);
        var toolbar = editor.CurrentTarget!;

        toolbar.SelectedFamily = toolbar.FontFamilyOptions.Single(option => option.Family == "Alibaba PuHuiTi 3.0");

        var commands = Assert.Single(batches);
        var first = Assert.IsType<FontIdValue>(commands[0].Value);
        var second = Assert.IsType<FontIdValue>(commands[1].Value);
        Assert.Equal("font.alibaba-puhuiti-3.bold", first.FontId);
        Assert.True(first.Italic);
        Assert.Equal("font.alibaba-puhuiti-3.regular", second.FontId);
        Assert.False(second.Italic);
        Assert.False(second.Bold);
        Assert.False(toolbar.IsFontMixed);
        Assert.True(toolbar.IsBoldMixed);
        Assert.True(toolbar.IsItalicMixed);
    }

    [Fact]
    public void Choosing_the_first_size_in_a_mixed_selection_still_updates_every_target() {
        var fixture = CreateFixture("font.montserrat.bold", "font.eb-garamond.italic", 12m, 18m);
        using var editor = CreateEditor(fixture, out var batches);
        var size = editor.CurrentTarget!.SizeEditor!;

        size.SelectedOption = size.Options.Single(option => option.Value == 12m);

        Assert.All(Assert.Single(batches), command => {
            Assert.IsType<TypographyFontSizeKey>(command.PropertyKey);
            Assert.Equal(12m, Assert.IsType<FontSizePtValue>(command.Value).FontSizePt);
        });
        Assert.Equal(Selection, batches[0].Select(command => command.Target).ToArray());
        Assert.False(size.IsMixed);
        Assert.True(editor.CurrentTarget.IsFontMixed);
        Assert.True(editor.CurrentTarget.IsBoldMixed);
        Assert.True(editor.CurrentTarget.ColorEditor!.IsMixed);
    }

    [Fact]
    public void Batch_color_default_remains_a_per_target_reset() {
        var fixture = CreateFixture("font.montserrat.bold", "font.eb-garamond.italic");
        using var editor = CreateEditor(fixture, out var batches);

        editor.CurrentTarget!.ColorEditor!.TemplateDefaultCommand.Execute(null);

        Assert.Equal(Selection, Assert.Single(batches).Select(command => command.Target).ToArray());
        Assert.All(batches[0], command => {
            Assert.IsType<TextColorKey>(command.PropertyKey);
            Assert.IsType<ColorDefaultValue>(command.Value);
        });
    }

    [Fact]
    public void Batch_manual_color_changes_only_the_color_property() {
        var fixture = CreateFixture("font.montserrat.bold", "font.eb-garamond.italic");
        using var editor = CreateEditor(fixture, out var batches);
        var color = editor.CurrentTarget!.ColorEditor!;

        color.HexText = "#123456";
        color.ApplyHexCommand.Execute(null);

        Assert.All(Assert.Single(batches), command => {
            Assert.IsType<TextColorKey>(command.PropertyKey);
            Assert.Equal(new ArgbColor(255, 18, 52, 86), Assert.IsType<ColorValue>(command.Value).Color);
        });
        Assert.True(editor.CurrentTarget.IsFontMixed);
    }

    [Fact]
    public void Missing_or_fixed_capabilities_disable_only_the_affected_batch_property() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        fixture = fixture with { Capabilities = new ResolvedCapabilitySet(fixture.Capabilities.Select(capability =>
            capability.Target?.ItemId == Secondary.ItemId && capability.PropertyKey is TypographyFontKey
                ? capability with { Mode = CapabilityMode.Fixed } : capability)) };
        using var editor = CreateEditor(fixture, out var batches);

        Assert.False(editor.CurrentTarget!.IsFontEditable);
        Assert.False(editor.CurrentTarget.CanToggleBold);
        Assert.True(editor.CurrentTarget.SizeEditor!.IsEditable);
        editor.CurrentTarget.BoldState = true;
        Assert.Empty(batches);
        editor.CurrentTarget.SizeEditor.Text = "14 pt";
        editor.CurrentTarget.SizeEditor.Commit();
        Assert.Equal(2, Assert.Single(batches).Count);
    }

    [Fact]
    public void Disjoint_allowed_families_keep_individual_style_toggles_available() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        fixture = fixture with { Capabilities = new ResolvedCapabilitySet(fixture.Capabilities.Select(capability =>
            capability.PropertyKey is TypographyFontKey ? capability with {
                AllowedFontIds = capability.Target?.ItemId == Primary.ItemId
                    ? ["font.montserrat.regular", "font.montserrat.bold"]
                    : ["font.eb-garamond.regular", "font.eb-garamond.bold"],
            } : capability)) };
        using var editor = CreateEditor(fixture, out var batches);

        Assert.False(editor.CurrentTarget!.CanSelectFontFamily);
        Assert.True(editor.CurrentTarget.CanToggleBold);
        editor.CurrentTarget.BoldState = true;
        Assert.Equal(2, Assert.Single(batches).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Mixed_style_checks_the_requested_shared_state_and_rejects_partial_changes(bool bold) {
        var firstFont = bold ? "font.montserrat.bold" : "font.montserrat.italic";
        var selectedFace = bold ? "font.eb-garamond.bold" : "font.eb-garamond.italic";
        var fixture = CreateFixture(firstFont, "font.eb-garamond.regular");
        fixture = fixture with { Capabilities = new ResolvedCapabilitySet(fixture.Capabilities.Select(capability =>
            capability.PropertyKey is TypographyFontKey ? capability with {
                AllowedFontIds = capability.Target?.ItemId == Primary.ItemId
                    ? [firstFont] : ["font.eb-garamond.regular", selectedFace],
            } : capability)) };
        using var editor = CreateEditor(fixture, out var batches);
        var toolbar = editor.CurrentTarget!;

        Assert.True(bold ? toolbar.IsBoldMixed : toolbar.IsItalicMixed);
        Assert.True(bold ? toolbar.CanToggleBold : toolbar.CanToggleItalic);
        if (bold) {
            toolbar.BoldState = false;
        }
        else {
            toolbar.ItalicState = false;
        }
        Assert.Empty(batches);

        if (bold) {
            toolbar.BoldState = true;
        }
        else {
            toolbar.ItalicState = true;
        }
        var command = Assert.Single(Assert.Single(batches));
        Assert.Equal(Secondary, command.Target);
        Assert.Equal(selectedFace, Assert.IsType<FontIdValue>(command.Value).FontId);
        Assert.False(bold ? toolbar.IsBoldMixed : toolbar.IsItalicMixed);
        Assert.True(bold ? toolbar.BoldState : toolbar.ItalicState);
        Assert.False(bold ? toolbar.CanToggleBold : toolbar.CanToggleItalic);
    }

    [Fact]
    public void Disjoint_size_ranges_are_disabled_without_configuration_errors() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular", 12m, 18m);
        fixture = fixture with { Capabilities = new ResolvedCapabilitySet(fixture.Capabilities.Select(capability =>
            capability.PropertyKey is TypographyFontSizeKey ? capability with {
                Minimum = capability.Target?.ItemId == Primary.ItemId ? 6m : 20m,
                Maximum = capability.Target?.ItemId == Primary.ItemId ? 16m : 30m,
            } : capability)) };
        using var editor = CreateEditor(fixture, out var batches);

        Assert.False(editor.CurrentTarget!.SizeEditor!.IsEditable);
        Assert.Empty(editor.CurrentTarget.SizeEditor.Options);
        editor.CurrentTarget.SizeEditor.Text = "14 pt";
        editor.CurrentTarget.SizeEditor.Commit();
        Assert.Empty(batches);
    }

    [Fact]
    public void Batch_is_complete_before_a_submit_callback_reconfigures_the_toolbar() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        IReadOnlyList<PropertyEditCommand>? received = null;
        TypographyEditorViewModel? editor = null;
        using (editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Expected one batch."),
            submitBatch: commands => {
                editor!.ConfigureSelection(fixture.Effective, fixture.Capabilities, [Primary]);
                received = commands;
            })) {
            editor.ConfigureSelection(fixture.Effective, fixture.Capabilities, Selection);
            editor.CurrentTarget!.BoldState = true;

            Assert.Equal(Selection, received!.Select(command => command.Target).ToArray());
            Assert.Equal(Primary, editor.CurrentTarget!.Target);
        }
    }

    [Fact]
    public void Empty_selection_hides_the_shared_toolbar_without_choosing_a_target() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        using var editor = CreateEditor(fixture, out var batches);

        editor.ConfigureSelection(fixture.Effective, fixture.Capabilities, []);

        Assert.False(editor.IsVisible);
        Assert.Null(editor.CurrentTarget);
        Assert.Empty(batches);
    }

    public static IEnumerable<object?[]> IdentityMismatches() {
        foreach (var isLeaf in new[] { false, true }) {
            string?[] fields = isLeaf
                ? ["bottom-info", null, "shooting-metadata", "shoot-time"]
                : ["bottom-info", "lens-model", null, null];
            for (var field = 0; field < fields.Length; field++) {
                string?[] replacements = fields[field] is { } value
                    ? [value.ToUpperInvariant(), "", null]
                    : ["", "unexpected"];
                foreach (var replacement in replacements) {
                    foreach (var changeCapability in new[] { false, true }) {
                        yield return [isLeaf, field, replacement, changeCapability];
                    }
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(IdentityMismatches))]
    public void Target_identity_mismatches_hide_the_toolbar(
        bool isLeaf, int field, string? replacement, bool changeCapability) {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        var identity = isLeaf
            ? new WatermarkPropertyTarget("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shoot-time")
            : Primary;
        var mismatch = field switch {
            0 => identity with { InfoBarId = replacement },
            1 => identity with { ItemId = replacement },
            2 => identity with { CombinationItemId = replacement },
            _ => identity with { LeafId = replacement },
        };
        var capabilities = changeCapability
            ? new ResolvedCapabilitySet(fixture.Capabilities.Where(capability =>
                capability.PropertyKey is TypographyFontKey or TypographyFontSizeKey or TextColorKey
                && (isLeaf ? capability.Target?.LeafId == identity.LeafId : capability.Target?.ItemId == identity.ItemId))
                .Select(capability => capability with {
                    Target = capability.Target! with {
                        InfoBarId = mismatch.InfoBarId,
                        ItemId = mismatch.ItemId,
                        CombinationItemId = mismatch.CombinationItemId,
                        LeafId = mismatch.LeafId,
                    },
                }))
            : fixture.Capabilities;
        using var editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Unexpected edit."));

        editor.ConfigureSelection(fixture.Effective, capabilities, [changeCapability ? identity : mismatch]);

        Assert.False(editor.IsVisible);
        Assert.Empty(editor.Targets);
        Assert.Null(editor.CurrentTarget);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Same_identity_matches_capabilities_with_different_kinds_and_defaults(bool explicitSelection) {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        var capabilities = new ResolvedCapabilitySet(fixture.Capabilities.Select(capability => capability.Target is null
            ? capability
            : capability with {
                Target = capability.Target with {
                    Kind = CapabilityTargetKind.Canvas,
                    ItemKind = CapabilityItemKind.Logo,
                    Side = CanvasSide.Left,
                    DefaultContent = new TextContent { Segments = [] },
                    DefaultFontId = "ignored-default-font",
                    DefaultFontSizePt = 1m,
                    DefaultBold = true,
                    DefaultItalic = true,
                    DefaultTextColor = new ArgbColor(255, 1, 2, 3),
                },
            }));
        using var editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Unexpected edit."));

        if (explicitSelection) {
            editor.ConfigureSelection(fixture.Effective, capabilities, [Primary]);
        }
        else {
            editor.Configure(fixture.Effective, capabilities);
        }

        var toolbar = Assert.Single(editor.Targets);
        Assert.True(editor.IsVisible);
        Assert.Equal(Primary, toolbar.Target);
        Assert.True(toolbar.IsFontVisible);
        Assert.True(toolbar.IsSizeVisible);
        Assert.True(toolbar.IsColorVisible);
        Assert.Equal("Montserrat", toolbar.SelectedFamily!.Family);
        Assert.Equal(12m, toolbar.SizeEditor!.SelectedOption!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void First_capability_with_matching_identity_controls_visibility(bool hiddenFirst) {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        var editable = fixture.Capabilities.Single(capability =>
            capability.PropertyKey is TypographyFontKey && capability.Target?.ItemId == Primary.ItemId);
        var hidden = editable with { Mode = CapabilityMode.Hidden };
        var capabilities = new ResolvedCapabilitySet(hiddenFirst ? [hidden, editable] : [editable, hidden]);
        using var editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Unexpected edit."));

        editor.ConfigureSelection(fixture.Effective, capabilities, [Primary]);

        Assert.Equal(!hiddenFirst, editor.IsVisible);
        if (hiddenFirst) {
            Assert.Empty(editor.Targets);
        }
        else {
            Assert.True(Assert.Single(editor.Targets).IsFontEditable);
        }
    }

    [Fact]
    public void Null_selected_element_is_evaluated_only_when_template_targets_exist() {
        var fixture = CreateFixture("font.montserrat.regular", "font.eb-garamond.regular");
        using var editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Unexpected edit."));

        Assert.Throws<NullReferenceException>(() =>
            editor.ConfigureSelection(fixture.Effective, fixture.Capabilities, [null!]));
        fixture.Effective.Definition.InfoBars.Clear();
        editor.ConfigureSelection(fixture.Effective, fixture.Capabilities, [null!]);

        Assert.False(editor.IsVisible);
        Assert.Empty(editor.Targets);
        Assert.Null(editor.SelectedTarget);
    }

    private static TypographyEditorViewModel CreateEditor(Fixture fixture,
        out List<IReadOnlyList<PropertyEditCommand>> batches) {
        var submitted = new List<IReadOnlyList<PropertyEditCommand>>();
        batches = submitted;
        var editor = new TypographyEditorViewModel(new FontRegistry(), _ => Assert.Fail("Expected one batch."),
            submitBatch: submitted.Add);
        editor.ConfigureSelection(fixture.Effective, fixture.Capabilities, Selection);
        return editor;
    }

    private static Fixture CreateFixture(string firstFont, string secondFont,
        decimal firstSize = 12m, decimal secondSize = 12m) {
        var path = Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json");
        var loaded = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(path);
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template,
            new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [
                        new InfoBarItemRuntimeOverride {
                            ItemId = Primary.ItemId!, FontId = firstFont, FontSizePt = firstSize,
                            Bold = false, Italic = false, Color = new ArgbColor(255, 255, 255, 255),
                        },
                        new InfoBarItemRuntimeOverride {
                            ItemId = Secondary.ItemId!, FontId = secondFont, FontSizePt = secondSize,
                            Bold = false, Italic = false, Color = new ArgbColor(255, 0, 0, 0),
                        },
                    ],
                }],
            });
        return new Fixture(effective, loaded.Capabilities);
    }

    private sealed record Fixture(EffectiveTemplate Effective, ResolvedCapabilitySet Capabilities);
}
