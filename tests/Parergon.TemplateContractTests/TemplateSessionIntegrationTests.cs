using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateSessionIntegrationTests {
    static TemplateSessionIntegrationTests() {
        AvaloniaTestRuntime.EnsureInitialized();
    }

    [Fact]
    public void Entries_of_one_preset_keep_independent_parameters_and_unapplied_drafts() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassicWithAllBackgroundModes(services);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        ChangeBackground(viewModel, BackgroundMode.White);
        var slot = GetLensSlot(viewModel);
        viewModel.ContentEditor.OpenTextStyleEditor(slot.Target);
        slot.ClearAllCommand.Execute(null);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.True(viewModel.ContentEditor.IsDirty);

        Open(viewModel, template, "exhibition", BackgroundMode.Blurry);
        Assert.Equal("exhibition", viewModel.ActiveTemplateEntryId);
        Assert.Equal("classic-camera", viewModel.ActivePresetId);
        Assert.Equal("classic-camera", viewModel.ActiveTemplateId);
        Assert.Equal("exhibition", viewModel.ActiveTemplateName);
        Assert.Equal(BackgroundMode.Blurry, GetBackground(viewModel));
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.NotEmpty(GetLensSlot(viewModel).Tokens);
        ChangeBackground(viewModel, BackgroundMode.Black);

        Open(viewModel, template, "travel", BackgroundMode.Black);
        Assert.Equal(BackgroundMode.White, GetBackground(viewModel));
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.True(viewModel.ContentEditor.IsDirty);
        Assert.Empty(GetLensSlot(viewModel).Tokens);
        Assert.Equal(slot.Target, viewModel.ContentEditor.SelectedContentTarget);
        Assert.True(GetLensSlot(viewModel).IsTextStyleEditorOpen);

        Open(viewModel, template, "exhibition", BackgroundMode.Blurry);
        Assert.Equal(BackgroundMode.Black, GetBackground(viewModel));
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.NotEmpty(GetLensSlot(viewModel).Tokens);
    }

    [Fact]
    public void Returning_to_saved_parameters_clears_dirty_and_notifies_bindings() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        Open(viewModel, LoadClassic(services), "travel", BackgroundMode.Black);
        var notifications = new List<bool>();
        viewModel.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(MainViewModel.HasUnsavedTemplateChanges)) {
                notifications.Add(viewModel.HasUnsavedTemplateChanges);
            }
        };
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.RestoreSavedTemplateCommand.CanExecute(null));

        ChangeBackground(viewModel, BackgroundMode.White);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.True(viewModel.RestoreSavedTemplateCommand.CanExecute(null));
        ChangeBackground(viewModel, BackgroundMode.Black);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.RestoreSavedTemplateCommand.CanExecute(null));
        Assert.Contains(true, notifications);
        Assert.False(notifications[^1]);
    }

    [Fact]
    public void Restore_saved_discards_draft_and_restores_child_baseline_instead_of_preset_defaults() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassicWithAllBackgroundModes(services);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        var target = GetLensSlot(viewModel).Target;
        viewModel.ContentEditor.OpenTextStyleEditor(target);
        GetLensSlot(viewModel).ClearAllCommand.Execute(null);
        ChangeBackground(viewModel, BackgroundMode.Blurry);

        viewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.Equal(BackgroundMode.Black, GetBackground(viewModel));
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.NotEmpty(GetLensSlot(viewModel).Tokens);
        Assert.Equal(target, viewModel.ContentEditor.SelectedContentTarget);
        Assert.True(GetLensSlot(viewModel).IsTextStyleEditorOpen);

        // The existing watermark reset still deliberately restores the preset.
        viewModel.ResetWatermarkCommand.Execute(null);
        Assert.Equal(BackgroundMode.White, GetBackground(viewModel));
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        viewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.Equal(BackgroundMode.Black, GetBackground(viewModel));
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        Open(viewModel, template, "other", BackgroundMode.White);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(viewModel.ContentEditor.IsDirty);
    }

    [Fact]
    public void Rejected_selection_keeps_current_entry_parameters_and_draft() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        GetLensSlot(viewModel).ClearAllCommand.Execute(null);
        Assert.Throws<ArgumentException>(() => viewModel.SetActiveTemplateEntry(
            "broken", "classic-camera", "Broken", template.Template, template.Capabilities,
            new RuntimeTemplateOverrides {
                InfoBarPosition = new InfoBarPositionRuntimeOverride {
                    InfoBarId = "missing-info-bar",
                    Side = CanvasSide.Top,
                },
            }));

        Assert.Equal("travel", viewModel.ActiveTemplateEntryId);
        Assert.Equal(BackgroundMode.Black, GetBackground(viewModel));
        Assert.True(viewModel.ContentEditor.IsDirty);
        Assert.Empty(GetLensSlot(viewModel).Tokens);
        Assert.True(viewModel.HasUnsavedTemplateChanges);

        // The failed candidate must not have been cached.
        Open(viewModel, template, "broken", BackgroundMode.White);
        Assert.Equal(BackgroundMode.White, GetBackground(viewModel));
        Assert.False(viewModel.HasUnsavedTemplateChanges);
    }

    [Fact]
    public void Applying_a_restored_content_draft_updates_working_state_without_changing_saved_baseline() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        var slot = GetLensSlot(viewModel);
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "My travel signature";

        Open(viewModel, template, "other", BackgroundMode.White);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        Assert.True(viewModel.ContentEditor.IsDirty);
        viewModel.ContentEditor.ApplyCommand.Execute(null);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.False(viewModel.ContentEditor.HasError);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        Assert.Equal("My travel signature", GetLensSlot(viewModel).SimpleCustomText);

        Open(viewModel, template, "other", BackgroundMode.White);
        Open(viewModel, template, "travel", BackgroundMode.Black);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.Equal("My travel signature", GetLensSlot(viewModel).SimpleCustomText);
        viewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.False(GetLensSlot(viewModel).IsSimpleCustomTextVisible);
    }

    [Fact]
    public void Live_content_commit_preserves_the_editor_and_section_reset_clears_applied_or_pending_changes() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        viewModel.EnableLiveContentEditing();
        var template = LoadClassic(services);
        Open(viewModel, template, "live", BackgroundMode.White);
        var slot = GetLensSlot(viewModel);

        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "Live signature";
        Assert.True(viewModel.ContentEditor.CanReset);
        viewModel.ContentEditor.ApplyCommand.Execute(null);

        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.Same(slot, GetLensSlot(viewModel));
        Assert.True(viewModel.ContentEditor.CanReset);
        Assert.True(viewModel.HasUnsavedTemplateChanges);

        viewModel.ContentEditor.ResetCommand.Execute(null);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.False(GetLensSlot(viewModel).IsSimpleCustomTextVisible);
        Assert.False(viewModel.ContentEditor.CanReset);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        slot = GetLensSlot(viewModel);
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        Assert.True(viewModel.ContentEditor.IsDirty);
        Assert.True(viewModel.ContentEditor.CanReset);
        viewModel.ContentEditor.ResetCommand.Execute(null);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.False(GetLensSlot(viewModel).IsSimpleCustomTextVisible);
    }

    [Theory]
    [InlineData(true, 18d, 6d)]
    [InlineData(false, 7d, 1d)]
    public void Spacing_live_commits_preserve_sliders_when_the_drag_direction_changes(
        bool editInfoBar,
        double increasedValue,
        double decreasedValue) {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        viewModel.SetActiveTemplate(template.Template, template.Capabilities);
        var editors = viewModel.SpacingEditor.Editors.ToArray();
        var editor = editors.Single(item => editInfoBar
            ? item.PropertyKey is InfoBarSizeKey
            : item.PropertyKey is SidebarWidthKey);
        var defaultValue = editor.Value;
        var collectionChanges = 0;
        var visibilityChanges = 0;
        viewModel.SpacingEditor.Editors.CollectionChanged += (_, _) => collectionChanges++;
        viewModel.SpacingEditor.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(SpacingEditorViewModel.IsVisible)) {
                visibilityChanges++;
            }
        };

        foreach (var value in new[] { increasedValue, decreasedValue, increasedValue, defaultValue }) {
            editor.Value = value;
            editor.CommitNow();

            Assert.Equal(value, editor.Value);
            Assert.False(editor.HasError);
            Assert.Equal(value != defaultValue, viewModel.HasUnsavedTemplateChanges);
            Assert.Equal(editors.Length, viewModel.SpacingEditor.Editors.Count);
            for (var index = 0; index < editors.Length; index++) {
                Assert.Same(editors[index], viewModel.SpacingEditor.Editors[index]);
            }
        }

        Assert.Equal(0, collectionChanges);
        Assert.Equal(0, visibilityChanges);
    }

    [Fact]
    public void Preset_selection_and_load_failure_preserve_the_session() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        viewModel.SetActiveTemplate(template.Template, template.Capabilities);
        ChangeBackground(viewModel, BackgroundMode.Black);
        GetLensSlot(viewModel).ClearAllCommand.Execute(null);
        viewModel.SetTemplateLoadFailure();
        Assert.Null(viewModel.ActiveTemplateEntryId);
        Assert.False(viewModel.HasUnsavedTemplateChanges);

        viewModel.SetActiveTemplate(template.Template, template.Capabilities);
        Assert.Equal("classic-camera", viewModel.ActiveTemplateEntryId);
        Assert.Equal(BackgroundMode.Black, GetBackground(viewModel));
        Assert.True(viewModel.ContentEditor.IsDirty);
        Assert.Empty(GetLensSlot(viewModel).Tokens);
        viewModel.ContentEditor.DiscardDraftCommand.Execute(null);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.True(viewModel.HasUnsavedTemplateChanges);
        viewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
    }

    private static ServiceProvider CreateServices() {
        return new ServiceCollection()
            .AddWatermarkApplication()
            .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
            .BuildServiceProvider();
    }

    [Fact]
    public void Shared_text_toolbar_keeps_styles_and_delimiters_scoped_to_the_selected_item() {
        using var services = CreateServices();
        var viewModel = services.GetRequiredService<MainViewModel>();
        var template = LoadClassic(services);
        Open(viewModel, template, "toolbar", BackgroundMode.White);
        var primaryTarget = GetLensSlot(viewModel).Target;
        viewModel.ContentEditor.SelectContentTarget(primaryTarget);
        var typography = viewModel.TypographyEditor.CurrentTarget!;
        typography.SelectedFamily = typography.FontFamilyOptions.Single(option => option.Family == "Montserrat");
        viewModel.TypographyEditor.CurrentTarget!.IsBold = true;
        viewModel.TypographyEditor.CurrentTarget!.IsItalic = true;
        viewModel.TypographyEditor.CurrentTarget!.SizeEditor!.Text = "18 pt";

        var secondaryTarget = viewModel.ContentEditor.InfoBars.Single().Slots
            .Single(slot => slot.Target.ItemId == "camera-model").Target;
        viewModel.ContentEditor.SelectContentTarget(secondaryTarget);
        var secondary = viewModel.ContentEditor.SelectedSlot!;
        secondary.SelectedSeparator = secondary.SeparatorOptions.Single(option => option.Override.Value == " | ");

        Assert.True(viewModel.ContentEditor.IsDirty);
        Assert.Equal(secondaryTarget, secondary.Target);
        Assert.Equal("font.montserrat.regular", viewModel.TypographyEditor.CurrentTarget!.SelectedFont!.FontId);
        viewModel.ContentEditor.SelectContentTarget(primaryTarget);
        Assert.Equal(primaryTarget, viewModel.ContentEditor.SelectedSlot!.Target);
        Assert.Equal("font.montserrat.bold-italic", viewModel.TypographyEditor.CurrentTarget!.SelectedFont!.FontId);
        Assert.Equal("18 pt", viewModel.TypographyEditor.CurrentTarget!.SizeEditor!.Text);
        Assert.NotEqual(" | ", viewModel.ContentEditor.SelectedSlot.SelectedSeparator!.Override.Value);

        viewModel.ContentEditor.ApplyCommand.Execute(null);
        Assert.False(viewModel.ContentEditor.IsDirty);
        viewModel.ContentEditor.SelectContentTarget(secondaryTarget);
        Assert.Equal(" | ", viewModel.ContentEditor.SelectedSlot!.SelectedSeparator!.Override.Value);
        Assert.Equal("font.montserrat.regular", viewModel.TypographyEditor.CurrentTarget!.SelectedFont!.FontId);
        viewModel.ContentEditor.SelectContentTarget(primaryTarget);
        Assert.True(viewModel.TypographyEditor.CurrentTarget!.IsBold);
        Assert.True(viewModel.TypographyEditor.CurrentTarget!.IsItalic);
    }

    private static TemplateLoadResult LoadClassic(ServiceProvider services) {
        return services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
            Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }

    private static TemplateLoadResult LoadClassicWithAllBackgroundModes(ServiceProvider services) {
        var loaded = LoadClassic(services);
        // Session isolation needs three distinct states; the shipped classic preset
        // deliberately allows only white and black. Extend only this test fixture.
        return loaded with {
            Capabilities = new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
                capability.PropertyKey is BackgroundModeKey
                    ? capability with { AllowedBackgroundModes = [BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black] }
                    : capability)),
        };
    }

    private static void Open(
        MainViewModel viewModel,
        TemplateLoadResult template,
        string entryId,
        BackgroundMode background) {
        viewModel.SetActiveTemplateEntry(
            entryId, template.Template.Id, entryId, template.Template, template.Capabilities,
            new RuntimeTemplateOverrides { BackgroundModeOverride = background });
    }

    private static ContentSlotEditorViewModel GetLensSlot(MainViewModel viewModel) {
        return viewModel.ContentEditor.InfoBars.SelectMany(infoBar => infoBar.Slots)
            .Single(slot => slot.Target.ItemId == "lens-model");
    }

    private static BackgroundMode GetBackground(MainViewModel viewModel) {
        return viewModel.BackgroundEditor.ModeOptions.Single(option => option.IsSelected).Value;
    }

    private static void ChangeBackground(MainViewModel viewModel, BackgroundMode mode) {
        var result = viewModel.ApplyPropertyEdit(new PropertyEditCommand(
            new BackgroundModeKey(), new BackgroundModeValue(mode)));
        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
    }
}
