using System.Globalization;
using Parergon.App.Models.Templates;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class ContentApplyToDropdownTests {
    [Fact]
    public void Selection_summary_follows_actual_targets_and_notifies_after_language_refresh() {
        var loaded = LoadClassic();
        var localization = new LocalizationService(LocalizationService.EnglishCultureName, preferencePath: null);
        using var editor = CreateEditor(loaded, localization);
        var notifications = 0;
        editor.PropertyChanged += (_, args) => {
            if (args.PropertyName == nameof(editor.SelectionSummary)) {
                notifications++;
            }
        };
        Assert.Equal("1 selected", editor.SelectionSummary);

        editor.ToggleContentTarget(editor.ApplyToOptions[1].Target);

        Assert.Equal("2 selected", editor.SelectionSummary);
        Assert.Equal(1, notifications);
        var originalCurrentUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultThreadCurrentUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try {
            localization.SetCulture(LocalizationService.ChineseCultureName);
            editor.RefreshLocalization();

            Assert.Equal("已选择 2 项", editor.SelectionSummary);
            Assert.Equal(2, notifications);
            Assert.False(editor.IsDirty);
        }
        finally {
            localization.SetCulture(originalCurrentUiCulture.Name);
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultThreadCurrentUiCulture;
            CultureInfo.CurrentUICulture = originalCurrentUiCulture;
        }
    }

    [Fact]
    public void Apply_to_popup_stays_open_through_multi_selection_and_editor_refresh() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        editor.IsApplyToPopupOpen = true;

        editor.ApplyToOptions[1].ToggleApplyToCommand.Execute(null);
        Configure(editor, loaded);

        Assert.True(editor.IsApplyToPopupOpen);
        Assert.Equal("2 selected", editor.SelectionSummary);
        Assert.False(editor.IsDirty);

        editor.ApplyToOptions[0].ToggleApplyToCommand.Execute(null);
        editor.ApplyToOptions[1].ToggleApplyToCommand.Execute(null);

        Assert.True(editor.IsApplyToPopupOpen);
        Assert.Single(editor.SelectedContentTargets);
        Assert.Equal("1 selected", editor.SelectionSummary);
    }

    [Fact]
    public void Clicking_a_lower_region_closes_popup_and_restores_single_selection() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        editor.IsApplyToPopupOpen = true;
        editor.ToggleContentTarget(editor.ApplyToOptions[1].Target);
        var primary = editor.ApplyToOptions[0];

        primary.SelectCommand.Execute(null);

        Assert.False(editor.IsApplyToPopupOpen);
        Assert.Equal(primary.Target, Assert.Single(editor.SelectedContentTargets));
        Assert.Equal("1 selected", editor.SelectionSummary);
    }

    [Fact]
    public void Switching_or_clearing_template_closes_popup_and_updates_count() {
        var loaded = LoadClassic();
        using var editor = CreateEditor(loaded);
        editor.IsApplyToPopupOpen = true;
        editor.ToggleContentTarget(editor.ApplyToOptions[1].Target);

        Configure(editor, loaded, resetSelection: true);

        Assert.False(editor.IsApplyToPopupOpen);
        Assert.Equal("1 selected", editor.SelectionSummary);
        editor.IsApplyToPopupOpen = true;
        editor.Configure(null, null, new RuntimeTemplateOverrides(), loaded.Capabilities);
        Assert.False(editor.IsApplyToPopupOpen);
        Assert.Equal("0 selected", editor.SelectionSummary);
        Assert.Empty(editor.ApplyToOptions);
    }

    private static ContentSectionEditorViewModel CreateEditor(
        TemplateLoadResult loaded,
        ILocalizationService? localization = null) {
        var editor = new ContentSectionEditorViewModel(
            _ => ContentSectionEditResult.NoChange(), static () => { }, localizationService: localization);
        Configure(editor, loaded);
        return editor;
    }

    private static void Configure(
        ContentSectionEditorViewModel editor,
        TemplateLoadResult loaded,
        bool resetSelection = false) {
        editor.Configure(loaded.Template,
            new EffectiveTemplateBuilder(new WatermarkTemplateValidator()).Build(loaded.Template),
            new RuntimeTemplateOverrides(), loaded.Capabilities, resetSelection);
    }

    private static TemplateLoadResult LoadClassic() {
        return new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
    }
}
