using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.Images;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentEditingTests {
    [Fact]
    public void Content_source_can_change_metadata_to_literal_without_mutating_template() {
        var template = LoadClassic();
        var templateContent = GetTextItem(template, "lens-model").Content;
        var target = TextTarget(template, "lens-model");
        var service = CreateService();

        var result = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([SourceCapability(target, MetadataFieldNames.LensModel)]),
            4,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new LiteralText { Priority = 500, Value = "NIKKOR" }],
                }),
                new WatermarkPropertyTarget("bottom-info", "lens-model")));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        var effectiveText = GetEffectiveText(result.CandidateEffectiveTemplate!, "lens-model");
        var literal = Assert.IsType<LiteralText>(Assert.Single(effectiveText.Content.Segments));
        Assert.Equal("NIKKOR", literal.Value);
        Assert.IsType<MetadataField>(Assert.Single(templateContent.Segments));
        Assert.Equal(5, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
    }

    [Fact]
    public void Content_source_can_change_literal_to_metadata_and_preserves_template_structure() {
        var template = LoadClassic();
        var item = GetTextItem(template, "lens-model");
        var target = TextTarget(template, "lens-model");
        var service = CreateService();

        var result = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([SourceCapability(
                target,
                MetadataFieldNames.LensModel,
                MetadataFieldNames.CameraModel)]),
            0,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new MetadataField {
                        Priority = item.Content.Segments[0].Priority,
                        Source = MetadataFieldNames.CameraModel,
                    }],
                }),
                new WatermarkPropertyTarget("bottom-info", "lens-model")));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        var metadata = Assert.IsType<MetadataField>(Assert.Single(
            GetEffectiveText(result.CandidateEffectiveTemplate!, "lens-model").Content.Segments));
        Assert.Equal(MetadataFieldNames.CameraModel, metadata.Source);
        Assert.Equal(item.Content.Separator, GetEffectiveText(
            result.CandidateEffectiveTemplate!,
            "lens-model").Content.Separator);
    }

    [Fact]
    public void Every_content_slot_can_replace_tokens_and_custom_mode_disables_auto_separator() {
        var template = LoadClassic();
        var target = LeafTarget(template, "shooting-metadata", "shooting-params");
        var sourceCapability = SourceCapability(
            target,
            MetadataFieldNames.ExposureFocalLength,
            MetadataFieldNames.ExposureAperture,
            MetadataFieldNames.ExposureShutterSpeed,
            MetadataFieldNames.ExposureIso,
            MetadataFieldNames.CaptureDateTimeOriginal);
        var service = CreateService();
        var segments = new List<TextSegment> {
            new MetadataField {
                Priority = 42,
                Source = MetadataFieldNames.ExposureFocalLength,
                Prefix = "should be cleared",
                Suffix = "should be cleared",
                Fallback = "should be cleared",
            },
            new LiteralText {
                Priority = 41,
                Value = "mm",
            },
            new MetadataField {
                Priority = 40,
                Source = MetadataFieldNames.CaptureDateTimeOriginal,
                DateFormat = "yyyy",
            },
        };

        var accepted = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([sourceCapability]),
            0,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Separator = ",",
                    Segments = segments,
                }, ContentMode.Custom),
                new WatermarkPropertyTarget(
                    "bottom-info",
                    null,
                    "shooting-metadata",
                    "shooting-params")));

        Assert.True(accepted.Status == PropertyEditStatus.Committed, accepted.Error);
        var acceptedContent = GetLeaf(
            accepted.CandidateEffectiveTemplate!,
            "shooting-metadata",
            "shooting-params").Content;
        Assert.Equal(3, acceptedContent.Segments.Count);
        Assert.Equal(string.Empty, acceptedContent.Separator);
        Assert.Equal(1000, acceptedContent.Segments[0].Priority);
        Assert.Equal(999, acceptedContent.Segments[1].Priority);
        Assert.Equal(998, acceptedContent.Segments[2].Priority);
        Assert.Equal(
            MetadataFieldNames.ExposureFocalLength,
            Assert.IsType<MetadataField>(acceptedContent.Segments[0]).Source);
        var focalLength = Assert.IsType<MetadataField>(acceptedContent.Segments[0]);
        Assert.Null(focalLength.Prefix);
        Assert.Null(focalLength.Suffix);
        Assert.Null(focalLength.Fallback);
        var literal = Assert.IsType<LiteralText>(acceptedContent.Segments[1]);
        Assert.Equal("mm", literal.Value);
        var date = Assert.IsType<MetadataField>(acceptedContent.Segments[2]);
        Assert.Equal(MetadataFieldNames.CaptureDateTimeOriginal, date.Source);
        Assert.Equal("yyyy", date.DateFormat);
        Assert.Equal(ContentMode.Custom, accepted.CandidateOverrides!
            .InfoBars.Single().Leaves.Single().ContentMode);
    }

    [Fact]
    public void Standard_content_uses_slot_separator_policy_and_supports_inherit_explicit_and_none() {
        var template = LoadClassic();
        var target = TextTarget(template, "lens-model");
        var service = CreateService();
        var capabilities = new ResolvedCapabilitySet([
            SourceCapability(target, MetadataFieldNames.LensModel),
        ]);
        var identity = new WatermarkPropertyTarget("bottom-info", "lens-model");
        var content = new TextContent {
            Segments = [new MetadataField {
                Source = MetadataFieldNames.LensModel,
            }],
        };

        var global = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(
                    new SeparatorOverride(SeparatorOverrideMode.Explicit, " · ")),
                new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, global.Status);
        Assert.Equal(
            " · ",
            global.CandidateEffectiveTemplate!.InfoBars.Single().Items
                .OfType<EffectiveTextInfoBarItem>()
                .Single(item => item.Id == "lens-model")
                .Content.Separator);
        var infoBarOverride = Assert.Single(global.CandidateOverrides!.InfoBars);
        Assert.Equal(
            SeparatorOverrideMode.Explicit,
            infoBarOverride.DefaultSeparatorOverride!.Mode);

        var none = service.Apply(
            template,
            global.CandidateOverrides!,
            capabilities,
            global.Revision!.Value,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(
                    content,
                    ContentMode.Standard,
                    new SeparatorOverride(SeparatorOverrideMode.None)),
                identity));

        Assert.Equal(PropertyEditStatus.Committed, none.Status);
        Assert.Equal(
            string.Empty,
            none.CandidateEffectiveTemplate!.InfoBars.Single().Items
                .OfType<EffectiveTextInfoBarItem>()
                .Single(item => item.Id == "lens-model")
                .Content.Separator);

        var inherited = service.Apply(
            template,
            none.CandidateOverrides!,
            capabilities,
            none.Revision!.Value,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(
                    content,
                    ContentMode.Standard,
                    new SeparatorOverride(SeparatorOverrideMode.Inherit)),
                identity));

        Assert.Equal(PropertyEditStatus.Committed, inherited.Status);
        Assert.Equal(
            " · ",
            inherited.CandidateEffectiveTemplate!.InfoBars.Single().Items
                .OfType<EffectiveTextInfoBarItem>()
                .Single(item => item.Id == "lens-model")
                .Content.Separator);
        var inheritedSlot = Assert.Single(inherited.CandidateOverrides!.InfoBars.Single().Items);
        Assert.Equal("lens-model", inheritedSlot.ItemId);
        Assert.Equal(
            SeparatorOverrideMode.Inherit,
            inheritedSlot.SeparatorOverride!.Mode);

        var resetGlobal = service.Apply(
            template,
            inherited.CandidateOverrides!,
            capabilities,
            inherited.Revision!.Value,
            new PropertyEditCommand(
                new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(
                    new SeparatorOverride(SeparatorOverrideMode.Inherit)),
                new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, resetGlobal.Status);
        Assert.Empty(resetGlobal.CandidateOverrides!.InfoBars);
        Assert.Equal(
            " ",
            resetGlobal.CandidateEffectiveTemplate!.InfoBars.Single().Items
                .OfType<EffectiveTextInfoBarItem>()
                .Single(item => item.Id == "lens-model")
                .Content.Separator);
    }

    [Fact]
    public void Resetting_global_separator_removes_materialized_template_difference_but_keeps_content_override() {
        var template = LoadClassic();
        var infoBar = template.InfoBars.Single(infoBar => infoBar.Id == "bottom-info");
        var cameraItem = GetTextItem(template, "camera-model");
        infoBar.Items[infoBar.Items.IndexOf(cameraItem)] = new TextInfoBarItem {
            Id = cameraItem.Id,
            Order = cameraItem.Order,
            Row = cameraItem.Row,
            RowSpan = cameraItem.RowSpan,
            Column = cameraItem.Column,
            Optional = cameraItem.Optional,
            Active = cameraItem.Active,
            Content = new TextContent {
                Separator = " / ",
                Segments = cameraItem.Content.Segments
                    .Select(TextContentUtilities.CloneSegment)
                    .ToList(),
            },
            Font = cameraItem.Font,
        };
        var lensTarget = TextTarget(template, "lens-model");
        var cameraTarget = TextTarget(template, "camera-model");
        var service = CreateService();
        var capabilities = new ResolvedCapabilitySet([
            SourceCapability(lensTarget, MetadataFieldNames.LensModel),
            SourceCapability(
                cameraTarget,
                MetadataFieldNames.CameraModel,
                MetadataFieldNames.LensModel),
        ]);

        var global = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(
                    new SeparatorOverride(SeparatorOverrideMode.Explicit, " · ")),
                new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, global.Status);
        var materialized = Assert.Single(global.CandidateOverrides!.InfoBars);
        Assert.Contains(materialized.Items, item => item.ItemId == "camera-model");
        Assert.Equal(
            " / ",
            global.CandidateEffectiveTemplate!.InfoBars.Single().Items
                .OfType<EffectiveTextInfoBarItem>()
                .Single(item => item.Id == "camera-model")
                .Content.Separator);

        var content = service.Apply(
            template,
            global.CandidateOverrides,
            capabilities,
            global.Revision!.Value,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new MetadataField {
                        Source = MetadataFieldNames.LensModel,
                    }],
                }, ContentMode.Standard),
                new WatermarkPropertyTarget("bottom-info", "camera-model")));
        Assert.Equal(PropertyEditStatus.Committed, content.Status);

        var reset = service.Apply(
            template,
            content.CandidateOverrides!,
            capabilities,
            content.Revision!.Value,
            new PropertyEditCommand(
                new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(
                    new SeparatorOverride(SeparatorOverrideMode.Inherit)),
                new WatermarkPropertyTarget("bottom-info")));

        Assert.Equal(PropertyEditStatus.Committed, reset.Status);
        var resetInfoBar = Assert.Single(reset.CandidateOverrides!.InfoBars);
        var resetItem = Assert.Single(resetInfoBar.Items);
        Assert.Equal("camera-model", resetItem.ItemId);
        Assert.NotNull(resetItem.ContentOverride);
        Assert.Null(resetItem.SeparatorOverride);
        var effectiveCamera = reset.CandidateEffectiveTemplate!.InfoBars.Single().Items
            .OfType<EffectiveTextInfoBarItem>()
            .Single(item => item.Id == "camera-model");
        Assert.Equal(" / ", effectiveCamera.Content.Separator);
        Assert.Equal(
            MetadataFieldNames.LensModel,
            Assert.IsType<MetadataField>(Assert.Single(effectiveCamera.Content.Segments)).Source);
    }

    [Fact]
    public void Content_override_rejects_empty_token_lists_and_unsupported_metadata() {
        var template = LoadClassic();
        var target = TextTarget(template, "lens-model");
        var service = CreateService();
        var capabilities = new ResolvedCapabilitySet([
            SourceCapability(target, MetadataFieldNames.LensModel),
        ]);
        var identity = new WatermarkPropertyTarget("bottom-info", "lens-model");

        var empty = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent { Segments = [] }),
                identity));
        Assert.Equal(PropertyEditStatus.ValidationFailed, empty.Status);
        Assert.Contains("at least one token", empty.Error!, StringComparison.OrdinalIgnoreCase);

        var unsupported = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new MetadataField {
                        Source = MetadataFieldNames.CameraModel,
                    }],
                }),
                identity));
        Assert.Equal(PropertyEditStatus.ValidationFailed, unsupported.Status);
        Assert.Contains("not allowed", unsupported.Error!, StringComparison.OrdinalIgnoreCase);

        var invalidSeparator = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentDefaultSeparatorKey(),
                new ContentDefaultSeparatorValue(
                    new SeparatorOverride(SeparatorOverrideMode.Explicit, "bad\nseparator")),
                new WatermarkPropertyTarget("bottom-info")));
        Assert.Equal(PropertyEditStatus.ValidationFailed, invalidSeparator.Status);
        Assert.Contains("CR or LF", invalidSeparator.Error!, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ArgumentException>(() =>
            ContentSeparatorPolicyResolver.ValidateCustomSeparator(new string('x', 17)));
    }

    [Fact]
    public void Resetting_content_removes_the_sparse_override_and_empty_info_bar_shell() {
        var template = LoadClassic();
        var target = TextTarget(template, "lens-model");
        var service = CreateService();
        var capabilities = new ResolvedCapabilitySet([SourceCapability(target, MetadataFieldNames.LensModel)]);
        var identity = new WatermarkPropertyTarget("bottom-info", "lens-model");

        var changed = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new LiteralText { Priority = 500, Value = "custom" }],
                }),
                identity));
        Assert.True(changed.Status == PropertyEditStatus.Committed, changed.Error);

        var reset = service.Apply(
            template,
            changed.CandidateOverrides!,
            capabilities,
            changed.Revision!.Value,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(target.DefaultContent!),
                identity));

        Assert.True(reset.Status == PropertyEditStatus.Committed, reset.Error);
        Assert.Empty(reset.CandidateOverrides!.InfoBars);
    }

    [Fact]
    public void Combination_leaf_override_is_scoped_to_its_info_bar() {
        var template = LoadClassic();
        var target = LeafTarget(template, "shooting-metadata", "shoot-time");
        var current = target.DefaultContent!;
        var service = CreateService();

        var result = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([SourceCapability(
                target,
                MetadataFieldNames.CaptureDateTimeOriginal)]),
            2,
            new PropertyEditCommand(
                new ContentSourceKey(),
                new ContentTextValue(new TextContent {
                    Segments = [new MetadataField {
                        Priority = 500,
                        Source = MetadataFieldNames.CaptureDateTimeOriginal,
                        DateFormat = "yyyy",
                    }],
                }, ContentMode.Standard, new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    " | ")),
                new WatermarkPropertyTarget(
                    "bottom-info",
                    null,
                    "shooting-metadata",
                    "shoot-time")));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
        var leaf = GetLeaf(result.CandidateEffectiveTemplate!, "shooting-metadata", "shoot-time");
        var date = Assert.IsType<MetadataField>(Assert.Single(leaf.Content.Segments));
        Assert.Equal("yyyy", date.DateFormat);
        var infoBarOverride = Assert.Single(result.CandidateOverrides!.InfoBars);
        var leafOverride = Assert.Single(infoBarOverride.Leaves);
        Assert.Equal("shooting-metadata", leafOverride.CombinationItemId);
        Assert.Equal("shoot-time", leafOverride.LeafId);
        Assert.Equal(" | ", leaf.Content.Separator);
        Assert.Equal(
            SeparatorOverrideMode.Explicit,
            leafOverride.SeparatorOverride!.Mode);
        Assert.NotEqual(current.Separator, leaf.Content.Separator);
    }

    [Fact]
    public void Required_content_item_cannot_be_disabled() {
        var template = LoadClassic();
        var target = TextTarget(template, "lens-model");
        var definition = new CapabilityDefinition {
            PropertyKey = new ContentEnabledKey(),
            Mode = CapabilityMode.Editable,
            TargetInfoBarId = "bottom-info",
            TargetItemId = "lens-model",
        };

        var exception = Assert.Throws<CapabilityResolutionException>(() =>
            new CapabilityResolver().Resolve(template, [definition]));

        Assert.Contains("Optional", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(target);
    }

    [Fact]
    public void Optional_content_enabled_override_uses_existing_active_semantics_and_resets() {
        var template = LoadClassic();
        var infoBar = template.InfoBars.Single(infoBar => infoBar.Id == "bottom-info");
        var original = GetTextItem(template, "lens-model");
        infoBar.Items[0] = new TextInfoBarItem {
            Id = original.Id,
            Order = original.Order,
            Row = original.Row,
            RowSpan = original.RowSpan,
            Column = original.Column,
            Optional = true,
            Active = true,
            Content = original.Content,
            Font = original.Font,
        };

        var capabilities = new CapabilityResolver().Resolve(
            template,
            [new CapabilityDefinition {
                PropertyKey = new ContentEnabledKey(),
                Mode = CapabilityMode.Editable,
                TargetInfoBarId = "bottom-info",
                TargetItemId = "lens-model",
            }]);
        var service = CreateService();
        var identity = new WatermarkPropertyTarget("bottom-info", "lens-model");

        var disabled = service.Apply(
            template,
            new RuntimeTemplateOverrides(),
            capabilities,
            0,
            new PropertyEditCommand(
                new ContentEnabledKey(),
                new BoolValue(false),
                identity));

        Assert.Equal(PropertyEditStatus.Committed, disabled.Status);
        Assert.False(GetEffectiveText(disabled.CandidateEffectiveTemplate!, "lens-model").IsActive);

        var restored = service.Apply(
            template,
            disabled.CandidateOverrides!,
            capabilities,
            disabled.Revision!.Value,
            new PropertyEditCommand(
                new ContentEnabledKey(),
                new BoolValue(true),
                identity));

        Assert.Equal(PropertyEditStatus.Committed, restored.Status);
        Assert.Empty(restored.CandidateOverrides!.InfoBars);
    }

    [Fact]
    public void Content_section_apply_groups_slots_and_commits_one_candidate_revision() {
        var loaded = LoadClassicWithCapabilities();
        var template = loaded.Template;
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(template, new RuntimeTemplateOverrides());
        var draft = BuildClassicDraft(template, effective, " · ");
        var lensIndex = draft.InfoBars.Single().Slots.FindIndex(slot =>
            slot.Target.ItemId == "lens-model");
        var lensSlot = draft.InfoBars.Single().Slots[lensIndex];
        draft.InfoBars.Single().Slots[lensIndex] = new ContentSlotDraft {
            Target = lensSlot.Target,
            Content = new TextContent {
                Segments = [new LiteralText {
                    Priority = 1000,
                    Value = "Primary override",
                }],
            },
            Mode = ContentMode.Custom,
            Separator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            IsActive = true,
        };

        var service = new ContentSectionEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));
        var result = service.ApplyContentSection(
            template,
            new RuntimeTemplateOverrides(),
            effective,
            loaded.Capabilities,
            10,
            draft);

        Assert.True(
            result.Status == ContentSectionEditStatus.Committed,
            result.Error ?? result.Status.ToString());
        Assert.Equal(11, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        var infoBarOverride = Assert.Single(result.CandidateOverrides!.InfoBars);
        Assert.Equal("bottom-info", infoBarOverride.InfoBarId);
        Assert.Equal(
            SeparatorOverrideMode.Explicit,
            infoBarOverride.DefaultSeparatorOverride!.Mode);
        var effectiveLens = GetEffectiveText(result.CandidateEffectiveTemplate!, "lens-model");
        Assert.Equal(
            "Primary override",
            Assert.IsType<LiteralText>(Assert.Single(effectiveLens.Content.Segments)).Value);
        Assert.Equal(ContentMode.Custom, infoBarOverride.Items
            .Single(item => item.ItemId == "lens-model").ContentMode);
    }

    [Fact]
    public void Content_section_editor_enumerates_real_slots_and_keeps_missing_capabilities_read_only() {
        var loaded = LoadClassicWithCapabilities();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, new RuntimeTemplateOverrides());
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            static () => { });

        editor.Configure(
            loaded.Template,
            effective,
            new RuntimeTemplateOverrides(),
            loaded.Capabilities);

        var group = Assert.Single(editor.InfoBars);
        Assert.False(group.IsGroupNameVisible);
        Assert.Equal("bottom-info", group.InfoBarId);
        Assert.Equal(
            ["Primary", "Secondary", "Details", "Caption"],
            group.Slots.Select(slot => slot.DisplayName).ToArray());
        Assert.True(group.IsDefaultSeparatorEditable);
        Assert.Equal(
            new WatermarkPropertyTarget("bottom-info", "lens-model"),
            editor.SelectedContentTarget);
        editor.SelectContentTarget(new WatermarkPropertyTarget(
            "bottom-info",
            CombinationItemId: "shooting-metadata",
            LeafId: "shoot-time"));
        Assert.Equal(
            new WatermarkPropertyTarget(
                "bottom-info",
                CombinationItemId: "shooting-metadata",
                LeafId: "shoot-time"),
            editor.SelectedContentTarget);
        Assert.True(group.Slots.Single(slot => slot.DisplayName == "Caption").IsSelected);

        using var readOnlyEditor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            static () => { });
        readOnlyEditor.Configure(
            loaded.Template,
            effective,
            new RuntimeTemplateOverrides(),
            ResolvedCapabilitySet.Empty);

        var readOnlyGroup = Assert.Single(readOnlyEditor.InfoBars);
        Assert.False(readOnlyGroup.IsDefaultSeparatorEditable);
        Assert.All(readOnlyGroup.Slots, slot => Assert.True(slot.IsReadOnly));
    }

    [Theory]
    [InlineData(SeparatorOverrideMode.Inherit, null)]
    [InlineData(SeparatorOverrideMode.None, null)]
    [InlineData(SeparatorOverrideMode.Explicit, " / ")]
    [InlineData(SeparatorOverrideMode.Explicit, " # ")]
    public void Refreshing_separator_options_preserves_selection_during_combobox_binding_updates(
        SeparatorOverrideMode mode,
        string? value) {
        var loaded = LoadClassicWithCapabilities();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            static () => { });
        editor.Configure(loaded.Template, effective, new RuntimeTemplateOverrides(), loaded.Capabilities);
        var slot = editor.SelectedSlot!;
        Assert.Equal("Default(Space)", slot.SelectedSeparator!.DisplayName);
        slot.SelectedSeparator = slot.SeparatorOptions.FirstOrDefault(option => !option.IsCustom
                && option.Override.Mode == mode && option.Override.Value == value)
            ?? slot.SeparatorOptions.Single(option => option.IsCustom);
        if (slot.IsCustomSeparatorVisible) {
            slot.CustomSeparator = value!;
        }
        var previousSelection = slot.SelectedSeparator;
        var wasDirty = editor.IsDirty;
        slot.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(slot.SeparatorOptions)) {
                // Match the TwoWay ComboBox clearing and stale values observed during ItemsSource refresh.
                slot.SelectedSeparator = null;
                slot.SelectedSeparator = previousSelection;
            }
        };

        slot.UpdateDefaultSeparator(" ");

        var selection = Assert.IsType<SeparatorOptionViewModel>(slot.SelectedSeparator);
        Assert.Contains(selection, slot.SeparatorOptions);
        Assert.Equal(mode, selection.Override.Mode);
        Assert.Equal(value, slot.BuildDraft().Separator.Value);
        Assert.Equal(wasDirty, editor.IsDirty);
        if (mode == SeparatorOverrideMode.Inherit) {
            Assert.Equal("Default(Space)", selection.DisplayName);
        }
    }

    [Fact]
    public void Content_section_editor_uses_multiple_info_bar_groups_and_clear_all_stays_in_draft() {
        var template = LoadClassic();
        var source = GetTextItem(template, "lens-model");
        template.InfoBars.Add(new InfoBar {
            Id = "side-info",
            DefaultFontId = "font.pingfang-sc.regular",
            Items = [new TextInfoBarItem {
                Id = "caption",
                Order = 0,
                Row = 0,
                Column = InfoBarColumn.Center,
                Content = TextContentUtilities.Clone(source.Content),
                Font = source.Font,
            }],
        });
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(template, new RuntimeTemplateOverrides());
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            static () => { });
        editor.Configure(
            template,
            effective,
            new RuntimeTemplateOverrides(),
            ResolvedCapabilitySet.Empty);

        Assert.Equal(["bottom-info", "side-info"], editor.InfoBars
            .Select(infoBar => infoBar.InfoBarId).ToArray());
        Assert.All(editor.InfoBars, infoBar => Assert.True(infoBar.IsGroupNameVisible));
        Assert.Equal([4, 1], editor.InfoBars
            .Select(infoBar => infoBar.Slots.Count).ToArray());

        var slot = editor.InfoBars[0].Slots[0];
        Assert.False(slot.CanReset);
        var initialTokenCount = slot.Tokens.Count;
        slot.ClearAllCommand.Execute(null);
        Assert.Equal(initialTokenCount, slot.Tokens.Count);

        using var editableEditor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            static () => { });
        var loaded = LoadClassicWithCapabilities();
        var editableEffective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, new RuntimeTemplateOverrides());
        editableEditor.Configure(
            loaded.Template,
            editableEffective,
            new RuntimeTemplateOverrides(),
            loaded.Capabilities);
        var editableSlot = editableEditor.InfoBars.Single().Slots[0];
        Assert.False(editableSlot.Tokens[0].CanDelete);
        editableSlot.Tokens[0].RemoveCommand.Execute(null);
        Assert.Single(editableSlot.Tokens);
        editableSlot.ClearAllCommand.Execute(null);
        Assert.Empty(editableSlot.Tokens);
        var customText = Assert.Single(
            editableSlot.PickerOptions,
            option => option.Kind == ContentPickerItemKind.CustomText);
        editableSlot.ApplyOption(customText);
        Assert.True(editableSlot.IsSimpleCustomTextVisible);
        editableSlot.SimpleCustomText = "Custom caption";
        Assert.Equal("Custom caption", editableSlot.SimpleCustomText);
    }

    [Fact]
    public void Content_section_reset_clears_text_overrides_atomically_and_preserves_unrelated_state() {
        var template = LoadClassic();
        var customContent = new TextContent {
            Separator = " | ",
            Segments = [new LiteralText {
                Priority = 700,
                Value = "custom",
            }],
        };
        var current = new RuntimeTemplateOverrides {
            BackgroundModeOverride = BackgroundMode.Black,
            BackgroundBlurOverride = NormalizedIntensity.FromPercent(73m),
            Frame = new FrameRuntimeOverrides {
                Top = new FrameSideRuntimeOverride {
                    Percent = 7m,
                    Color = new ArgbColor(255, 10, 20, 30),
                },
            },
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                DefaultSeparatorOverride = new SeparatorOverride(
                    SeparatorOverrideMode.Explicit,
                    " / "),
                Items = [
                    new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model",
                        Active = true,
                        FontId = "font.montserrat.bold",
                        FontSizePt = 18m,
                        Color = new ArgbColor(255, 1, 2, 3),
                        ContentOverride = TextContentUtilities.Clone(customContent),
                        ContentMode = ContentMode.Custom,
                        SeparatorOverride = new SeparatorOverride(
                            SeparatorOverrideMode.Explicit,
                            " ~ "),
                    },
                    new InfoBarItemRuntimeOverride {
                        ItemId = "primary-logo",
                        LogoHeightLogical = 48m,
                        AssetId = "brand.nikon",
                    },
                ],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata",
                    LeafId = "shooting-params",
                    FontId = "font.montserrat.bold",
                    FontSizePt = 20m,
                    Color = new ArgbColor(255, 4, 5, 6),
                    ContentOverride = TextContentUtilities.Clone(customContent),
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(
                        SeparatorOverrideMode.Explicit,
                        " + "),
                }],
            }],
        };
        var service = new ContentSectionEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));

        Assert.True(ContentSectionEditService.HasContentSectionOverrides(template, current));

        var result = service.ResetContentSection(template, current, 41);

        Assert.True(
            result.Status == ContentSectionEditStatus.Committed,
            result.Error ?? result.Status.ToString());
        Assert.Equal(42, result.Revision);
        Assert.Equal(PreviewImpact.Composition, result.PreviewImpact);
        var candidate = result.CandidateOverrides!;
        Assert.Equal(BackgroundMode.Black, candidate.BackgroundModeOverride);
        Assert.Equal(NormalizedIntensity.FromPercent(73m), candidate.BackgroundBlurOverride);
        Assert.Equal(7m, candidate.Frame!.Top!.Percent);
        Assert.Equal(new ArgbColor(255, 10, 20, 30), candidate.Frame.Top.Color);

        var infoBarOverride = Assert.Single(candidate.InfoBars);
        Assert.Equal("bottom-info", infoBarOverride.InfoBarId);
        Assert.Null(infoBarOverride.DefaultSeparatorOverride);
        var logoOverride = Assert.Single(infoBarOverride.Items);
        Assert.Equal("primary-logo", logoOverride.ItemId);
        Assert.Equal(48m, logoOverride.LogoHeightLogical);
        Assert.Equal("brand.nikon", logoOverride.AssetId);
        Assert.Empty(infoBarOverride.Leaves);

        Assert.False(ContentSectionEditService.HasContentSectionOverrides(template, candidate));
        var effective = result.CandidateEffectiveTemplate!;
        var defaultLens = GetTextItem(template, "lens-model");
        var effectiveLens = GetEffectiveText(effective, "lens-model");
        Assert.Equal(TemplateFontIdResolver.Resolve(defaultLens.Font.FontId,
            template.InfoBars.Single(infoBar => infoBar.Id == "bottom-info").DefaultFontId), effectiveLens.Font.FontId);
        Assert.Equal(defaultLens.Font.FontSizePt, effectiveLens.Font.FontSizePt);
        Assert.Null(defaultLens.Font.Color);
        Assert.True(effectiveLens.Font.AutoForeground);
        Assert.Equal(
            MetadataFieldNames.LensModel,
            Assert.IsType<MetadataField>(Assert.Single(effectiveLens.Content.Segments)).Source);
        Assert.Equal(
            48m,
            effective.InfoBars.Single().Items
                .OfType<EffectiveLogoInfoBarItem>()
                .Single(item => item.Id == "primary-logo")
                .LogoHeightLogical);
    }

    [Fact]
    public void Content_section_editor_exposes_discard_and_reset_state_separately() {
        var loaded = LoadClassicWithCapabilities();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model",
                        FontSizePt = 16m,
                    }],
                }],
            });
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "lens-model",
                    FontSizePt = 16m,
                }],
            }],
        };
        var discarded = false;
        var reset = false;
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(),
            () => discarded = true,
            resetSection: () => reset = true);

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);

        Assert.False(editor.CanDiscard);
        Assert.True(editor.CanReset);
        editor.ResetCommand.Execute(null);
        Assert.True(reset);

        var slot = editor.InfoBars.Single().Slots.Single(slot =>
            slot.Target.ItemId == "lens-model");
        slot.ToggleField(MetadataFieldNames.CameraModel);
        Assert.True(editor.IsDirty);
        Assert.True(editor.CanDiscard);
        editor.DiscardDraftCommand.Execute(null);
        Assert.True(discarded);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Content_section_revision_overflow_preserves_atomic_failure_and_no_change(
        bool reset, bool hasChanges) {
        var loaded = LoadClassicWithCapabilities();
        var current = reset && hasChanges
            ? new RuntimeTemplateOverrides {
                InfoBars = [new InfoBarRuntimeOverride {
                    InfoBarId = "bottom-info",
                    Items = [new InfoBarItemRuntimeOverride {
                        ItemId = "lens-model", FontSizePt = 18m,
                    }],
                }],
            }
            : new RuntimeTemplateOverrides();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var effective = builder.Build(loaded.Template, current);
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(), builder);
        var draft = BuildClassicDraft(loaded.Template, effective, hasChanges
            ? " · "
            : ContentSeparatorPolicyResolver.GetTemplateDefaultSeparator(loaded.Template.InfoBars.Single()));
        var result = reset
            ? service.ResetContentSection(loaded.Template, current, long.MaxValue)
            : service.ApplyContentSection(loaded.Template, current, effective,
                loaded.Capabilities, long.MaxValue, draft);

        Assert.Equal(hasChanges ? ContentSectionEditStatus.ValidationFailed : ContentSectionEditStatus.NoChange,
            result.Status);
        Assert.Equal(hasChanges ? new OverflowException().Message : null, result.Error);
        Assert.Null(result.ErrorTarget);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        if (reset && hasChanges) {
            Assert.Equal(18m, Assert.Single(Assert.Single(current.InfoBars).Items).FontSizePt);
        } else {
            Assert.Empty(current.InfoBars);
        }
    }

    [Fact]
    public void Content_source_rejects_a_null_requested_target_without_mutating_current_state() {
        var template = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var result = CreateService().Apply(template, current,
            new ResolvedCapabilitySet([SourceCapability(TextTarget(template, "lens-model"))]), 8,
            new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                Segments = [new LiteralText { Value = "Changed" }],
            }), null));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains("requested content target", result.Error!, StringComparison.Ordinal);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false, 0, "BOTTOM-INFO")]
    [InlineData(false, 0, "")]
    [InlineData(false, 0, null)]
    [InlineData(false, 1, "LENS-MODEL")]
    [InlineData(false, 1, "")]
    [InlineData(false, 1, null)]
    [InlineData(false, 2, "")]
    [InlineData(false, 3, "")]
    [InlineData(true, 0, "BOTTOM-INFO")]
    [InlineData(true, 1, "")]
    [InlineData(true, 2, "SHOOTING-METADATA")]
    [InlineData(true, 2, "")]
    [InlineData(true, 2, null)]
    [InlineData(true, 3, "SHOOT-TIME")]
    [InlineData(true, 3, "")]
    [InlineData(true, 3, null)]
    public void Content_source_requires_exact_ordinal_identity_in_all_four_fields(
        bool isLeaf, int field, string? replacement) {
        var template = LoadClassic();
        var target = isLeaf
            ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        var identity = new WatermarkPropertyTarget(
            target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId);
        var requested = ChangeTargetField(identity, field, replacement);
        var current = new RuntimeTemplateOverrides();
        var result = CreateService().Apply(template, current,
            new ResolvedCapabilitySet([SourceCapability(target)]), 8,
            new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                Segments = [new LiteralText { Value = "Changed" }],
            }), requested));

        Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
        Assert.Contains("requested content target", result.Error!, StringComparison.Ordinal);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false, CapabilityMode.Editable)]
    [InlineData(false, CapabilityMode.Fixed)]
    [InlineData(false, CapabilityMode.Hidden)]
    [InlineData(true, CapabilityMode.Editable)]
    [InlineData(true, CapabilityMode.Fixed)]
    [InlineData(true, CapabilityMode.Hidden)]
    public void Content_source_skips_wrong_identities_and_preserves_first_matching_capability_order(
        bool isLeaf, CapabilityMode firstMatchingMode) {
        var template = LoadClassic();
        var target = isLeaf
            ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        var matching = SourceCapability(target);
        var capabilities = new ResolvedCapabilitySet([
            matching with { Mode = CapabilityMode.Fixed, Target = target with { InfoBarId = "BOTTOM-INFO" } },
            matching with { Mode = firstMatchingMode },
            matching with { Mode = firstMatchingMode == CapabilityMode.Editable ? CapabilityMode.Fixed : CapabilityMode.Editable },
        ]);
        var current = new RuntimeTemplateOverrides();
        var result = CreateService().Apply(template, current, capabilities, 8,
            new PropertyEditCommand(new ContentSourceKey(), new ContentTextValue(new TextContent {
                Segments = [new LiteralText { Value = "Changed" }],
            }), new WatermarkPropertyTarget(
                target.InfoBarId, target.ItemId, target.CombinationItemId, target.LeafId)));

        if (firstMatchingMode == CapabilityMode.Editable) {
            Assert.True(result.Status == PropertyEditStatus.Committed, result.Error);
            Assert.Equal(9, result.Revision);
            var content = isLeaf
                ? GetLeaf(result.CandidateEffectiveTemplate!, "shooting-metadata", "shoot-time").Content
                : GetEffectiveText(result.CandidateEffectiveTemplate!, "lens-model").Content;
            Assert.Equal("Changed", Assert.IsType<LiteralText>(Assert.Single(content.Segments)).Value);
        } else {
            Assert.Equal(PropertyEditStatus.ValidationFailed, result.Status);
            Assert.Contains($"mode: {firstMatchingMode}", result.Error!, StringComparison.Ordinal);
            Assert.Null(result.CandidateOverrides);
            Assert.Null(result.CandidateEffectiveTemplate);
            Assert.Null(result.Revision);
            Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        }

        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    public void Content_section_matches_only_identity_and_keeps_wrong_identity_slots_read_only(
        bool isLeaf, int changedField) {
        var loaded = LoadClassicWithCapabilities();
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var current = new RuntimeTemplateOverrides();
        var effective = builder.Build(loaded.Template, current);
        var draft = BuildClassicDraft(loaded.Template, effective, " ");
        var group = draft.InfoBars.Single();
        var slotIndex = group.Slots.FindIndex(slot =>
            isLeaf ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
        var original = group.Slots[slotIndex];
        group.Slots[slotIndex] = new ContentSlotDraft {
            Target = original.Target,
            Content = new TextContent { Segments = [new LiteralText { Value = "Changed" }] },
            Mode = ContentMode.Standard,
            Separator = original.Separator,
            IsActive = original.IsActive,
        };
        var identity = original.Target;
        var replacement = changedField switch {
            0 => identity.InfoBarId!.ToUpperInvariant(),
            1 => identity.ItemId?.ToUpperInvariant() ?? "",
            2 => identity.CombinationItemId?.ToUpperInvariant() ?? "",
            3 => identity.LeafId?.ToUpperInvariant() ?? "",
            _ => null,
        };
        var capabilityIdentity = changedField < 0
            ? identity
            : ChangeTargetField(identity, changedField, replacement);
        var source = loaded.Capabilities.Single(capability => capability.PropertyKey is ContentSourceKey
            && (isLeaf ? capability.Target?.LeafId == "shoot-time" : capability.Target?.ItemId == "lens-model"));
        var capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
            ReferenceEquals(capability, source)
                ? capability with { Target = capability.Target! with {
                    Kind = CapabilityTargetKind.Canvas,
                    ItemKind = CapabilityItemKind.Logo,
                    InfoBarId = capabilityIdentity.InfoBarId,
                    ItemId = capabilityIdentity.ItemId,
                    CombinationItemId = capabilityIdentity.CombinationItemId,
                    LeafId = capabilityIdentity.LeafId,
                    DefaultContent = null,
                    DefaultFontId = "ignored-default-font",
                    DefaultFontSizePt = 99m,
                    DefaultActive = false,
                    IsOptional = true,
                    Slot = 99,
                } }
                : capability));
        var result = new ContentSectionEditService(new WatermarkOverrideReducer(), builder)
            .ApplyContentSection(loaded.Template, current, effective, capabilities, 8, draft);

        if (changedField < 0) {
            Assert.True(result.Status == ContentSectionEditStatus.Committed, result.Error);
            Assert.Equal(9, result.Revision);
            var content = isLeaf
                ? GetLeaf(result.CandidateEffectiveTemplate!, "shooting-metadata", "shoot-time").Content
                : GetEffectiveText(result.CandidateEffectiveTemplate!, "lens-model").Content;
            Assert.Equal("Changed", Assert.IsType<LiteralText>(Assert.Single(content.Segments)).Value);
        } else {
            Assert.Equal(ContentSectionEditStatus.ValidationFailed, result.Status);
            Assert.Equal($"Content Slot '{identity.ItemId ?? identity.LeafId}' is read-only.", result.Error);
            Assert.Equal(identity, result.ErrorTarget);
            Assert.Null(result.CandidateOverrides);
            Assert.Null(result.CandidateEffectiveTemplate);
            Assert.Null(result.Revision);
            Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        }

        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(null, "shoot-time", true)]
    [InlineData("", "shoot-time", true)]
    [InlineData(" \t", "shoot-time", true)]
    [InlineData("lens-model", "lens-model", false)]
    [InlineData("missing", null, false)]
    [InlineData("LENS-MODEL", null, false)]
    [InlineData("primary-logo", null, false)]
    public void Content_editor_effective_lookup_prefers_nonblank_item_identity_and_uses_blank_for_leaf(
        string? itemId, string? expectedIdentity, bool expectedActive) {
        var template = LoadClassic();
        var effective = CreateFirstMatchEffective(template, false, -1);
        var target = LeafTarget(template, "shooting-metadata", "shoot-time") with { ItemId = itemId };
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([SourceCapability(target)]));

        if (expectedIdentity is null) {
            Assert.Empty(editor.Items);
            Assert.False(editor.IsVisible);
        } else {
            var slot = Assert.Single(editor.Items);
            Assert.True(editor.IsVisible);
            Assert.Equal(expectedActive, slot.IsActive);
            if (expectedIdentity == "lens-model") {
                Assert.Equal("first", Assert.Single(slot.Tokens).LiteralValue);
            } else {
                Assert.Equal(MetadataFieldNames.CaptureDateTimeOriginal, Assert.Single(slot.Tokens).Source);
            }
        }
    }

    [Theory]
    [InlineData(false, 0, "BOTTOM-INFO")]
    [InlineData(false, 0, "missing")]
    [InlineData(false, 1, "LENS-MODEL")]
    [InlineData(false, 1, "missing")]
    [InlineData(false, 1, "primary-logo")]
    [InlineData(false, 1, "shooting-metadata")]
    [InlineData(true, 0, "BOTTOM-INFO")]
    [InlineData(true, 2, "SHOOTING-METADATA")]
    [InlineData(true, 2, "missing")]
    [InlineData(true, 2, "lens-model")]
    [InlineData(true, 3, "SHOOT-TIME")]
    [InlineData(true, 3, "missing")]
    public void Content_editor_effective_lookup_requires_ordinal_typed_matches(
        bool isLeaf, int field, string replacement) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var original = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        var target = field switch {
            0 => original with { InfoBarId = replacement },
            1 => original with { ItemId = replacement },
            2 => original with { CombinationItemId = replacement },
            3 => original with { LeafId = replacement },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, new RuntimeTemplateOverrides(),
            new ResolvedCapabilitySet([SourceCapability(target)]));

        Assert.Empty(editor.Items);
        Assert.False(editor.IsVisible);
    }

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(false, true, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)]
    [InlineData(true, true, 1)]
    [InlineData(true, true, 2)]
    public void Content_editors_effective_lookup_uses_first_typed_match_without_sorting_or_validation(
        bool sectionEditor, bool isLeaf, int duplicateLevel) {
        var template = LoadClassic();
        var effective = CreateFirstMatchEffective(template, isLeaf, duplicateLevel);
        var target = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        var content = isLeaf ? effective.InfoBars[0].Items.OfType<EffectiveCombinationInfoBarItem>()
                .First(item => item.Id == "shooting-metadata").Items.First(item => item.Id == "shoot-time").Content
            : effective.InfoBars[0].Items.OfType<EffectiveTextInfoBarItem>()
                .First(item => item.Id == "lens-model").Content;
        var segment = Assert.IsType<LiteralText>(Assert.Single(content.Segments));

        if (sectionEditor) {
            using var editor = new ContentSectionEditorViewModel(
                _ => ContentSectionEditResult.NoChange(), static () => { });
            editor.Configure(template, effective, new RuntimeTemplateOverrides(), ResolvedCapabilitySet.Empty);
            var slot = Assert.Single(editor.InfoBars).Slots.Single(slot =>
                isLeaf ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
            Assert.Equal("first", Assert.Single(slot.Tokens).LiteralValue);
            Assert.Equal(isLeaf, slot.IsActive);
            Assert.True(slot.IsReadOnly);
            Assert.False(editor.IsDirty);
        } else {
            using var editor = new ContentEditorViewModel(_ => { });
            editor.Configure(template, effective, new RuntimeTemplateOverrides(),
                new ResolvedCapabilitySet([SourceCapability(target)]));
            var slot = Assert.Single(editor.Items);
            Assert.Equal("first", Assert.Single(slot.Tokens).LiteralValue);
            Assert.Equal(isLeaf, slot.IsActive);
        }

        Assert.Same(segment, Assert.Single(content.Segments));
        Assert.Equal("first", segment.Value);
        Assert.Equal(int.MaxValue, segment.Priority);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Content_section_editor_effective_lookup_omits_missing_or_wrong_typed_slots(
        bool isLeaf, bool wrongType) {
        var template = LoadClassic();
        var original = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var infoBar = original.InfoBars.Single();
        var items = infoBar.Items.Select<EffectiveInfoBarItem, EffectiveInfoBarItem?>(item => {
            if (!isLeaf && item.Id == "lens-model") {
                return wrongType ? infoBar.Items.OfType<EffectiveLogoInfoBarItem>().First()
                    with { Id = item.Id } : null;
            }
            if (isLeaf && item is EffectiveCombinationInfoBarItem combination) {
                return wrongType ? (EffectiveInfoBarItem)infoBar.Items.OfType<EffectiveTextInfoBarItem>().First()
                    with { Id = combination.Id } : combination with {
                        Items = combination.Items.Where(leaf => leaf.Id != "shoot-time").ToArray(),
                    };
            }
            return item;
        }).OfType<EffectiveInfoBarItem>().ToArray();
        var effective = WithEffectiveInfoBars(original, [infoBar with { Items = items }]);
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { });

        editor.Configure(template, effective, new RuntimeTemplateOverrides(), ResolvedCapabilitySet.Empty);

        var slots = Assert.Single(editor.InfoBars).Slots;
        Assert.DoesNotContain(slots, slot => isLeaf
            ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
        Assert.Equal(isLeaf && wrongType ? 2 : 3, slots.Count);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void Content_section_apply_read_only_draft_uses_first_effective_match_and_original_active_semantics(
        bool isLeaf, int duplicateLevel) {
        var template = LoadClassic();
        var effective = CreateFirstMatchEffective(template, isLeaf, duplicateLevel);
        var current = new RuntimeTemplateOverrides();
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(template, effective, current, ResolvedCapabilitySet.Empty);
        var group = Assert.Single(editor.InfoBars).BuildDraft();
        var slot = group.Slots.Single(slot => isLeaf
            ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
        Assert.Equal("first", Assert.IsType<LiteralText>(Assert.Single(slot.Content.Segments)).Value);
        Assert.Equal(isLeaf, slot.IsActive);

        var result = new ContentSectionEditService(new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()))
            .ApplyContentSection(template, current, effective, ResolvedCapabilitySet.Empty, 6,
                new ContentSectionDraft { InfoBars = [group] });

        Assert.Equal(ContentSectionEditStatus.NoChange, result.Status);
        Assert.Null(result.Error);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_section_apply_preserves_missing_current_content_exception(bool isLeaf) {
        var template = LoadClassic();
        var original = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var current = new RuntimeTemplateOverrides();
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(template, original, current, ResolvedCapabilitySet.Empty);
        var draft = new ContentSectionDraft { InfoBars = [Assert.Single(editor.InfoBars).BuildDraft()] };
        var infoBar = original.InfoBars.Single();
        var missing = WithEffectiveInfoBars(original, [infoBar with {
            Items = infoBar.Items.Where(item => item.Id != (isLeaf ? "shooting-metadata" : "lens-model")).ToArray(),
        }]);
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));

        Assert.Throws<NullReferenceException>(() => service.ApplyContentSection(
            template, current, missing, ResolvedCapabilitySet.Empty, 6, draft));

        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Content_editor_runtime_lookup_rejects_duplicate_matches_before_later_null_entries(
        bool isLeaf, int duplicateLevel) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var current = CreateRuntimeLookupOverrides(isLeaf, 2);
        var infoBar = Assert.Single(current.InfoBars);
        if (duplicateLevel == 0) {
            current.InfoBars.Add(infoBar);
            current.InfoBars.Add(null!);
        } else if (duplicateLevel == 1) {
            infoBar.Items.Add(Assert.Single(infoBar.Items));
            infoBar.Items.Add(null!);
        } else {
            infoBar.Leaves.Add(Assert.Single(infoBar.Leaves));
            infoBar.Leaves.Add(null!);
        }
        var target = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        using var editor = new ContentEditorViewModel(_ => { });

        Assert.Throws<InvalidOperationException>(() => editor.Configure(template, effective, current,
            new ResolvedCapabilitySet([SourceCapability(target)])));

        Assert.Same(infoBar, current.InfoBars[0]);
        Assert.Empty(editor.Items);
        Assert.False(editor.IsVisible);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void Content_section_apply_runtime_lookup_preserves_duplicate_match_exception(
        bool isLeaf, int duplicateLevel) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var draft = CreateRuntimeLookupDraft(template, effective, isLeaf, 0);
        var current = CreateRuntimeLookupOverrides(isLeaf, 0);
        var infoBar = Assert.Single(current.InfoBars);
        if (duplicateLevel == 0) {
            current.InfoBars.Add(infoBar);
        } else if (duplicateLevel == 1) {
            infoBar.Items.Add(Assert.Single(infoBar.Items));
        } else {
            infoBar.Leaves.Add(Assert.Single(infoBar.Leaves));
        }
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));

        Assert.Throws<InvalidOperationException>(() => service.ApplyContentSection(
            template, current, effective, ResolvedCapabilitySet.Empty, 7, draft));

        Assert.Same(infoBar, current.InfoBars[0]);
        Assert.Null(infoBar.DefaultSeparatorOverride);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, 4)]
    [InlineData(false, 5)]
    [InlineData(false, 6)]
    [InlineData(false, 7)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    [InlineData(true, 7)]
    public void Content_editor_runtime_lookup_resolves_independent_nullable_payloads_without_mutating_inputs(
        bool isLeaf, int payloadMask) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var current = CreateRuntimeLookupOverrides(isLeaf, payloadMask);
        var infoBar = Assert.Single(current.InfoBars);
        var target = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        var effectiveContent = isLeaf ? GetLeaf(effective, "shooting-metadata", "shoot-time").Content
            : GetEffectiveText(effective, "lens-model").Content;
        var segment = Assert.IsType<MetadataField>(Assert.Single(effectiveContent.Segments));
        var originalSource = segment.Source;
        var runtimeContent = isLeaf ? Assert.Single(infoBar.Leaves).ContentOverride
            : Assert.Single(infoBar.Items).ContentOverride;
        var runtimeSeparator = isLeaf ? Assert.Single(infoBar.Leaves).SeparatorOverride
            : Assert.Single(infoBar.Items).SeparatorOverride;
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, current, new ResolvedCapabilitySet([SourceCapability(target)]));

        var slot = Assert.Single(editor.Items);
        var expectedCustomMode = (payloadMask & 2) != 0 ? (payloadMask & 1) == 0
            : (payloadMask & 1) != 0;
        Assert.Equal(expectedCustomMode || (payloadMask & 4) != 0, slot.CanReset);
        Assert.Equal((payloadMask & 4) != 0 ? SeparatorOverrideMode.Explicit
            : SeparatorOverrideMode.Inherit, slot.SelectedSeparator!.Override.Mode);
        Assert.Equal((payloadMask & 4) != 0 ? " / " : null, slot.SelectedSeparator.Override.Value);
        Assert.Equal(originalSource, Assert.Single(slot.Tokens).Source);
        Assert.Same(infoBar, Assert.Single(current.InfoBars));
        Assert.Same(segment, Assert.Single(effectiveContent.Segments));
        Assert.Equal(originalSource, segment.Source);
        if (runtimeContent is not null) {
            Assert.Same(runtimeContent, isLeaf ? Assert.Single(infoBar.Leaves).ContentOverride
                : Assert.Single(infoBar.Items).ContentOverride);
            Assert.Equal("runtime literal", Assert.IsType<LiteralText>(Assert.Single(runtimeContent.Segments)).Value);
        }
        Assert.Same(runtimeSeparator, isLeaf ? Assert.Single(infoBar.Leaves).SeparatorOverride
            : Assert.Single(infoBar.Items).SeparatorOverride);

        effectiveContent.Segments[0] = new MetadataField { Source = MetadataFieldNames.CameraModel };
        Assert.Equal(originalSource, Assert.Single(slot.Tokens).Source);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    public void Content_section_apply_runtime_lookup_preserves_read_only_state_and_input_ownership(
        bool isLeaf, int payloadMask) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var current = CreateRuntimeLookupOverrides(isLeaf, payloadMask);
        var infoBar = Assert.Single(current.InfoBars);
        var runtimeContent = isLeaf ? Assert.Single(infoBar.Leaves).ContentOverride
            : Assert.Single(infoBar.Items).ContentOverride;
        var draft = CreateRuntimeLookupDraft(template, effective, isLeaf, payloadMask);
        var slot = draft.InfoBars.Single().Slots.Single(slot => isLeaf
            ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
        var draftContent = slot.Content;
        var service = new ContentSectionEditService(new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()));

        var result = service.ApplyContentSection(template, current, effective,
            ResolvedCapabilitySet.Empty, 7, draft);

        Assert.Equal(ContentSectionEditStatus.NoChange, result.Status);
        Assert.Null(result.Error);
        Assert.Null(result.CandidateOverrides);
        Assert.Null(result.CandidateEffectiveTemplate);
        Assert.Null(result.Revision);
        Assert.Equal(PreviewImpact.None, result.PreviewImpact);
        Assert.Same(infoBar, Assert.Single(current.InfoBars));
        Assert.Same(draftContent, slot.Content);
        Assert.Same(runtimeContent, isLeaf ? Assert.Single(infoBar.Leaves).ContentOverride
            : Assert.Single(infoBar.Items).ContentOverride);
        if (runtimeContent is not null) {
            Assert.Equal("runtime literal", Assert.IsType<LiteralText>(Assert.Single(runtimeContent.Segments)).Value);
        }
        Assert.Null(infoBar.DefaultSeparatorOverride);
    }

    [Theory]
    [InlineData(false, 0, "BOTTOM-INFO")]
    [InlineData(false, 0, "missing")]
    [InlineData(false, 1, "LENS-MODEL")]
    [InlineData(false, 1, "missing")]
    [InlineData(true, 2, "SHOOTING-METADATA")]
    [InlineData(true, 3, "SHOOT-TIME")]
    public void Content_editor_runtime_lookup_uses_ordinal_matches_and_inherits_missing_payloads(
        bool isLeaf, int field, string replacement) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var matching = CreateRuntimeLookupOverrides(isLeaf, 7).InfoBars.Single();
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = field == 0 ? replacement : matching.InfoBarId,
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = field == 1 ? replacement : "lens-model",
                    ContentOverride = new TextContent { Segments = [new LiteralText { Value = "item" }] },
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                }],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = field == 2 ? replacement : "shooting-metadata",
                    LeafId = field == 3 ? replacement : "shoot-time",
                    ContentOverride = new TextContent { Segments = [new LiteralText { Value = "leaf" }] },
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                }],
            }],
        };
        var target = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, current, new ResolvedCapabilitySet([SourceCapability(target)]));

        var slot = Assert.Single(editor.Items);
        Assert.False(slot.CanReset);
        Assert.Equal(SeparatorOverrideMode.Inherit, slot.SelectedSeparator!.Override.Mode);
        Assert.Equal(isLeaf ? MetadataFieldNames.CaptureDateTimeOriginal : MetadataFieldNames.LensModel,
            Assert.Single(slot.Tokens).Source);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData(" \t", true)]
    [InlineData("lens-model", false)]
    [InlineData("missing", false)]
    public void Content_editor_runtime_lookup_keeps_blank_item_leaf_selection_and_nonblank_item_precedence(
        string? itemId, bool expectsLeaf) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = [new InfoBarItemRuntimeOverride {
                    ItemId = "lens-model", ContentMode = ContentMode.Standard,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
                }],
                Leaves = [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
                    ContentMode = ContentMode.Custom,
                    SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " / "),
                }],
            }],
        };
        var target = LeafTarget(template, "shooting-metadata", "shoot-time") with { ItemId = itemId };
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, current, new ResolvedCapabilitySet([SourceCapability(target)]));

        if (itemId == "missing") {
            Assert.Empty(editor.Items);
            Assert.False(editor.IsVisible);
        } else {
            var slot = Assert.Single(editor.Items);
            Assert.True(slot.CanReset);
            Assert.Equal(expectsLeaf ? SeparatorOverrideMode.Explicit : SeparatorOverrideMode.None,
                slot.SelectedSeparator!.Override.Mode);
            Assert.Equal(expectsLeaf ? " / " : null, slot.SelectedSeparator.Override.Value);
            Assert.Equal(expectsLeaf ? MetadataFieldNames.CaptureDateTimeOriginal : MetadataFieldNames.LensModel,
                Assert.Single(slot.Tokens).Source);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_editor_runtime_lookup_does_not_read_the_unselected_null_collection(bool isLeaf) {
        var template = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var matching = CreateRuntimeLookupOverrides(isLeaf, 2).InfoBars.Single();
        var current = new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = isLeaf ? null! : matching.Items,
                Leaves = isLeaf ? matching.Leaves : null!,
            }],
        };
        var target = isLeaf ? LeafTarget(template, "shooting-metadata", "shoot-time")
            : TextTarget(template, "lens-model");
        using var editor = new ContentEditorViewModel(_ => { });

        editor.Configure(template, effective, current, new ResolvedCapabilitySet([SourceCapability(target)]));

        Assert.True(Assert.Single(editor.Items).CanReset);
        Assert.True(editor.IsVisible);
        var infoBar = Assert.Single(current.InfoBars);
        if (isLeaf) {
            Assert.Null(infoBar.Items);
        } else {
            Assert.Null(infoBar.Leaves);
        }
    }

    private static RuntimeTemplateOverrides CreateRuntimeLookupOverrides(bool isLeaf, int payloadMask) {
        var content = (payloadMask & 1) != 0
            ? new TextContent { Segments = [new LiteralText { Value = "runtime literal" }] }
            : null;
        ContentMode? mode = (payloadMask & 2) != 0
            ? content is null ? ContentMode.Custom : ContentMode.Standard
            : null;
        var separator = (payloadMask & 4) != 0
            ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ")
            : null;
        return new RuntimeTemplateOverrides {
            InfoBars = [new InfoBarRuntimeOverride {
                InfoBarId = "bottom-info",
                Items = isLeaf ? [] : [new InfoBarItemRuntimeOverride {
                    ItemId = "lens-model", ContentOverride = content,
                    ContentMode = mode, SeparatorOverride = separator,
                }],
                Leaves = isLeaf ? [new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
                    ContentOverride = content, ContentMode = mode, SeparatorOverride = separator,
                }] : [],
            }],
        };
    }

    private static ContentSectionDraft CreateRuntimeLookupDraft(
        WatermarkTemplate template, EffectiveTemplate effective, bool isLeaf, int payloadMask) {
        using var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(template, effective, new RuntimeTemplateOverrides(), ResolvedCapabilitySet.Empty);
        var group = Assert.Single(editor.InfoBars).BuildDraft();
        var index = group.Slots.FindIndex(slot => isLeaf
            ? slot.Target.LeafId == "shoot-time" : slot.Target.ItemId == "lens-model");
        var original = group.Slots[index];
        group.Slots[index] = new ContentSlotDraft {
            Target = original.Target,
            Content = original.Content,
            Mode = payloadMask is 1 or 2 ? ContentMode.Custom : ContentMode.Standard,
            Separator = (payloadMask & 4) != 0
                ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ")
                : original.Separator,
            IsActive = original.IsActive,
        };
        return new ContentSectionDraft { InfoBars = [group] };
    }

    private static EffectiveTemplate CreateFirstMatchEffective(
        WatermarkTemplate template, bool isLeaf, int duplicateLevel) {
        var original = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(template);
        var infoBar = original.InfoBars.Single();
        var content = new TextContent {
            Segments = [new LiteralText { Priority = int.MaxValue, Value = "first" }],
        };
        var laterContent = new TextContent { Segments = [new LiteralText { Value = "later" }] };
        EffectiveInfoBarItem first;
        EffectiveInfoBarItem later;
        EffectiveInfoBarItem wrongType;
        if (isLeaf) {
            var combination = infoBar.Items.OfType<EffectiveCombinationInfoBarItem>().Single();
            var leaf = combination.Items.Single(item => item.Id == "shoot-time");
            var firstLeaf = leaf with { Content = content };
            var laterLeaf = leaf with { Content = laterContent };
            var leaves = combination.Items.Select(item => item == leaf ? firstLeaf : item).ToList();
            if (duplicateLevel == 2) {
                leaves.Insert(leaves.IndexOf(firstLeaf) + 1, laterLeaf);
            }
            first = combination with { Order = 100, IsActive = false, Items = leaves };
            later = combination with {
                Order = 0, Items = combination.Items.Select(item => item == leaf ? laterLeaf : item).ToArray(),
            };
            wrongType = infoBar.Items.OfType<EffectiveTextInfoBarItem>().First() with { Id = combination.Id };
        } else {
            var text = infoBar.Items.OfType<EffectiveTextInfoBarItem>().Single(item => item.Id == "lens-model");
            first = text with { Order = 100, Content = content, IsActive = false };
            later = text with { Order = 0, Content = laterContent };
            wrongType = infoBar.Items.OfType<EffectiveLogoInfoBarItem>().First() with { Id = text.Id };
        }
        var items = infoBar.Items.Select(item => item.Id == first.Id ? first : item).ToList();
        if (duplicateLevel == 1) {
            items.Insert(items.IndexOf(first) + 1, later);
        }
        items.Insert(0, wrongType);
        var firstInfoBar = infoBar with { Items = items };
        var laterInfoBar = infoBar with {
            Items = infoBar.Items.Select(item => item.Id == later.Id ? later : item).ToArray(),
        };
        return WithEffectiveInfoBars(original,
            duplicateLevel == 0 ? [firstInfoBar, laterInfoBar] : [firstInfoBar]);
    }

    private static EffectiveTemplate WithEffectiveInfoBars(
        EffectiveTemplate original, IReadOnlyList<EffectiveInfoBar> infoBars) {
        return new EffectiveTemplate {
            Definition = original.Definition,
            Frame = original.Frame,
            Background = original.Background,
            ResolvedPhotoCorners = original.ResolvedPhotoCorners,
            ResolvedOverlays = original.ResolvedOverlays,
            InfoBars = infoBars,
        };
    }

    private static WatermarkPropertyTarget ChangeTargetField(
        WatermarkPropertyTarget target, int field, string? replacement) {
        return field switch {
            0 => target with { InfoBarId = replacement },
            1 => target with { ItemId = replacement },
            2 => target with { CombinationItemId = replacement },
            3 => target with { LeafId = replacement },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
    }

    private static ResolvedCapability SourceCapability(
        WatermarkCapabilityTarget target,
        params string[] metadataFields) {
        return new ResolvedCapability {
            PropertyKey = new ContentSourceKey(),
            Mode = CapabilityMode.Editable,
            Target = target,
            TargetInfoBarId = target.InfoBarId,
            TargetItemId = target.ItemId,
            TargetCombinationItemId = target.CombinationItemId,
            TargetLeafId = target.LeafId,
            AllowedContentSources = [ContentSourceKind.Metadata, ContentSourceKind.Text],
            AllowedMetadataFields = metadataFields,
        };
    }

    private static WatermarkCapabilityTarget TextTarget(
        WatermarkTemplate template,
        string itemId) {
        var item = GetTextItem(template, itemId);
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            ItemKind = CapabilityItemKind.Text,
            InfoBarId = "bottom-info",
            ItemId = itemId,
            DefaultContent = TextContentUtilities.Clone(item.Content),
            DefaultActive = item.Active,
            IsOptional = item.Optional,
        };
    }

    private static WatermarkCapabilityTarget LeafTarget(
        WatermarkTemplate template,
        string combinationItemId,
        string leafId) {
        return new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBarItem,
            ItemKind = CapabilityItemKind.Text,
            InfoBarId = "bottom-info",
            CombinationItemId = combinationItemId,
            LeafId = leafId,
            DefaultContent = TextContentUtilities.Clone(
                GetLeaf(template, combinationItemId, leafId).Content),
        };
    }

    private static WatermarkPropertyEditService CreateService() {
        return new WatermarkPropertyEditService(
            new WatermarkOverrideReducer(),
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()),
            new WatermarkPropertyImpactResolver(new WatermarkPropertySupportRegistry()));
    }

    private static TextInfoBarItem GetTextItem(WatermarkTemplate template, string itemId) {
        return template.InfoBars
            .Single(infoBar => infoBar.Id == "bottom-info")
            .Items
            .OfType<TextInfoBarItem>()
            .Single(item => item.Id == itemId);
    }

    private static CombinationTextInfoBarItem GetLeaf(
        WatermarkTemplate template,
        string combinationItemId,
        string leafId) {
        return template.InfoBars
            .Single(infoBar => infoBar.Id == "bottom-info")
            .Items
            .OfType<CombinationInfoBarItem>()
            .Single(item => item.Id == combinationItemId)
            .Items
            .OfType<CombinationTextInfoBarItem>()
            .Single(item => item.Id == leafId);
    }

    private static EffectiveTextInfoBarItem GetEffectiveText(
        EffectiveTemplate effectiveTemplate,
        string itemId) {
        return effectiveTemplate.InfoBars
            .Single(infoBar => infoBar.Id == "bottom-info")
            .Items
            .OfType<EffectiveTextInfoBarItem>()
            .Single(item => item.Id == itemId);
    }

    private static EffectiveCombinationTextInfoBarItem GetLeaf(
        EffectiveTemplate effectiveTemplate,
        string combinationItemId,
        string leafId) {
        return effectiveTemplate.InfoBars
            .Single(infoBar => infoBar.Id == "bottom-info")
            .Items
            .OfType<EffectiveCombinationInfoBarItem>()
            .Single(item => item.Id == combinationItemId)
            .Items
            .Single(item => item.Id == leafId);
    }

    private static WatermarkTemplate LoadClassic() {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        return new TemplateJsonSerializer().Deserialize(File.ReadAllText(path));
    }

    private static (WatermarkTemplate Template, ResolvedCapabilitySet Capabilities)
        LoadClassicWithCapabilities() {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "fixtures", "legacy_templates",
            "classic_camera",
            "template.json");
        var result = new TemplateLoader(
            new TemplateJsonSerializer(),
            new WatermarkTemplateValidator()).LoadWithCapabilities(path);
        return (result.Template, result.Capabilities);
    }

    private static ContentSectionDraft BuildClassicDraft(
        WatermarkTemplate template,
        EffectiveTemplate effective,
        string defaultSeparator) {
        var group = new ContentInfoBarDraft {
            InfoBarId = "bottom-info",
            DisplayName = "Bottom Info",
            DefaultSeparator = new SeparatorOverride(
                SeparatorOverrideMode.Explicit,
                defaultSeparator),
        };
        group.Slots.Add(new ContentSlotDraft {
            Target = new WatermarkPropertyTarget("bottom-info", "lens-model"),
            Content = TextContentUtilities.Clone(GetEffectiveText(effective, "lens-model").Content),
            Mode = ContentMode.Standard,
            Separator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            IsActive = true,
        });
        group.Slots.Add(new ContentSlotDraft {
            Target = new WatermarkPropertyTarget("bottom-info", "camera-model"),
            Content = TextContentUtilities.Clone(GetEffectiveText(effective, "camera-model").Content),
            Mode = ContentMode.Standard,
            Separator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            IsActive = true,
        });
        group.Slots.Add(new ContentSlotDraft {
            Target = new WatermarkPropertyTarget(
                "bottom-info",
                null,
                "shooting-metadata",
                "shooting-params"),
            Content = TextContentUtilities.Clone(
                GetLeaf(effective, "shooting-metadata", "shooting-params").Content),
            Mode = ContentMode.Standard,
            Separator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            IsActive = true,
        });
        group.Slots.Add(new ContentSlotDraft {
            Target = new WatermarkPropertyTarget(
                "bottom-info",
                null,
                "shooting-metadata",
                "shoot-time"),
            Content = TextContentUtilities.Clone(
                GetLeaf(effective, "shooting-metadata", "shoot-time").Content),
            Mode = ContentMode.Standard,
            Separator = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            IsActive = true,
        });
        return new ContentSectionDraft { InfoBars = [group] };
    }
}
