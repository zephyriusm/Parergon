using System.Collections.Immutable;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class GalleryObjectCardTests
{
    [Fact]
    public void Explicit_child_style_can_inherit_a_live_parent_override_without_crossing_placement_scope()
    {
        var definition      = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var parent          = Editor(new NodeCapabilityTarget { NodeId = "camera-root" }, new GalleryValue<int>(700));
        var otherOccurrence = Editor(new NodeCapabilityTarget { NodeId = "camera-root" }, new GalleryValue<int>(900));
        var child           = Editor(new NodeCapabilityTarget { NodeId = "camera-model" }, new GalleryValue<int>(400));
        using var card = new GalleryObjectCardViewModel([child], [parent, otherOccurrence, child], definition, null,
            LocalizationService.English);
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
    public void Author_object_names_take_priority_over_display_groups_and_card_fields_are_not_cloned()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var root   = Assert.IsType<ContainerNode>(source.InfoBars[0].Root);
        var definition = source with
        {
            InfoBars =
            [
                source.InfoBars[0] with
                {
                    Root = root with
                    {
                        Children =
                        [
                            root.Children[0] with
                            {
                                Node = root.Children[0].Node with
                                {
                                    DisplayName = "Photographer signature"
                                }
                            }
                        ],
                    }
                }
            ]
        };
        var editor = Editor(new NodeCapabilityTarget { NodeId = "camera-model" }, new GalleryValue<int>(400),
            "Author grouping");
        using var card =
            new GalleryObjectCardViewModel([editor], [editor], definition, null, LocalizationService.English);
        Assert.Equal("Photographer signature", card.Name);
        Assert.Same(editor, Assert.Single(card.Fields));
        Assert.Contains("Bottom", card.Position);
    }

    [Fact]
    public void The_weight_list_follows_the_font_and_neither_weight_nor_italic_depends_on_fallback_families()
    {
        var source = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target = new NodeCapabilityTarget { NodeId = "camera-model" };
        var weight = Editor(target, new GalleryValue<int>(400));
        var slant  = Editor(target, new GalleryValue<FontSlant>(FontSlant.Normal), property: "text.font.slant");
        var fonts  = new FontRegistry();

        TemplateDefinition With(string family, ImmutableArray<string> fallbacks) => source with
        {
            RootTextStyle = source.RootTextStyle with
            {
                Font = source.RootTextStyle.Font! with
                {
                    FamilyId = StyleValue<string>.Explicit(family),
                    FallbackFamilyIds = StyleValue<ImmutableArray<string>>.Explicit(fallbacks),
                }
            },
        };

        // A fallback family that is only regular no longer limits the choices: it is thickened or slanted when drawn.
        using var card = new GalleryObjectCardViewModel([weight, slant], [weight, slant],
            With("montserrat", ["noto-sans-math"]), fonts, LocalizationService.English);
        Assert.Equal(["light", "regular", "semibold", "bold"], card.WeightOptions.Select(option => option.Value));
        Assert.Equal(["Light", "Regular", "Semibold", "Bold"], card.WeightOptions.Select(option => option.Label));
        Assert.Equal("regular", card.SelectedWeight!.Value);
        Assert.True(card.CanEditWeight && card.CanToggleItalic);
        card.SelectedWeight = card.WeightOptions.Single(option => option.Value == "bold");
        Assert.True(card.IsBold);
        Assert.Equal("bold", card.SelectedWeight!.Value);
        Assert.Contains("Bold", card.StyleSummary);
        card.ToggleItalicCommand.Execute(null);
        Assert.True(card.IsItalic);
        Assert.Equal("Italic", card.ItalicHint);
        card.ToggleItalicCommand.Execute(null);
        card.SelectedWeight = card.WeightOptions.Single(option => option.Value == "regular");

        // A font with one heavy face lists that one; a bold request shows as it.
        using var pingfang = new GalleryObjectCardViewModel([weight, slant], [weight, slant], With("pingfang-sc", []),
            fonts, LocalizationService.English);
        Assert.Equal(["regular", "semibold"], pingfang.WeightOptions.Select(option => option.Value));
        pingfang.ToggleItalicCommand.Execute(null);
        Assert.Contains("slanted", pingfang.ItalicHint);
        pingfang.ToggleItalicCommand.Execute(null);

        // A font with no heavy face offers a synthesized bold and says so.
        using var script = new GalleryObjectCardViewModel([weight, slant], [weight, slant], With("italianno", []),
            fonts, LocalizationService.English);
        Assert.Equal(["regular", "bold"], script.WeightOptions.Select(option => option.Value));
        Assert.Equal("Bold (synthesized)", script.WeightOptions[1].Label);
        script.SelectedWeight = script.WeightOptions[1];
        Assert.True(script.IsBold);
        Assert.Contains("thickening", script.WeightHint);
        script.SelectedWeight = script.WeightOptions[0];
        Assert.False(script.IsBold);
    }

    [Fact]
    public void Font_choices_show_family_names_but_store_family_ids()
    {
        var options    = GalleryFieldEditorViewModel.FontFamilyOptionsFor(new FontRegistry().AvailableResources);
        var montserrat = Assert.Single(options, option => option.Value == "montserrat");
        Assert.Equal("Montserrat", montserrat.Label);
        Assert.Equal(options.Length, options.Select(option => option.Value).Distinct().Count());
    }

    [Fact]
    public void Supported_gallery_capability_catalog_matches_instance_service_and_editor_block_registry()
    {
        var catalog  = TemplateCapabilityCatalog.SupportedProperties.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var service  = GalleryInstanceService.SupportedProperties.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var registry = GalleryEditorBlockRegistry.RegisteredProperties.OrderBy(p => p, StringComparer.Ordinal).ToArray();

        Assert.Equal(20, catalog.Length);
        Assert.Equal(catalog, service);
        Assert.Equal(catalog, registry);
        Assert.All(catalog, property =>
            Assert.NotEqual(GalleryEditorBlockKind.Other, GalleryEditorBlockRegistry.KindOf(property)));
        Assert.Equal(GalleryEditorBlockKind.Placement, GalleryEditorBlockRegistry.KindOf("placement.anchor"));
        Assert.Equal(GalleryEditorBlockKind.Arrangement, GalleryEditorBlockRegistry.KindOf("stack.gap"));
        Assert.Equal(GalleryEditorBlockKind.Other, GalleryEditorBlockRegistry.KindOf("custom.unknown"));
    }

    [Fact]
    public void CaptureCandidate_compares_design_text_content_by_segment_sequence_without_false_change()
    {
        var serializer = new TemplateDocumentSerializer();
        var service    = new GalleryInstanceService(serializer);
        var instance   = service.Apply(StudioTestFixtures.Document(), "photo-1");
        var target     = new NodeCapabilityTarget { NodeId = "camera-model" };

        var firstContent = new DesignTextContent
        {
            Separator = " · ",
            Segments =
            [
                new LiteralSegment { Value = "Shot on" },
                new MetadataBinding { Field = MetadataFieldNames.CameraModel },
            ],
        };
        var first = service.CaptureCandidate(instance,
            [new GalleryFieldOverride(target, "text.content", new GalleryValue<DesignTextContent>(firstContent))]);
        Assert.True(first.Changed);
        service.Commit(instance, first);

        // 构造内容完全等价但拥有全新 ImmutableArray 实例的 DesignTextContent，不应误判为 Changed。
        var equivalentContent = new DesignTextContent
        {
            Separator = " · ",
            Segments =
            [
                new LiteralSegment { Value = "Shot on" },
                new MetadataBinding { Field = MetadataFieldNames.CameraModel },
            ],
        };
        var second = service.CaptureCandidate(instance,
            [new GalleryFieldOverride(target, "text.content", new GalleryValue<DesignTextContent>(equivalentContent))]);
        Assert.False(second.Changed);
    }

    [Fact]
    public void Cards_are_composed_only_from_the_blocks_their_exposed_properties_need()
    {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target     = new NodeCapabilityTarget { NodeId = "camera-model" };
        var anchor     = Editor(target, new GalleryValue<OverlayAnchor>(OverlayAnchor.BottomRight), property: "placement.anchor");
        var color      = Editor(target, new GalleryMissingValue(), property: "text.foreground");
        var gap        = Editor(target, new GalleryValue<double>(8), property: "stack.gap");
        GalleryFieldEditorViewModel[] fields = [anchor, color, gap];
        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, LocalizationService.English);

        Assert.Empty(card.LeadingBlocks);
        Assert.Equal([GalleryEditorBlockKind.Arrangement, GalleryEditorBlockKind.Placement],
            card.TrailingBlocks.Select(block => block.Kind));
        Assert.True(card.HasTypographyBlock);
        Assert.True(card.HasColorControl);
        Assert.False(card.HasFontSizeControl);
        Assert.Equal(fields.Length, card.Blocks.Sum(block => block.Fields.Count) + card.TypographyFields.Count);
        var placement = card.TrailingBlocks[1];
        Assert.False(placement.IsCollapsible);
        Assert.True(placement.IsExpanded);
        Assert.False(placement.ShowHeader);
        Assert.Same(anchor, Assert.Single(placement.InlineFields));
        Assert.Empty(placement.CollapsibleFields);
    }

    [Fact]
    public void A_card_without_text_properties_has_no_typography_block()
    {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target     = new NodeCapabilityTarget { NodeId = "camera-model" };
        var source     = Editor(target, new GalleryValue<LogoSourceSpec>(new AutoLogoSource()), property: "graphic.source");
        var separator  = Editor(target, new GalleryMissingValue(), property: "stack.separator");
        using var card = new GalleryObjectCardViewModel([source, separator], [source, separator], definition, null,
            LocalizationService.English);
        Assert.False(card.HasTypographyBlock);
        var graphic = Assert.Single(card.LeadingBlocks);
        Assert.Equal(GalleryEditorBlockKind.Graphic, graphic.Kind);
        var arrangement = Assert.Single(card.TrailingBlocks);
        Assert.Equal(GalleryEditorBlockKind.Arrangement, arrangement.Kind);
    }

    [Fact]
    public void Card_heading_summarises_the_object_and_the_color_value_accepts_typed_hex()
    {
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target     = new NodeCapabilityTarget { NodeId = "camera-model" };
        var content = Editor(target,
            new GalleryValue<DesignTextContent>(new DesignTextContent
            {
                Segments = [new MetadataBinding { Field = MetadataFieldNames.CameraModel }],
            }), property: "text.content");
        var color = Editor(target, new GalleryValue<ForegroundSpec>(new SolidForeground { Color = "#FF1A1A1A" }),
            property: "text.foreground");
        GalleryFieldEditorViewModel[] fields = [content, color];
        var metadata = new ImageMetadata
        {
            CameraMake = "SONY", CameraModel = "ILCE-7M4", Aperture = 2.8, ShutterSpeedSeconds = 0.004m
        };
        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, LocalizationService.English,
            metadata: metadata);

        Assert.StartsWith("ILCE-7M4", card.Summary);
        Assert.False(card.IsModified);
        var option = Assert.Single(content.ChipFieldOptions, item => item.Field == MetadataFieldNames.CameraModel);
        Assert.Equal("ILCE-7M4", option.Detail);
        Assert.True(option.IsChecked);
        Assert.Equal("ILCE-7M4", Assert.Single(content.TextChips).Detail);
        Assert.Equal("f/2.8",
            GalleryMetadataPreview.Format(metadata, MetadataFieldNames.ExposureAperture,
                System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("1/250s",
            GalleryMetadataPreview.Format(metadata, MetadataFieldNames.ExposureShutterSpeed,
                System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("SONY",
            GalleryMetadataPreview.Format(new ImageMetadata { CameraMake = "Sony" }, MetadataFieldNames.CameraMake,
                System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("NIKON",
            GalleryMetadataPreview.Format(new ImageMetadata { CameraMake = "NIKON CORPORATION" },
                MetadataFieldNames.CameraMake, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("CANON",
            GalleryMetadataPreview.Format(new ImageMetadata { CameraMake = "Canon" }, MetadataFieldNames.CameraMake,
                System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal("1A1A1A", card.ForegroundHex);
        Assert.False(card.TrySetForegroundHex("12345"));
        Assert.False(card.TrySetForegroundHex("#GG0000"));
        Assert.Equal("1A1A1A", card.ForegroundHex);
        Assert.True(card.TrySetForegroundHex("#f80"));
        Assert.Equal("FF8800", card.ForegroundHex);
        Assert.True(card.TrySetForegroundHex("80336699"));
        Assert.Equal("80336699", card.ForegroundHex);
        Assert.True(card.IsModified);
    }

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, GalleryOverrideValue current,
        string? group = null,
        string property = "text.font.weight") =>
        new(
            new GalleryEditableField(target,
                new CapabilityRule
                {
                    Target = target, Property = property, Mode = CapabilityMode.Editable, DisplayGroup = group
                }),
            current, _ => Task.CompletedTask, _ => Task.CompletedTask, LocalizationService.English);
}
