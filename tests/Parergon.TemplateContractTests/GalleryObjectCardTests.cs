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

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, GalleryOverrideValue current, string? group = null,
        string property = "text.font.weight") =>
        new(new GalleryEditableField(target, new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable, DisplayGroup = group }),
            current, _ => Task.CompletedTask, _ => Task.CompletedTask, LocalizationService.English);
}
