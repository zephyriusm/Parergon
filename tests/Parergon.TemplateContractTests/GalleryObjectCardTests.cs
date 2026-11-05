using System.Collections.Immutable;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Fonts;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryObjectCardTests {
    [Fact]
    public void Explicit_child_style_can_inherit_a_live_parent_override_without_crossing_placement_scope() {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var parent = Editor(new NodeCapabilityTarget { NodeId = "camera-root" }, new GalleryValue<int>(700));
        var otherOccurrence = Editor(new NodeCapabilityTarget { NodeId = "camera-root", PlacementId = "other-placement" }, new GalleryValue<int>(900));
        var child = Editor(new NodeCapabilityTarget { NodeId = "camera-model", PlacementId = "bottom-placement" }, new GalleryValue<int>(400));
        using var card = new GalleryObjectCardViewModel([child], [parent,otherOccurrence,child], definition, null, LocalizationService.English);
        Assert.False(card.IsBold);
        child.TypedEditor.IsInherited = true;
        Assert.True(card.IsBold);
        Assert.Contains("Bold", card.StyleSummary);
        parent.TypedEditor.TextValue = "400";
        Assert.False(card.IsBold);
        Assert.DoesNotContain("Bold", card.StyleSummary);
        Assert.Same(child, Assert.Single(card.Fields));
    }

    [Fact]
    public void Author_object_names_take_priority_over_display_groups_and_card_fields_are_not_cloned() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var root = Assert.IsType<ContainerNode>(source.InfoBars[0].Root);
        var definition = source with { InfoBars = [source.InfoBars[0] with { Root = root with {
            Children = [root.Children[0] with { Node = root.Children[0].Node with { DisplayName = "Photographer signature" } }],
        } }] };
        var editor = Editor(new NodeCapabilityTarget { NodeId = "camera-model" }, new GalleryValue<int>(400), "Author grouping");
        using var card = new GalleryObjectCardViewModel([editor], [editor], definition, null, LocalizationService.English);
        Assert.Equal("Photographer signature", card.Name);
        Assert.Same(editor, Assert.Single(card.Fields));
        Assert.Contains("Bottom", card.Position);
    }

    [Fact]
    public void Toolbar_requires_real_faces_for_the_primary_and_all_declared_fallback_families() {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target = new NodeCapabilityTarget { NodeId = "camera-model" };
        var weight = Editor(target, new GalleryValue<int>(400));
        var slant = Editor(target, new GalleryValue<FontSlant>(FontSlant.Normal), property: "text.font.slant");
        var fonts = new FontRegistry();
        TemplateDefinition WithFallbacks(ImmutableArray<string> families) => source with {
            RootTextStyle = source.RootTextStyle with { Font = source.RootTextStyle.Font! with {
                FamilyId = StyleValue<string>.Explicit("montserrat"),
                FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit(families),
            } },
        };
        using var restricted = new GalleryObjectCardViewModel([weight, slant], [weight, slant], WithFallbacks(["noto-sans-math"]), fonts, LocalizationService.English);
        Assert.False(restricted.CanToggleBold);
        Assert.False(restricted.CanToggleItalic);
        using var supported = new GalleryObjectCardViewModel([weight, slant], [weight, slant], WithFallbacks([]), fonts, LocalizationService.English);
        Assert.True(supported.CanToggleBold);
        Assert.True(supported.CanToggleItalic);
    }

    [Fact]
    public void Font_choices_show_family_names_but_store_family_ids() {
        var options = GalleryFieldEditorViewModel.FontFamilyOptionsFor(new FontRegistry().AvailableResources);
        var montserrat = Assert.Single(options, option => option.Value == "montserrat");
        Assert.Equal("Montserrat", montserrat.Label);
        Assert.Equal(options.Length, options.Select(option => option.Value).Distinct().Count());
    }

    [Fact]
    public void Every_known_capability_property_belongs_to_a_named_editor_block() {
        var unassigned = StudioPropertySchema.Properties.Keys
            .Where(property => GalleryEditorBlockRegistry.KindOf(property) == GalleryEditorBlockKind.Other).ToArray();
        Assert.Empty(unassigned);
        Assert.Equal(GalleryEditorBlockKind.Placement, GalleryEditorBlockRegistry.KindOf("placement.someFutureProperty"));
        Assert.Equal(GalleryEditorBlockKind.Box, GalleryEditorBlockRegistry.KindOf("stack.gap"));
        Assert.Equal(GalleryEditorBlockKind.TextContent, GalleryEditorBlockRegistry.KindOf("formatting.onMissing"));
        Assert.Equal(GalleryEditorBlockKind.Other, GalleryEditorBlockRegistry.KindOf("custom.unknown"));
    }

    [Fact]
    public void Cards_are_composed_only_from_the_blocks_their_exposed_properties_need() {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target = new NodeCapabilityTarget { NodeId = "camera-model" };
        var padding = Editor(target, new GalleryMissingValue(), property: "container.padding");
        var enabled = Editor(target, new GalleryValue<bool>(true), property: "node.enabled");
        var color = Editor(target, new GalleryMissingValue(), property: "text.foreground");
        var lineHeight = Editor(target, new GalleryMissingValue(), property: "text.lineHeight");
        GalleryFieldEditorViewModel[] fields = [padding, color, enabled, lineHeight];
        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, LocalizationService.English);

        Assert.Equal([GalleryEditorBlockKind.Visibility], card.LeadingBlocks.Select(block => block.Kind));
        Assert.Equal([GalleryEditorBlockKind.Box], card.TrailingBlocks.Select(block => block.Kind));
        Assert.True(card.HasTypographyBlock);
        Assert.True(card.HasColorControl);
        Assert.False(card.HasFontSizeControl);
        Assert.Same(lineHeight, Assert.Single(card.TypographyExtraFields));
        Assert.Equal(fields.Length, card.Blocks.Sum(block => block.Fields.Count) + card.TypographyFields.Count);

        var visibility = card.LeadingBlocks[0];
        Assert.True(visibility.IsInline);
        Assert.False(visibility.ShowHeader);
        Assert.Same(enabled, Assert.Single(visibility.InlineFields));
        var box = card.TrailingBlocks[0];
        Assert.True(box.IsCollapsible);
        Assert.False(box.IsExpanded);
        Assert.Empty(box.InlineFields);
        Assert.Same(padding, Assert.Single(box.CollapsibleFields));
    }

    [Fact]
    public void A_card_without_text_properties_has_no_typography_block() {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target = new NodeCapabilityTarget { NodeId = "camera-model" };
        var tint = Editor(target, new GalleryMissingValue(), property: "graphic.tint");
        var opacity = Editor(target, new GalleryMissingValue(), property: "graphic.opacity");
        using var card = new GalleryObjectCardViewModel([tint, opacity], [tint, opacity], definition, null, LocalizationService.English);
        Assert.False(card.HasTypographyBlock);
        var graphic = Assert.Single(card.LeadingBlocks);
        Assert.Equal(GalleryEditorBlockKind.Graphic, graphic.Kind);
        Assert.True(graphic.ShowHeader);
        Assert.False(card.HasTrailingBlocks);
    }

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, GalleryOverrideValue current, string? group = null,
        string property = "text.font.weight") =>
        new(new GalleryEditableField(target, new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable, DisplayGroup = group }),
            current, _ => Task.CompletedTask, _ => Task.CompletedTask, LocalizationService.English);
}
