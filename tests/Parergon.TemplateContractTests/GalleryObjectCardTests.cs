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

    [Fact]
    public void Card_classification_follows_exposed_hierarchy_dominance_and_option_b_mixing()
    {
        var zh = new LocalizationService("zh-CN", preferencePath: null);
        var en = LocalizationService.English;

        static DesignTextContent TextOf(params DesignTextSegment[] segments) => new() { Segments = [.. segments] };
        static MetadataBinding Field(string name) => name == GalleryTextFieldCatalog.GpsCoordinates
            ? new MetadataBinding { Field = MetadataFieldNames.GpsLatitude, Formatter = new GpsCoordinatesFormatter() }
            : new MetadataBinding { Field = name };
        static LiteralSegment Lit(string value) => new() { Value = value };

        // 1. 纯字面与空文本
        Assert.Equal(("自定义文字", GalleryCardIconKind.CustomText),
            Classify(TextOf(Lit("TRAVEL JOURNAL")), zh));
        Assert.Equal(("Custom text", GalleryCardIconKind.CustomText),
            Classify(TextOf(Lit("TRAVEL JOURNAL")), en));
        Assert.Equal(("文字", GalleryCardIconKind.CustomText),
            Classify(TextOf(), zh));

        // 2. 单字段与通用细分图标
        Assert.Equal(("相机型号", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel)), zh));
        Assert.Equal(("拍摄时间", GalleryCardIconKind.Time),
            Classify(TextOf(Field(MetadataFieldNames.CaptureDateTimeOriginal)), zh));
        Assert.Equal(("GPS 坐标", GalleryCardIconKind.Location),
            Classify(TextOf(Field(GalleryTextFieldCatalog.GpsCoordinates)), zh));
        Assert.Equal(("作者", GalleryCardIconKind.Author),
            Classify(TextOf(Field(MetadataFieldNames.AuthorArtist)), zh));
        // 字面修饰词不抢占元数据主类
        Assert.Equal(("相机型号", GalleryCardIconKind.Gear),
            Classify(TextOf(Lit("Shot on"), Field(MetadataFieldNames.CameraModel)), zh));

        // 3. 同大类嵌套（窄规则优先）
        Assert.Equal(("型号", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.LensModel)), zh));
        Assert.Equal(("相机", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraMake), Field(MetadataFieldNames.CameraModel)), zh));
        Assert.Equal(("镜头", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.LensMake), Field(MetadataFieldNames.LensModel)), zh));
        Assert.Equal(("器材", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraMake), Field(MetadataFieldNames.LensModel)), zh));
        Assert.Equal(("器材", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraMake), Field(MetadataFieldNames.CameraModel),
                Field(MetadataFieldNames.LensModel)), zh));
        Assert.Equal(("拍摄参数", GalleryCardIconKind.Exposure),
            Classify(TextOf(Field(MetadataFieldNames.ExposureFocalLength),
                Field(MetadataFieldNames.ExposureFocalLength35mm)), zh));
        Assert.Equal(("拍摄参数", GalleryCardIconKind.Exposure),
            Classify(TextOf(Field(MetadataFieldNames.ExposureAperture), Field(MetadataFieldNames.ExposureShutterSpeed),
                Field(MetadataFieldNames.ExposureIso)), zh));
        Assert.Equal(("通用", GalleryCardIconKind.General),
            Classify(TextOf(Field(MetadataFieldNames.AuthorArtist),
                Field(MetadataFieldNames.CaptureDateTimeOriginal)), zh));
        Assert.Equal(("General", GalleryCardIconKind.General),
            Classify(TextOf(Field(MetadataFieldNames.AuthorArtist),
                Field(MetadataFieldNames.CaptureDateTimeOriginal)), en));

        // 4. 跨大类：2:1 / 4:1 主导归主导大类；1:1 按选项 B 直列；3+ 项均匀混搭归「自定义」
        Assert.Equal(("相机型号 · 焦距", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel),
                Field(MetadataFieldNames.ExposureFocalLength)), zh));
        Assert.Equal(("拍摄参数", GalleryCardIconKind.Exposure),
            Classify(TextOf(Field(MetadataFieldNames.ExposureFocalLength), Field(MetadataFieldNames.ExposureAperture),
                Field(MetadataFieldNames.CameraModel)), zh));
        Assert.Equal(("器材", GalleryCardIconKind.Gear),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.LensModel),
                Field(MetadataFieldNames.ExposureFocalLength)), zh));
        Assert.Equal(("自定义", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.ExposureFocalLength),
                Field(MetadataFieldNames.CaptureDateTimeOriginal)), zh));
        Assert.Equal(("Custom", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.ExposureFocalLength),
                Field(MetadataFieldNames.CaptureDateTimeOriginal)), en));
        Assert.Equal(("自定义", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.LensModel),
                Field(MetadataFieldNames.ExposureAperture), Field(MetadataFieldNames.ExposureShutterSpeed)), zh));
        Assert.Equal(("自定义", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.ExposureFocalLength), Field(MetadataFieldNames.ExposureAperture),
                Field(MetadataFieldNames.CameraModel), Field(MetadataFieldNames.CaptureDateTimeOriginal)), zh));

        // 5. 未暴露字段：单字段仍展示名称，多字段不参与暴露大类合并
        Assert.Equal(("曝光补偿", GalleryCardIconKind.Exposure),
            Classify(TextOf(Field(MetadataFieldNames.ExposureCompensation)), zh));
        Assert.Equal(("自定义", GalleryCardIconKind.Mixed),
            Classify(TextOf(Field(MetadataFieldNames.ExposureCompensation), Field(MetadataFieldNames.ExposureFlash),
                Field(MetadataFieldNames.ColorWhiteBalance)), zh));

        static (string?, GalleryCardIconKind) Classify(DesignTextContent content, ILocalizationService loc)
        {
            var result = GalleryCardNames.ClassifyText(content, loc);
            return (result.Name, result.IconKind);
        }
    }

    [Fact]
    public void Live_editing_updates_title_icon_and_summary_while_preserving_explicit_author_display_name()
    {
        var zh         = new LocalizationService("zh-CN", preferencePath: null);
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var target     = new NodeCapabilityTarget { NodeId = "camera-model" };
        var content = Editor(target,
            new GalleryValue<DesignTextContent>(new DesignTextContent
            {
                Segments = [new LiteralSegment { Value = "TRAVEL JOURNAL" }],
            }), property: "text.content", localization: zh);
        var anchor = Editor(target, new GalleryValue<OverlayAnchor>(OverlayAnchor.BottomCenter),
            property: "placement.anchor", localization: zh, definition: definition);
        GalleryFieldEditorViewModel[] fields = [content, anchor];

        using var card = new GalleryObjectCardViewModel(fields, fields, definition, null, zh,
            metadata: new ImageMetadata { CameraModel = "ILCE-7M4" });
        Assert.Equal("自定义文字", card.Name);
        Assert.Equal(GalleryCardIconKind.CustomText, card.IconKind);
        Assert.Equal("TRAVEL JOURNAL · 下中", card.Summary);

        // 实时切换折叠锚点会同步刷新副标题中的方位摘要。
        anchor.SelectAnchor(anchor.AnchorOptions.Single(option => option.Anchor == OverlayAnchor.TopRight));
        Assert.Equal("TRAVEL JOURNAL · 右上", card.Summary);

        // 实时删掉字面文本并改为拍摄时间（照片无拍摄时间）→ 标题与图标切换，且副标题不重复显示字段名。
        content.RemoveChip(content.TextChips[0]);
        Assert.Equal("文字", card.Name);
        Assert.Equal(GalleryCardIconKind.CustomText, card.IconKind);

        content.ToggleChipField(MetadataFieldNames.CaptureDateTimeOriginal);
        Assert.Equal("拍摄时间", card.Name);
        Assert.Equal(GalleryCardIconKind.Time, card.IconKind);
        Assert.Equal("右上", card.Summary);

        // 再加入焦距与光圈（2:1 拍摄参数主导）→ 标题与图标实时切为「拍摄参数」。
        content.ToggleChipField(MetadataFieldNames.ExposureFocalLength);
        content.ToggleChipField(MetadataFieldNames.ExposureAperture);
        Assert.Equal("拍摄参数", card.Name);
        Assert.Equal(GalleryCardIconKind.Exposure, card.IconKind);

        // 若节点在 Studio 中设置了显式 DisplayName，标题保持作者命名不变，但图标仍随实时内容联动。
        var root = Assert.IsType<ContainerNode>(definition.InfoBars[0].Root);
        var namedDefinition = definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with
                {
                    Root = root with
                    {
                        Children =
                        [
                            root.Children[0] with
                            {
                                Node = root.Children[0].Node with { DisplayName = "作者定制标题" }
                            }
                        ]
                    }
                }
            ]
        };
        using var namedCard = new GalleryObjectCardViewModel([content], [content], namedDefinition, null, zh);
        Assert.Equal("作者定制标题", namedCard.Name);
        Assert.Equal(GalleryCardIconKind.Exposure, namedCard.IconKind);
        content.LiteralText = "HELLO";
        Assert.Equal("作者定制标题", namedCard.Name);
        Assert.Equal(GalleryCardIconKind.CustomText, namedCard.IconKind);
    }

    [Fact]
    public void Composite_card_disambiguates_duplicate_row_labels_and_updates_live_classification()
    {
        var zh = new LocalizationService("zh-CN", preferencePath: null);
        var definition = StudioTestFixtures.Document().CurrentRevision.Snapshot.Definition;
        var root       = Assert.IsType<ContainerNode>(definition.InfoBars[0].Root);
        var row1Node   = new TextNode { NodeId = "row-1", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "LINE 1" }] } };
        var row2Node   = new TextNode { NodeId = "row-2", Content = new DesignTextContent { Segments = [new LiteralSegment { Value = "LINE 2" }] } };
        var cardNode = new ContainerNode
        {
            NodeId   = "custom-card",
            AsCard   = true,
            Layout   = new StackLayout { Direction = StackDirection.Vertical },
            Children = [new ChildSlot { Node = row1Node }, new ChildSlot { Node = row2Node }],
        };
        var withComposite = definition with
        {
            InfoBars =
            [
                definition.InfoBars[0] with { Root = root with { Children = [new ChildSlot { Node = cardNode }] } }
            ]
        };

        var row1Content = Editor(new NodeCapabilityTarget { NodeId = "row-1" },
            new GalleryValue<DesignTextContent>(row1Node.Content), property: "text.content", localization: zh);
        var row2Content = Editor(new NodeCapabilityTarget { NodeId = "row-2" },
            new GalleryValue<DesignTextContent>(row2Node.Content), property: "text.content", localization: zh);
        var allFields = new[] { row1Content, row2Content };
        var row1Card  = new GalleryObjectCardViewModel([row1Content], allFields, withComposite, null, zh);
        var row2Card  = new GalleryObjectCardViewModel([row2Content], allFields, withComposite, null, zh);
        using var composite = new GalleryObjectCardViewModel([], allFields, withComposite, null, zh,
            target: new NodeCapabilityTarget { NodeId = "custom-card" }, rows: [row1Card, row2Card]);

        Assert.Equal("自定义文字", composite.Name);
        Assert.Equal(GalleryCardIconKind.CustomText, composite.IconKind);
        // 合并模式下两行重名自动编号消歧。
        Assert.Equal(["自定义文字 1", "自定义文字 2"], composite.MergedRows.Select(row => row.RowEditor!.Label));

        // 将第 2 行改为相机型号 → 2 项跨类按选项 B 直列，且行标签不再重名、取消序号。
        row2Content.MetadataField = MetadataFieldNames.CameraModel;
        Assert.Equal("自定义文字 · 相机型号", composite.Name);
        Assert.Equal(GalleryCardIconKind.Mixed, composite.IconKind);
        Assert.Equal(["自定义文字", "相机型号"], composite.MergedRows.Select(row => row.RowEditor!.Label));

        // 第 2 行再加焦距 → 1 自定义文字 + 1 器材 + 1 拍摄参数（均匀 1:1:1）→ 「自定义」。
        row2Content.ToggleChipField(MetadataFieldNames.ExposureFocalLength);
        Assert.Equal("自定义", composite.Name);
        Assert.Equal(GalleryCardIconKind.Mixed, composite.IconKind);
    }

    private static GalleryFieldEditorViewModel Editor(CapabilityTarget target, GalleryOverrideValue current,
        string? group = null,
        string property = "text.font.weight",
        ILocalizationService? localization = null,
        TemplateDefinition? definition = null) =>
        new(
            new GalleryEditableField(target,
                new CapabilityRule
                {
                    Target = target, Property = property, Mode = CapabilityMode.Editable, DisplayGroup = group
                }),
            current, _ => Task.CompletedTask, _ => Task.CompletedTask, localization ?? LocalizationService.English,
            definition: definition);
}
