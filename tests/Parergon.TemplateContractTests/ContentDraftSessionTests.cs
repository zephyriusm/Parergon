using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ContentDraftSessionTests {
    [Fact]
    public void Switching_entries_restores_invalid_drafts_and_errors_without_applying_them() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        var applyCount = 0;
        using var editor = new ContentSectionEditorViewModel(
            _ => {
                applyCount++;
                return ContentSectionEditResult.ValidationFailed(
                    "Invalid date format",
                    new WatermarkPropertyTarget("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shoot-time"));
            },
            () => throw new InvalidOperationException("Restore must not discard the draft."));
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var group = Assert.Single(editor.InfoBars);
        var primary = group.Slots.Single(slot => slot.Target.ItemId == "lens-model");
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        primary.SimpleCustomText = string.Empty;
        var secondary = group.Slots.Single(slot => slot.Target.ItemId == "camera-model");
        secondary.ClearAllCommand.Execute(null);
        var caption = group.Slots.Single(slot => slot.Target.LeafId == "shoot-time");
        caption.Tokens.Single(token => token.IsCaptureDate).DateFormat = "yyyy-'";
        caption.SelectedSeparator = caption.SeparatorOptions.Single(option => option.IsCustom);
        caption.CustomSeparator = string.Empty;
        group.SelectedDefaultSeparator = group.DefaultSeparatorOptions.Single(option => option.IsCustom);
        group.CustomDefaultSeparator = " # ";
        editor.SelectContentTarget(caption.Target);
        editor.ApplyCommand.Execute(null);
        group.SetError("Unfinished group separator");
        var state = editor.CaptureSessionState();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(state);

        Assert.Equal(1, applyCount);
        Assert.True(editor.IsDirty);
        Assert.True(editor.CanApply);
        Assert.Equal("Invalid date format", editor.Error);
        group = Assert.Single(editor.InfoBars);
        Assert.Equal("Unfinished group separator", group.Error);
        Assert.Equal(" # ", group.CustomDefaultSeparator);
        Assert.True(group.IsCustomDefaultSeparatorVisible);
        primary = group.Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.True(primary.IsSimpleCustomTextVisible);
        Assert.Equal(string.Empty, primary.SimpleCustomText);
        Assert.Equal(ContentMode.Custom, primary.BuildDraft().Mode);
        Assert.Empty(group.Slots.Single(slot => slot.Target.ItemId == "camera-model").Tokens);
        caption = group.Slots.Single(slot => slot.Target.LeafId == "shoot-time");
        Assert.Equal("yyyy-'", caption.Tokens.Single(token => token.IsCaptureDate).DateFormat);
        Assert.Equal("Invalid date format", caption.Error);
        Assert.True(caption.IsCustomSeparatorVisible);
        Assert.Equal(string.Empty, caption.CustomSeparator);
        Assert.Equal(SeparatorOverrideMode.Explicit, caption.BuildDraft().Separator.Mode);
        Assert.Equal(caption.Target, editor.SelectedContentTarget);
        Assert.Empty(current.InfoBars);
        var appliedLens = effective.InfoBars.Single().Items.OfType<EffectiveTextInfoBarItem>()
            .Single(item => item.Id == "lens-model");
        Assert.IsType<MetadataField>(Assert.Single(appliedLens.Content.Segments));
    }

    [Fact]
    public void Capture_and_restore_own_their_draft_data() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var primary = editor.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        primary.SimpleCustomText = "Saved draft";
        var state = editor.CaptureSessionState();
        var clone = state.Clone();
        primary.SimpleCustomText = "Later edit";
        var captured = state.Draft!.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.Equal("Saved draft", Assert.IsType<LiteralText>(Assert.Single(captured.Content.Segments)).Value);
        state.Draft.InfoBars.Clear();
        state.InfoBars.Clear();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        editor.RestoreSessionState(clone);
        primary = editor.InfoBars.Single().Slots.Single(slot => slot.Target.ItemId == "lens-model");
        Assert.Equal("Saved draft", primary.SimpleCustomText);
        clone.Draft!.InfoBars.Single().Slots.Clear();
        clone.InfoBars.Clear();
        Assert.Equal("Saved draft", primary.SimpleCustomText);
        Assert.Single(primary.Tokens);
    }

    [Fact]
    public void Clean_session_restores_selection_without_creating_or_retaining_a_draft() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var target = new WatermarkPropertyTarget("bottom-info", "camera-model");
        editor.SelectContentTarget(target);
        var cleanState = editor.CaptureSessionState();
        Assert.Null(cleanState.Draft);
        editor.InfoBars.Single().Slots[0].ClearAllCommand.Execute(null);
        editor.SetError("Old draft error");

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(cleanState);

        Assert.False(editor.IsDirty);
        Assert.False(editor.CanApply);
        Assert.False(editor.CanDiscard);
        Assert.False(editor.HasError);
        Assert.Equal(target, editor.SelectedContentTarget);
        Assert.NotEmpty(editor.InfoBars.Single().Slots[0].Tokens);
        Assert.Null(editor.CaptureSessionState().Draft);
    }

    [Fact]
    public void Text_style_and_advanced_editor_expansion_survive_a_template_switch() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var primary = editor.InfoBars.Single().Slots[0];
        using var typography = new TypographyTargetEditorViewModel("Primary", primary.Target, new FontRegistry(), static _ => { });
        editor.SetTextStyleEditor(typography);
        editor.OpenTextStyleEditor(primary.Target);
        primary.ApplyOption(primary.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomTemplate));
        var state = editor.CaptureSessionState();

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        editor.RestoreSessionState(state);
        editor.SetTextStyleEditor(typography);

        primary = editor.InfoBars.Single().Slots[0];
        Assert.True(primary.IsAdvancedEditorVisible);
        Assert.True(primary.IsTextStyleEditorOpen);
        Assert.True(primary.IsSelected);
        Assert.Equal(ContentMode.Custom, primary.BuildDraft().Mode);
        Assert.True(editor.CaptureSessionState().IsTextStyleEditorOpen);
    }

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

    [Fact]
    public void Restoring_a_draft_for_another_template_fails_before_mutating_the_editor() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var tokenCount = editor.InfoBars.Single().Slots[0].Tokens.Count;

        Assert.Throws<ArgumentException>(() => editor.RestoreSessionState(new ContentEditorSessionState {
            Draft = new ContentSectionDraft(),
        }));

        Assert.False(editor.IsDirty);
        Assert.Equal(tokenCount, editor.InfoBars.Single().Slots[0].Tokens.Count);
    }

    [Fact]
    public void Fresh_session_keeps_the_configured_default_selection() {
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        using var editor = new ContentSectionEditorViewModel(_ => ContentSectionEditResult.NoChange(), static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities, resetSelection: true);
        var defaultTarget = editor.SelectedContentTarget;

        editor.RestoreSessionState(new ContentEditorSessionState());

        Assert.NotNull(defaultTarget);
        Assert.Equal(defaultTarget, editor.SelectedContentTarget);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Configuring_and_applying_preserve_text_and_combination_leaf_target_order() {
        AvaloniaTestRuntime.EnsureInitialized();
        var loaded = LoadClassic();
        var infoBar = Assert.Single(loaded.Template.InfoBars);
        var combination = Assert.Single(infoBar.Items.OfType<CombinationInfoBarItem>());
        combination.Items.Reverse();
        infoBar.Items.Remove(combination);
        infoBar.Items.Insert(1, combination);
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        ContentSectionDraft? appliedDraft = null;
        using var editor = new ContentSectionEditorViewModel(draft => {
            appliedDraft = draft;
            return ContentSectionEditResult.NoChange();
        }, static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        WatermarkPropertyTarget[] expectedTargets = [
            new("bottom-info", "lens-model"),
            new("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shoot-time"),
            new("bottom-info", CombinationItemId: "shooting-metadata", LeafId: "shooting-params"),
            new("bottom-info", "camera-model"),
        ];

        Assert.Equal(expectedTargets, editor.InfoBars.Single().Slots.Select(slot => slot.Target).ToArray());
        Assert.Equal(expectedTargets, editor.ApplyToOptions.Select(slot => slot.Target).ToArray());
        editor.InfoBars.Single().Slots[0].ClearAllCommand.Execute(null);
        editor.ApplyCommand.Execute(null);

        Assert.NotNull(appliedDraft);
        Assert.Equal(expectedTargets, Assert.Single(appliedDraft.InfoBars).Slots.Select(slot => slot.Target).ToArray());
        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(ContentSectionEditStatus.NoChange)]
    [InlineData(ContentSectionEditStatus.Committed)]
    public void Applying_a_valid_draft_clears_state_without_rebuilding_editors(
        ContentSectionEditStatus status) {
        AvaloniaTestRuntime.EnsureInitialized();
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        var applyCount = 0;
        using var editor = new ContentSectionEditorViewModel(_ => {
            applyCount++;
            return status == ContentSectionEditStatus.NoChange
                ? ContentSectionEditResult.NoChange()
                : ContentSectionEditResult.Committed(current, effective, 1);
        }, static () => { });
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var group = Assert.Single(editor.InfoBars);
        var slot = group.Slots.Single(candidate => candidate.Target.ItemId == "lens-model");
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "Edited text";
        var token = Assert.Single(slot.Tokens);
        editor.SelectContentTarget(slot.Target);
        editor.IsApplyToPopupOpen = true;
        editor.SetError("Previous validation error");
        var changes = new List<string>();
        editor.PropertyChanged += (_, args) => {
            if (args.PropertyName is nameof(editor.IsDirty) or nameof(editor.Error)) {
                changes.Add(args.PropertyName);
            }
        };

        editor.ApplyCommand.Execute(null);
        editor.ApplyCommand.Execute(null);

        Assert.Equal(1, applyCount);
        Assert.False(editor.IsDirty);
        Assert.False(editor.CanApply);
        Assert.False(editor.CanDiscard);
        Assert.Null(editor.Error);
        Assert.Equal([nameof(editor.IsDirty), nameof(editor.Error)], changes);
        Assert.Same(group, Assert.Single(editor.InfoBars));
        Assert.Same(slot, group.Slots.Single(candidate => candidate.Target == slot.Target));
        Assert.Same(token, Assert.Single(slot.Tokens));
        Assert.Equal("Edited text", slot.SimpleCustomText);
        Assert.Equal(slot.Target, editor.SelectedContentTarget);
        Assert.Equal([slot.Target], editor.SelectedContentTargets);
        Assert.True(editor.IsApplyToPopupOpen);
        Assert.Empty(current.InfoBars);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clearing_or_resetting_tokens_cancels_pending_hints_before_collection_clear(
        bool resetToDefault) {
        AvaloniaTestRuntime.EnsureInitialized();
        var loaded = LoadClassic();
        var current = new RuntimeTemplateOverrides();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator())
            .Build(loaded.Template, current);
        var hints = new PendingHintService();
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { },
            fontFallbackHintService: hints);
        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
        var slot = editor.InfoBars.Single().Slots.Single(candidate => candidate.Target.ItemId == "lens-model");
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "Pending literal hint";
        var oldToken = Assert.Single(slot.Tokens);
        var cancellation = await hints.Started.Task.WaitAsync(
            TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        try {
            Assert.False(cancellation.IsCancellationRequested);
            bool? canceledAtClear = null;
            slot.Tokens.CollectionChanged += (_, args) => {
                if (args.Action == NotifyCollectionChangedAction.Reset) {
                    canceledAtClear = cancellation.IsCancellationRequested;
                }
            };

            if (resetToDefault) {
                slot.ResetCommand.Execute(null);
            }
            else {
                slot.ClearAllCommand.Execute(null);
            }

            Assert.True(cancellation.IsCancellationRequested);
            Assert.Equal(true, canceledAtClear);
            Assert.DoesNotContain(oldToken, slot.Tokens);
            Assert.True(editor.IsDirty);
            if (resetToDefault) {
                var defaultContent = loaded.Template.InfoBars.Single().Items
                    .OfType<TextInfoBarItem>().Single(item => item.Id == "lens-model").Content;
                Assert.True(TextContentUtilities.AreTokensEqual(defaultContent, slot.BuildDraft().Content));
                Assert.Equal(ContentMode.Standard, slot.BuildDraft().Mode);
                Assert.False(slot.IsAdvancedEditorVisible);
            }
            else {
                Assert.Empty(slot.Tokens);
                Assert.Empty(slot.BuildDraft().Content.Segments);
            }
            Assert.Empty(current.InfoBars);
        }
        finally {
            hints.Completion.TrySetResult(null);
        }
    }

    [Theory]
    [InlineData(SeparatorOverrideMode.Inherit, null, false)]
    [InlineData(SeparatorOverrideMode.None, null, false)]
    [InlineData(SeparatorOverrideMode.Explicit, " · ", false)]
    [InlineData(SeparatorOverrideMode.Explicit, " # ", true)]
    [InlineData(SeparatorOverrideMode.Explicit, "", false)]
    public void Info_bar_separator_choices_and_draft_survive_localization_refresh(
        SeparatorOverrideMode mode, string? value, bool selectsCustom) {
        foreach (var culture in new[] { "en-US", "zh-CN" }) {
            var localization = new LocalizationService(culture, preferencePath: null);
            var policy = new SeparatorOverride(mode, value);
            var expectedSelection = value == string.Empty
                ? new SeparatorOverride(SeparatorOverrideMode.Inherit)
                : policy;
            var changes = 0;
            using var group = new ContentInfoBarEditorViewModel(
                "Group", "test-bar", policy, " ", () => changes++, localization);
            var originalOptions = group.DefaultSeparatorOptions;
            var originalSelection = group.SelectedDefaultSeparator;
            var expectedLabel = localization.Format(
                "Content_TemplateDefaultFormat", localization.Get("Separator_Space", "Space"));

            Assert.Equal(expectedSelection, group.SelectedDefaultSeparator!.Override);
            Assert.Equal(selectsCustom, group.IsCustomDefaultSeparatorVisible);
            Assert.Equal(expectedLabel, originalOptions[0].DisplayName);
            Assert.Equal(policy, group.BuildDraft().DefaultSeparator);

            group.RefreshLocalization();

            Assert.NotSame(originalOptions, group.DefaultSeparatorOptions);
            Assert.NotSame(originalSelection, group.SelectedDefaultSeparator);
            Assert.Contains(group.SelectedDefaultSeparator!, group.DefaultSeparatorOptions);
            Assert.Equal(expectedSelection, group.SelectedDefaultSeparator!.Override);
            Assert.Equal(selectsCustom, group.IsCustomDefaultSeparatorVisible);
            Assert.Equal(expectedLabel, group.DefaultSeparatorOptions[0].DisplayName);
            Assert.Equal(policy, group.BuildDraft().DefaultSeparator);
            Assert.Equal(0, changes);
        }
    }

    [Fact]
    public void Info_bar_session_forces_custom_choice_without_applying_a_separator_change() {
        var policy = new SeparatorOverride(SeparatorOverrideMode.Explicit, " · ");
        var changes = 0;
        using var group = new ContentInfoBarEditorViewModel(
            "Group", "test-bar", policy, " ", () => changes++);
        Assert.False(group.IsCustomDefaultSeparatorVisible);
        var notifications = new List<string?>();
        group.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        group.RestoreSessionState(new ContentInfoBarSessionState {
            InfoBarId = group.InfoBarId,
            Error = "Restored error",
            CustomDefaultSeparator = " · ",
            IsCustomDefaultSeparatorSelected = true,
        });

        Assert.True(group.IsCustomDefaultSeparatorVisible);
        Assert.Same(group.DefaultSeparatorOptions.Single(option => option.IsCustom),
            group.SelectedDefaultSeparator);
        Assert.Equal(" · ", group.CustomDefaultSeparator);
        Assert.Equal(policy, group.BuildDraft().DefaultSeparator);
        Assert.True(group.CaptureSessionState().IsCustomDefaultSeparatorSelected);
        Assert.Equal([
            nameof(group.Error), nameof(group.HasError), nameof(group.DefaultSeparatorOptions),
            nameof(group.SelectedDefaultSeparator), nameof(group.CustomDefaultSeparator),
            nameof(group.IsCustomDefaultSeparatorVisible),
        ], notifications);
        Assert.Equal(0, changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Info_bar_publishes_options_before_template_label_formatting_can_fail(bool restoresSession) {
        var localization = new ObservedLocalizationService();
        var policy = new SeparatorOverride(SeparatorOverrideMode.Explicit, " / ");
        var changes = 0;
        using var group = new ContentInfoBarEditorViewModel(
            "Group", "test-bar", policy, " ", () => changes++, localization);
        group.SetError("Previous error");
        var originalOptions = group.DefaultSeparatorOptions;
        var originalSelection = group.SelectedDefaultSeparator;
        var notifications = new List<string?>();
        group.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        var failure = new InvalidOperationException("Template label formatting failed");
        var observations = 0;
        localization.BeforeFormat = key => {
            if (key != "Content_TemplateDefaultFormat") {
                return;
            }

            observations++;
            Assert.NotSame(originalOptions, group.DefaultSeparatorOptions);
            Assert.Same(originalSelection, group.SelectedDefaultSeparator);
            Assert.DoesNotContain(originalSelection!, group.DefaultSeparatorOptions);
            Assert.Equal("Default(Space)", group.DefaultSeparatorOptions[0].DisplayName);
            Assert.Equal(restoresSession ? "Restored error" : null, group.Error);
            Assert.Equal(restoresSession ? " # " : " / ", group.CustomDefaultSeparator);
            throw failure;
        };

        var actualFailure = Assert.Throws<InvalidOperationException>(() => {
            if (restoresSession) {
                group.RestoreSessionState(new ContentInfoBarSessionState {
                    InfoBarId = group.InfoBarId,
                    Error = "Restored error",
                    CustomDefaultSeparator = " # ",
                    IsCustomDefaultSeparatorSelected = true,
                });
            }
            else {
                group.RefreshLocalization();
            }
        });

        Assert.Same(failure, actualFailure);
        Assert.Equal(1, observations);
        Assert.NotSame(originalOptions, group.DefaultSeparatorOptions);
        Assert.Same(originalSelection, group.SelectedDefaultSeparator);
        Assert.Equal(policy, group.BuildDraft().DefaultSeparator);
        Assert.Equal([nameof(group.Error), nameof(group.HasError)], notifications);
        Assert.Equal(0, changes);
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
    public void Configuring_reads_sparse_content_mode_and_separator_independently(bool isLeaf, int fields) {
        var loaded = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var content = (fields & 1) != 0
            ? new TextContent { Segments = [new LiteralText { Value = "Override used to infer mode" }] }
            : null;
        ContentMode? mode = (fields & 2) != 0 ? ContentMode.Standard : null;
        var separator = (fields & 4) != 0
            ? new SeparatorOverride(SeparatorOverrideMode.Explicit, " # ")
            : null;
        var item = new InfoBarItemRuntimeOverride {
            ItemId = "lens-model", ContentOverride = content, ContentMode = mode, SeparatorOverride = separator,
        };
        var leaf = new InfoBarLeafRuntimeOverride {
            CombinationItemId = "shooting-metadata", LeafId = "shoot-time",
            ContentOverride = content, ContentMode = mode, SeparatorOverride = separator,
        };
        var infoBar = new InfoBarRuntimeOverride {
            InfoBarId = "bottom-info", Items = isLeaf ? [] : [item], Leaves = isLeaf ? [leaf] : [],
        };
        var current = new RuntimeTemplateOverrides { InfoBars = [infoBar] };
        var items = infoBar.Items;
        var leaves = infoBar.Leaves;
        var segments = content?.Segments;
        var source = isLeaf
            ? loaded.Template.InfoBars.Single().Items.OfType<CombinationInfoBarItem>().Single()
                .Items.OfType<CombinationTextInfoBarItem>().Single(candidate => candidate.Id == "shoot-time").Content
            : loaded.Template.InfoBars.Single().Items.OfType<TextInfoBarItem>()
                .Single(candidate => candidate.Id == "lens-model").Content;
        var sourceSegments = source.Segments;
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);

        var slot = FindConfiguredSlot(editor, isLeaf);
        var draft = slot.BuildDraft();
        Assert.Equal((fields & 3) == 1 ? ContentMode.Custom : ContentMode.Standard, draft.Mode);
        Assert.Equal(separator ?? new SeparatorOverride(SeparatorOverrideMode.Inherit), draft.Separator);
        Assert.Equal(separator is not null, slot.IsCustomSeparatorVisible);
        if (separator is not null) {
            Assert.Equal(" # ", slot.CustomSeparator);
            Assert.NotSame(separator, draft.Separator);
        }
        Assert.True(TextContentUtilities.AreTokensEqual(source, draft.Content));
        Assert.NotSame(source, draft.Content);
        Assert.False(editor.IsDirty);
        Assert.Same(infoBar, Assert.Single(current.InfoBars));
        Assert.Same(items, infoBar.Items);
        Assert.Same(leaves, infoBar.Leaves);
        Assert.Same(sourceSegments, source.Segments);
        Assert.Same(segments, content?.Segments);
        Assert.Same(content, isLeaf ? leaf.ContentOverride : item.ContentOverride);
        Assert.Equal(mode, isLeaf ? leaf.ContentMode : item.ContentMode);
        Assert.Same(separator, isLeaf ? leaf.SeparatorOverride : item.SeparatorOverride);
    }

    [Theory]
    [InlineData(false, "info-case")]
    [InlineData(false, "item-case")]
    [InlineData(false, "item-missing")]
    [InlineData(true, "info-case")]
    [InlineData(true, "combination-case")]
    [InlineData(true, "combination-missing")]
    [InlineData(true, "leaf-case")]
    [InlineData(true, "leaf-missing")]
    public void Configuring_ignores_case_mismatches_and_missing_runtime_content_targets(bool isLeaf, string mismatch) {
        var loaded = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var infoBar = new InfoBarRuntimeOverride {
            InfoBarId = mismatch == "info-case" ? "BOTTOM-INFO" : "bottom-info",
            DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Explicit, " # "),
            Items = isLeaf ? [] : [new InfoBarItemRuntimeOverride {
                ItemId = mismatch == "item-case" ? "LENS-MODEL" : "missing-item",
                ContentMode = ContentMode.Custom,
                SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
            }],
            Leaves = isLeaf ? [new InfoBarLeafRuntimeOverride {
                CombinationItemId = mismatch switch {
                    "combination-case" => "SHOOTING-METADATA",
                    "combination-missing" => "missing-combination",
                    _ => "shooting-metadata",
                },
                LeafId = mismatch switch {
                    "leaf-case" => "SHOOT-TIME",
                    "leaf-missing" => "missing-leaf",
                    _ => "shoot-time",
                },
                ContentMode = ContentMode.Custom,
                SeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.None),
            }] : [],
        };
        var current = new RuntimeTemplateOverrides { InfoBars = [infoBar] };
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);

        var group = Assert.Single(editor.InfoBars);
        var draft = FindConfiguredSlot(editor, isLeaf).BuildDraft();
        Assert.Equal(ContentMode.Standard, draft.Mode);
        Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Inherit), draft.Separator);
        Assert.Equal(mismatch == "info-case"
            ? new SeparatorOverride(SeparatorOverrideMode.Inherit)
            : infoBar.DefaultSeparatorOverride, group.BuildDraft().DefaultSeparator);
        Assert.False(FindConfiguredSlot(editor, isLeaf).IsCustomSeparatorVisible);
        Assert.False(editor.IsDirty);
    }

    [Theory]
    [InlineData("info", false)]
    [InlineData("info", true)]
    [InlineData("item", false)]
    [InlineData("item", true)]
    [InlineData("leaf", false)]
    [InlineData("leaf", true)]
    public void Configuring_rejects_only_duplicate_matching_runtime_content_targets(string level, bool matches) {
        var loaded = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var infoBar = new InfoBarRuntimeOverride { InfoBarId = "bottom-info" };
        var current = new RuntimeTemplateOverrides { InfoBars = [infoBar] };
        switch (level) {
            case "info":
                current.InfoBars.Clear();
                current.InfoBars.Add(new InfoBarRuntimeOverride { InfoBarId = matches ? "bottom-info" : "other-info" });
                current.InfoBars.Add(new InfoBarRuntimeOverride { InfoBarId = matches ? "bottom-info" : "other-info" });
                if (matches) {
                    current.InfoBars.Add(null!);
                }
                break;
            case "item":
                infoBar.Items.Add(new InfoBarItemRuntimeOverride { ItemId = matches ? "lens-model" : "other-item" });
                infoBar.Items.Add(new InfoBarItemRuntimeOverride { ItemId = matches ? "lens-model" : "other-item" });
                if (matches) {
                    infoBar.Items.Add(null!);
                }
                break;
            case "leaf":
                infoBar.Leaves.Add(new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = matches ? "shooting-params" : "other-leaf",
                });
                infoBar.Leaves.Add(new InfoBarLeafRuntimeOverride {
                    CombinationItemId = "shooting-metadata", LeafId = matches ? "shooting-params" : "other-leaf",
                });
                if (matches) {
                    infoBar.Leaves.Add(null!);
                }
                break;
        }
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        if (matches) {
            Assert.Throws<InvalidOperationException>(() =>
                editor.Configure(loaded.Template, effective, current, loaded.Capabilities));
        } else {
            editor.Configure(loaded.Template, effective, current, loaded.Capabilities);
            Assert.Equal(4, Assert.Single(editor.InfoBars).Slots.Count);
            Assert.All(editor.InfoBars.Single().Slots, slot => Assert.Equal(ContentMode.Standard, slot.BuildDraft().Mode));
            Assert.False(editor.IsDirty);
        }
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(SeparatorOverrideMode.Inherit, null, false)]
    [InlineData(SeparatorOverrideMode.None, null, false)]
    [InlineData(SeparatorOverrideMode.Explicit, " · ", false)]
    [InlineData(SeparatorOverrideMode.Explicit, " # ", true)]
    public void Configuring_preserves_info_bar_default_separator_policy_and_display(
        SeparatorOverrideMode? mode, string? value, bool selectsCustom) {
        var loaded = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var separator = mode is { } selectedMode ? new SeparatorOverride(selectedMode, value) : null;
        var infoBar = new InfoBarRuntimeOverride {
            InfoBarId = "bottom-info", DefaultSeparatorOverride = separator,
        };
        var current = new RuntimeTemplateOverrides { InfoBars = [infoBar] };
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);

        var group = Assert.Single(editor.InfoBars);
        var expected = separator ?? new SeparatorOverride(SeparatorOverrideMode.Inherit);
        Assert.Equal(expected, group.SelectedDefaultSeparator!.Override);
        Assert.Equal(expected, group.BuildDraft().DefaultSeparator);
        Assert.Equal(selectsCustom, group.IsCustomDefaultSeparatorVisible);
        if (value is not null) {
            Assert.Equal(value, group.CustomDefaultSeparator);
        }
        Assert.All(group.Slots, slot =>
            Assert.Equal(new SeparatorOverride(SeparatorOverrideMode.Inherit), slot.BuildDraft().Separator));
        Assert.Same(separator, infoBar.DefaultSeparatorOverride);
        Assert.False(editor.IsDirty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Configuring_does_not_read_the_unselected_runtime_content_list(bool isLeaf) {
        var loaded = LoadClassic();
        var effective = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        loaded.Template.InfoBars.Single().Items.RemoveAll(item =>
            isLeaf ? item is TextInfoBarItem : item is CombinationInfoBarItem);
        var infoBar = new InfoBarRuntimeOverride {
            InfoBarId = "bottom-info",
            DefaultSeparatorOverride = new SeparatorOverride(SeparatorOverrideMode.Inherit),
            Items = isLeaf ? null! : [new InfoBarItemRuntimeOverride {
                ItemId = "lens-model", ContentMode = ContentMode.Custom,
            }],
            Leaves = isLeaf ? [new InfoBarLeafRuntimeOverride {
                CombinationItemId = "shooting-metadata", LeafId = "shoot-time", ContentMode = ContentMode.Custom,
            }] : null!,
        };
        var current = new RuntimeTemplateOverrides { InfoBars = [infoBar] };
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        editor.Configure(loaded.Template, effective, current, loaded.Capabilities);

        Assert.Equal(2, Assert.Single(editor.InfoBars).Slots.Count);
        Assert.Equal(ContentMode.Custom, FindConfiguredSlot(editor, isLeaf).BuildDraft().Mode);
        Assert.Null(isLeaf ? (object?)infoBar.Items : infoBar.Leaves);
    }

    [Fact]
    public void Configuring_checks_duplicate_info_bar_overrides_before_missing_effective_targets() {
        var loaded = LoadClassic();
        var original = new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template);
        var effective = new EffectiveTemplate {
            Definition = original.Definition, Frame = original.Frame, Background = original.Background, InfoBars = [],
        };
        var current = new RuntimeTemplateOverrides { InfoBars = [
            new InfoBarRuntimeOverride { InfoBarId = "bottom-info" },
            new InfoBarRuntimeOverride { InfoBarId = "bottom-info" },
        ] };
        using var editor = new ContentSectionEditorViewModel(
            static _ => ContentSectionEditResult.NoChange(), static () => { });

        Assert.Throws<InvalidOperationException>(() =>
            editor.Configure(loaded.Template, effective, current, loaded.Capabilities));
    }

    private static ContentSlotEditorViewModel FindConfiguredSlot(ContentSectionEditorViewModel editor, bool isLeaf) {
        return editor.InfoBars.Single().Slots.Single(slot => isLeaf
            ? slot.Target.CombinationItemId == "shooting-metadata" && slot.Target.LeafId == "shoot-time"
            : slot.Target.ItemId == "lens-model");
    }

    private sealed class ObservedLocalizationService : ILocalizationService {
        private readonly LocalizationService _inner = new("en-US", preferencePath: null);

        public Action<string>? BeforeFormat { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged {
            add => _inner.PropertyChanged += value;
            remove => _inner.PropertyChanged -= value;
        }

        public event EventHandler? CultureChanged {
            add => _inner.CultureChanged += value;
            remove => _inner.CultureChanged -= value;
        }

        public CultureInfo Culture => _inner.Culture;
        public bool IsChinese => _inner.IsChinese;
        public bool IsEnglish => _inner.IsEnglish;
        public string Get(string key) => _inner.Get(key);
        public string Get(string key, string fallback) => _inner.Get(key, fallback);

        public string Format(string key, params object?[] arguments) {
            BeforeFormat?.Invoke(key);
            return _inner.Format(key, arguments);
        }

        public void Initialize() => _inner.Initialize();
        public void SetCulture(string cultureName) => _inner.SetCulture(cultureName);
    }

    private sealed class PendingHintService : IFontFallbackHintService {
        public TaskCompletionSource<CancellationToken> Started { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<string?> Completion { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string?> GetHintAsync(
            FontSpec font,
            string text,
            CancellationToken cancellationToken = default) {
            Started.TrySetResult(cancellationToken);
            return Completion.Task;
        }
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
