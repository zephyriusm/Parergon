using Microsoft.Extensions.DependencyInjection;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateBrowserTests {
    static TemplateBrowserTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            // Headless Avalonia has no dispatcher pump. Keep the test runner's
            // context so asynchronous repository/command continuations can run.
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public async Task Bury_frame_loads_as_an_independent_parent_with_its_own_children() {
        using var fixture = new Fixture(includeBury: true);
        var child = await fixture.SeedChildAsync("My Blur Frame", "bury_frame");

        await fixture.InitializeAsync();

        Assert.False(fixture.Browser.HasError);
        Assert.Equal(3, fixture.Browser.Groups.Count);
        var bury = Assert.Single(fixture.Browser.Groups, group => group.PresetId == "bury-frame");
        Assert.Equal("Blur Frame", bury.Name);
        Assert.False(bury.Preset!.IsUserTemplate);
        Assert.Equal(child.Id, Assert.Single(bury.Children).Id);
        Assert.Equal("bury-frame", child.PresetId);
        Assert.Empty(fixture.ClassicGroup.Children);

        bury.Preset.SelectCommand.Execute(null);
        Assert.Equal("bury-frame", fixture.Host.ActiveTemplateEntryId);
        Assert.Equal(2, fixture.Host.ContentEditor.InfoBars.SelectMany(group => group.Slots).Count());
    }

    [Fact]
    public async Task Overlay_frame_supports_nine_positions_and_selection_controls_its_saved_lines() {
        using var fixture = new Fixture(includeOverlay: true);
        await fixture.InitializeAsync();
        var overlay = Assert.Single(fixture.Browser.Groups, group => group.PresetId == "overlay-frame");
        overlay.Preset!.SelectCommand.Execute(null);

        Assert.False(fixture.Browser.HasError);
        Assert.False(fixture.Host.PositionEditor.IsVisible);
        Assert.True(fixture.Host.OverlayPositionEditor.IsVisible);
        Assert.Equal(9, fixture.Host.OverlayPositionEditor.Options.Count);
        Assert.Equal(OverlayAnchor.BottomRight, fixture.Host.OverlayPositionEditor.CurrentValue);
        Assert.Equal(OverlayAnchor.BottomRight, fixture.Host.OverlayPositionEditor.SelectedOption?.Value);
        var topLeftOption = fixture.Host.OverlayPositionEditor.Options.Single(
            option => option.Value == OverlayAnchor.TopLeft);
        fixture.Host.OverlayPositionEditor.SelectedOption = topLeftOption;
        Assert.Equal(OverlayAnchor.TopLeft, fixture.Host.OverlayPositionEditor.CurrentValue);
        Assert.Equal(OverlayAnchor.TopLeft, fixture.Host.OverlayPositionEditor.SelectedOption?.Value);
        Assert.Same(topLeftOption, fixture.Host.OverlayPositionEditor.SelectedOption);
        Assert.Same(topLeftOption, Assert.Single(fixture.Host.OverlayPositionEditor.Options, option => option.IsSelected));
        Assert.False(fixture.Host.OverlayPositionEditor.HasError);

        var slot = Assert.Single(fixture.Host.ContentEditor.InfoBars.SelectMany(group => group.Slots));
        Assert.Equal(4, slot.Tokens.Count);
        Assert.False(slot.IsSeparatorEditorVisible);
        Assert.False(slot.HasEnabledEditor);
        slot.ClearAllCommand.Execute(null);
        Assert.Empty(slot.Tokens);
        Assert.False(slot.IsActive);
        slot.PickerOptions.Single(option => option.Key == "exposure.iso").ToggleFieldCommand.Execute(null);
        slot.PickerOptions.Single(option => option.Key == "exposure.focalLength").ToggleFieldCommand.Execute(null);
        slot.PickerOptions.Single(option => option.Key == "exposure.aperture").ToggleFieldCommand.Execute(null);
        Assert.True(slot.IsActive);
        Assert.Equal(["exposure.iso", "exposure.focalLength", "exposure.aperture"], slot.Tokens.Select(token => token.Source));

        var saved = await fixture.Host.SaveActiveTemplateAsAsync("My Overlay", TestContext.Current.CancellationToken);
        Assert.Equal("overlay-frame", saved.PresetId);
        Assert.Equal(OverlayAnchor.TopLeft, saved.SavedOverrides.OverlayPosition!.Anchor);
        var content = Assert.Single(Assert.Single(saved.SavedOverrides.InfoBars).Items).ContentOverride!;
        Assert.Equal(["exposure.iso", "exposure.focalLength", "exposure.aperture"], content.Segments.OfType<MetadataField>()
            .Select(field => field.Source));
        Assert.Equal(MetadataValueFormats.LabelWithSpace,
            content.Segments.OfType<MetadataField>().Single(field => field.Source == "exposure.iso").ValueFormat);
        Assert.Equal(MetadataValueFormats.LabelWithSpace,
            content.Segments.OfType<MetadataField>().Single(field => field.Source == "exposure.aperture").ValueFormat);
        fixture.SelectClassic();
        Assert.False(fixture.Host.OverlayPositionEditor.IsVisible);
        Assert.True(fixture.Host.PositionEditor.IsVisible);
        Assert.Equal(4, fixture.Host.PositionEditor.Options.Count);
        Assert.Equal(CanvasSide.Bottom, fixture.Host.PositionEditor.SelectedOption?.Value);
        var topOption = fixture.Host.PositionEditor.Options.Single(
            option => option.Value == CanvasSide.Top);
        fixture.Host.PositionEditor.SelectedOption = topOption;
        Assert.Equal(CanvasSide.Top, fixture.Host.PositionEditor.CurrentValue);
        Assert.Same(topOption, fixture.Host.PositionEditor.SelectedOption);
        Assert.Same(topOption, Assert.Single(fixture.Host.PositionEditor.Options, option => option.IsSelected));
        Assert.True(LensSlot(fixture.Host).IsSeparatorEditorVisible);
    }

    [Fact]
    public async Task Catalog_loads_presets_with_one_level_of_children_and_reports_damaged_files() {
        using var fixture = new Fixture();
        var first = await fixture.SeedChildAsync("Travel");
        var second = await fixture.SeedChildAsync("Exhibition");
        await File.WriteAllTextAsync(
            Path.Combine(fixture.UserDirectory, $"{Guid.NewGuid():N}.json"),
            "{broken JSON",
            TestContext.Current.CancellationToken);

        await fixture.InitializeAsync();

        Assert.Equal(2, fixture.Browser.Groups.Count);
        var classic = fixture.ClassicGroup;
        Assert.Equal("classic-camera", classic.Preset!.Id);
        Assert.Equal(2, classic.Children.Count);
        Assert.Contains(classic.Children, child => child.Id == first.Id);
        Assert.Contains(classic.Children, child => child.Id == second.Id);
        Assert.All(classic.Children, child => {
            Assert.True(child.IsUserTemplate);
            Assert.Equal(classic.Preset.Id, child.UserDocument!.PresetId);
        });
        Assert.Empty(fixture.MinimalGroup.Children);
        Assert.True(fixture.Browser.HasError);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Browser.ErrorMessage));
    }

    [Fact]
    public async Task Clicking_a_preset_applies_it_without_expanding_and_expanding_does_not_select_it() {
        using var fixture = new Fixture();
        await fixture.SeedChildAsync("Travel");
        await fixture.InitializeAsync();
        fixture.MinimalGroup.Preset!.SelectCommand.Execute(null);
        fixture.Browser.RefreshState();
        var classic = fixture.ClassicGroup;
        Assert.False(classic.IsExpanded);

        classic.Preset!.SelectCommand.Execute(null);
        fixture.Browser.RefreshState();

        Assert.Equal("classic-camera", fixture.Host.ActiveTemplateEntryId);
        Assert.True(classic.Preset.IsSelected);
        Assert.False(classic.IsExpanded);

        fixture.MinimalGroup.Preset.SelectCommand.Execute(null);
        classic.ToggleExpandedCommand.Execute(null);
        fixture.Browser.RefreshState();

        Assert.True(classic.IsExpanded);
        Assert.Equal("minimal", fixture.Host.ActiveTemplateEntryId);
        Assert.True(fixture.MinimalGroup.Preset.IsSelected);
        Assert.False(classic.Preset.IsSelected);
    }

    [Fact]
    public async Task Save_as_updates_the_catalog_expands_the_parent_and_selects_a_same_level_sibling() {
        using var fixture = new Fixture(allowBlurry: true);
        await fixture.InitializeAsync();
        fixture.SelectClassic();
        EditBackground(fixture, BackgroundMode.Black);

        var first = await SaveAsAsync(fixture, "Travel");

        Assert.Equal("classic-camera", first.PresetId);
        Assert.True(fixture.ClassicGroup.IsExpanded);
        Assert.True(Assert.Single(fixture.ClassicGroup.Children).IsSelected);
        Assert.False(fixture.Host.HasUnsavedTemplateChanges);

        EditBackground(fixture, BackgroundMode.Blurry);
        var sibling = await SaveAsAsync(fixture, "Exhibition");

        Assert.NotEqual(first.Id, sibling.Id);
        Assert.Equal(first.PresetId, sibling.PresetId);
        Assert.Equal(first.PresetRevision, sibling.PresetRevision);
        Assert.Equal(2, fixture.ClassicGroup.Children.Count);
        Assert.Equal(sibling.Id, Assert.Single(fixture.ClassicGroup.Children, entry => entry.IsSelected).Id);
        Assert.Equal(2, (await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken)).Count);
        Assert.Equal(BackgroundMode.Black,
            (await fixture.Repository.LoadAsync(first.Id, TestContext.Current.CancellationToken)).SavedOverrides.BackgroundModeOverride);
        Assert.Equal(BackgroundMode.Blurry, sibling.SavedOverrides.BackgroundModeOverride);
    }

    [Fact]
    public async Task Renaming_keeps_the_unapplied_draft_and_subsequent_save_keeps_the_new_name() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Original");
        await fixture.InitializeAsync();
        var entry = Assert.Single(fixture.ClassicGroup.Children);
        entry.SelectCommand.Execute(null);
        SetSignature(fixture, "An unsaved travel signature");

        entry.RenameCommand.Execute(null);
        Assert.True(fixture.Browser.IsDialogOpen);
        fixture.Browser.NameInput = "旅行签名";
        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);
        fixture.Browser.RefreshState();

        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.Equal("旅行签名", Assert.Single(fixture.ClassicGroup.Children).Name);
        Assert.Equal("旅行签名", fixture.Host.ActiveTemplateName);
        Assert.True(fixture.Host.ContentEditor.IsDirty);
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.Equal("An unsaved travel signature", LensSlot(fixture.Host).SimpleCustomText);
        Assert.Empty((await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken))
            .SavedOverrides.InfoBars);

        await fixture.Browser.SaveCommand.ExecuteAsync(null);
        fixture.Browser.RefreshState();

        Assert.False(fixture.Host.ContentEditor.IsDirty);
        Assert.False(fixture.Host.HasUnsavedTemplateChanges);
        Assert.Equal("旅行签名", (await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken)).Name);
        Assert.Equal("旅行签名", Assert.Single(fixture.ClassicGroup.Children).Name);
    }

    [Fact]
    public async Task Canceling_delete_preserves_the_document_and_draft_confirming_selects_the_parent_and_evicts_the_session() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Travel");
        await fixture.InitializeAsync();
        var entry = Assert.Single(fixture.ClassicGroup.Children);
        entry.SelectCommand.Execute(null);
        LensSlot(fixture.Host).ClearAllCommand.Execute(null);
        fixture.Browser.RefreshState();
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);

        entry.DeleteCommand.Execute(null);
        fixture.Browser.CancelCommand.Execute(null);

        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.Equal(document.Id, fixture.Host.ActiveTemplateEntryId);
        Assert.True(fixture.Host.ContentEditor.IsDirty);
        Assert.Empty(LensSlot(fixture.Host).Tokens);
        Assert.Single(fixture.ClassicGroup.Children);
        Assert.Equal(document.Id, (await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken)).Id);

        entry.DeleteCommand.Execute(null);
        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);
        fixture.Browser.RefreshState();

        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.Empty(fixture.ClassicGroup.Children);
        Assert.Equal("classic-camera", fixture.Host.ActiveTemplateEntryId);
        Assert.False(fixture.Host.IsTemplateEntryDirty(document.Id));
        Assert.Empty(await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken));
        // Reopening the detached saved document verifies that deletion evicted
        // its cached session instead of resurrecting the discarded draft.
        fixture.Host.SetActiveUserTemplate(document);
        Assert.False(fixture.Host.ContentEditor.IsDirty);
        Assert.False(fixture.Host.HasUnsavedTemplateChanges);
        Assert.NotEmpty(LensSlot(fixture.Host).Tokens);
    }

    [Fact]
    public async Task Close_confirmation_includes_inactive_dirty_templates_and_cancel_preserves_their_drafts() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Unsaved travel");
        await fixture.InitializeAsync();
        var entry = Assert.Single(fixture.ClassicGroup.Children);
        entry.SelectCommand.Execute(null);
        SetSignature(fixture, "Keep this draft");
        fixture.MinimalGroup.Preset!.SelectCommand.Execute(null);
        fixture.Browser.RefreshState();
        Assert.False(fixture.Host.HasUnsavedTemplateChanges);
        Assert.True(fixture.Host.HasAnyUnsavedTemplateChanges);
        Assert.Contains(document.Name, fixture.Host.UnsavedTemplateNames);
        var closeConfirmed = false;
        fixture.Browser.CloseConfirmed += () => closeConfirmed = true;

        Assert.False(fixture.Browser.RequestClose());
        Assert.True(fixture.Browser.IsDialogOpen);
        Assert.Contains(document.Name, fixture.Browser.DialogMessage);
        fixture.Browser.CancelCommand.Execute(null);

        Assert.False(closeConfirmed);
        Assert.True(fixture.Host.HasAnyUnsavedTemplateChanges);
        entry.SelectCommand.Execute(null);
        Assert.True(fixture.Host.ContentEditor.IsDirty);
        Assert.Equal("Keep this draft", LensSlot(fixture.Host).SimpleCustomText);
        Assert.False(fixture.Browser.RequestClose());
        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);
        Assert.True(closeConfirmed);
    }

    [Fact]
    public async Task A_clean_session_can_close_without_showing_a_dialog() {
        using var fixture = new Fixture();
        await fixture.InitializeAsync();

        Assert.True(fixture.Browser.RequestClose());
        Assert.False(fixture.Browser.IsDialogOpen);
    }

    [Fact]
    public async Task Language_changes_localize_presets_but_preserve_custom_names_and_unapplied_text() {
        using var fixture = new Fixture();
        const string customName = "My 旅行版";
        var document = await fixture.SeedChildAsync(customName);
        await fixture.InitializeAsync();
        var entry = Assert.Single(fixture.ClassicGroup.Children);
        var englishPresetName = fixture.ClassicGroup.Preset!.Name;
        entry.SelectCommand.Execute(null);
        SetSignature(fixture, "Keep my custom text");

        fixture.Localization.SetCulture("zh-CN");
        fixture.Browser.RefreshLocalization();
        fixture.Browser.RefreshState();

        Assert.NotEqual(englishPresetName, fixture.ClassicGroup.Preset.Name);
        Assert.Equal(customName, entry.Name);
        Assert.Equal(customName, fixture.Host.ActiveTemplateName);
        Assert.Equal("Keep my custom text", LensSlot(fixture.Host).SimpleCustomText);
        Assert.True(fixture.Host.ContentEditor.IsDirty);
        Assert.Equal(customName, (await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Failed_save_as_keeps_the_dialog_and_configuration_and_reports_the_error() {
        using var fixture = new Fixture();
        await fixture.InitializeAsync();
        fixture.SelectClassic();
        EditBackground(fixture, BackgroundMode.Black);
        fixture.Repository.FailCreates = true;
        fixture.Browser.SaveAsCommand.Execute(null);
        fixture.Browser.NameInput = "Cannot write";

        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

        Assert.True(fixture.Browser.IsDialogOpen);
        Assert.True(fixture.Browser.HasDialogError);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Browser.DialogError));
        Assert.Equal("classic-camera", fixture.Host.ActiveTemplateEntryId);
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.Empty(fixture.ClassicGroup.Children);
        Assert.Empty(await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Failed_save_reports_an_error_and_keeps_the_existing_file_and_unsaved_configuration() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Travel");
        await fixture.InitializeAsync();
        Assert.Single(fixture.ClassicGroup.Children).SelectCommand.Execute(null);
        EditBackground(fixture, BackgroundMode.Black);
        fixture.Repository.FailUpdates = true;

        await fixture.Browser.SaveCommand.ExecuteAsync(null);

        Assert.True(fixture.Browser.HasError);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Browser.ErrorMessage));
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.Equal(document.UpdatedAt,
            (await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken)).UpdatedAt);
        Assert.Equal(BackgroundMode.Black, SelectedBackground(fixture.Host));
    }

    [Fact]
    public async Task Failed_delete_keeps_the_entry_and_selection_and_reports_a_dialog_error() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Travel");
        await fixture.InitializeAsync();
        var entry = Assert.Single(fixture.ClassicGroup.Children);
        entry.SelectCommand.Execute(null);
        fixture.Repository.FailDeletes = true;
        entry.DeleteCommand.Execute(null);

        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

        Assert.True(fixture.Browser.IsDialogOpen);
        Assert.True(fixture.Browser.HasDialogError);
        Assert.False(string.IsNullOrWhiteSpace(fixture.Browser.DialogError));
        Assert.Equal(document.Id, fixture.Host.ActiveTemplateEntryId);
        Assert.Equal(document.Id, Assert.Single(fixture.ClassicGroup.Children).Id);
        Assert.Equal(document.Id, (await fixture.Repository.LoadAsync(document.Id, TestContext.Current.CancellationToken)).Id);
    }

    [Fact]
    public async Task Hosts_own_browser_automatically_refreshes_dirty_commands_and_recovers_after_canceling_save_as() {
        using var fixture = new Fixture();
        var document = await fixture.SeedChildAsync("Travel");
        var browser = fixture.Host.TemplateBrowser;
        await browser.InitializeAsync(TestContext.Current.CancellationToken);
        var entry = Assert.Single(browser.Groups.SelectMany(group => group.Children));
        entry.SelectCommand.Execute(null);
        Assert.True(entry.IsSelected);
        Assert.False(entry.IsDirty);
        Assert.False(browser.SaveCommand.CanExecute(null));
        Assert.False(browser.RestoreCommand.CanExecute(null));
        var saveCommandNotifications = 0;
        var restoreCommandNotifications = 0;
        browser.SaveCommand.CanExecuteChanged += (_, _) => saveCommandNotifications++;
        browser.RestoreCommand.CanExecuteChanged += (_, _) => restoreCommandNotifications++;

        // Deliberately use the host API directly, without any manual browser
        // refresh, to exercise the application-owned binding notifications.
        var result = fixture.Host.ApplyPropertyEdit(new PropertyEditCommand(
            new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black)));

        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
        Assert.True(entry.IsSelected);
        Assert.True(entry.IsDirty);
        Assert.True(browser.SaveCommand.CanExecute(null));
        Assert.True(browser.RestoreCommand.CanExecute(null));
        Assert.True(saveCommandNotifications > 0);
        Assert.True(restoreCommandNotifications > 0);
        Assert.True(browser.SaveAsCommand.CanExecute(null));

        browser.SaveAsCommand.Execute(null);
        Assert.True(browser.IsDialogOpen);
        Assert.False(browser.SaveAsCommand.CanExecute(null));
        browser.CancelCommand.Execute(null);

        Assert.False(browser.IsDialogOpen);
        Assert.True(browser.SaveAsCommand.CanExecute(null));
        Assert.True(browser.SaveCommand.CanExecute(null));
        Assert.True(entry.IsDirty);
        Assert.Equal(document.Id, fixture.Host.ActiveTemplateEntryId);
        Assert.Single(await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Invalid_save_as_names_do_not_write_or_change_selection_and_cancel_preserves_the_content_draft() {
        using var fixture = new Fixture();
        await fixture.InitializeAsync();
        fixture.SelectClassic();
        SetSignature(fixture, "Keep this unsaved signature");
        var selectedId = fixture.Host.ActiveTemplateEntryId;
        fixture.Browser.SaveAsCommand.Execute(null);

        foreach (var invalidName in new[] { "   ", new string('x', 81) }) {
            fixture.Browser.NameInput = invalidName;
            await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

            Assert.True(fixture.Browser.IsDialogOpen);
            Assert.True(fixture.Browser.HasDialogError);
            Assert.False(string.IsNullOrWhiteSpace(fixture.Browser.DialogError));
            Assert.Equal(selectedId, fixture.Host.ActiveTemplateEntryId);
            Assert.True(fixture.Host.ContentEditor.IsDirty);
            Assert.Equal("Keep this unsaved signature", LensSlot(fixture.Host).SimpleCustomText);
            Assert.Empty(fixture.ClassicGroup.Children);
            Assert.Empty(await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken));
            Assert.False(Directory.Exists(fixture.UserDirectory));
        }

        fixture.Browser.CancelCommand.Execute(null);

        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.Equal(selectedId, fixture.Host.ActiveTemplateEntryId);
        Assert.True(fixture.Host.ContentEditor.IsDirty);
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.Equal("Keep this unsaved signature", LensSlot(fixture.Host).SimpleCustomText);
    }

    private static async Task<UserTemplateDocument> SaveAsAsync(Fixture fixture, string name) {
        fixture.Browser.RefreshState();
        fixture.Browser.SaveAsCommand.Execute(null);
        Assert.True(fixture.Browser.IsDialogOpen);
        fixture.Browser.NameInput = name;
        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);
        fixture.Browser.RefreshState();
        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.False(fixture.Browser.HasDialogError);
        Assert.NotNull(fixture.Host.ActiveTemplateEntryId);
        return await fixture.Repository.LoadAsync(fixture.Host.ActiveTemplateEntryId, TestContext.Current.CancellationToken);
    }

    private static void EditBackground(Fixture fixture, BackgroundMode mode) {
        var result = fixture.Host.ApplyPropertyEdit(new PropertyEditCommand(
            new BackgroundModeKey(), new BackgroundModeValue(mode)));
        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
        fixture.Browser.RefreshState();
    }

    private static void SetSignature(Fixture fixture, string text) {
        var slot = LensSlot(fixture.Host);
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = text;
        fixture.Browser.RefreshState();
    }

    private static ContentSlotEditorViewModel LensSlot(MainViewModel host) =>
        host.ContentEditor.InfoBars.SelectMany(group => group.Slots)
            .Single(slot => slot.Target.ItemId == "lens-model");

    private static BackgroundMode SelectedBackground(MainViewModel host) =>
        host.BackgroundEditor.ModeOptions.Single(option => option.IsSelected).Value;

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        private readonly string _directoryPath;
        private readonly string _templatesDirectory;
        private readonly UserTemplateSerializer _serializer = new();

        public Fixture(bool includeBury = false, bool includeOverlay = false, bool allowBlurry = false) {
            _directoryPath = Directory.CreateTempSubdirectory("WatermarkTemplateBrowserTests-").FullName;
            UserDirectory = Path.Combine(_directoryPath, "users");
            _templatesDirectory = Path.Combine(_directoryPath, "templates");
            var presetFolders = includeBury
                ? new[] { "classic_camera", "minimal", "bury_frame" }
                : new[] { "classic_camera", "minimal" };
            if (includeOverlay) {
                presetFolders = presetFolders.Append("overlay_frame").ToArray();
            }
            foreach (var presetFolder in presetFolders) {
                var sourceDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", presetFolder);
                var targetDirectory = Directory.CreateDirectory(Path.Combine(_templatesDirectory, presetFolder)).FullName;
                foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*.json")) {
                    File.Copy(file, Path.Combine(targetDirectory, Path.GetFileName(file)));
                }
            }

            if (allowBlurry) {
                // Sibling isolation uses three distinct backgrounds. Only this
                // temporary catalog allows blurry; the shipped classic preset does not.
                var capabilityPath = Path.Combine(_templatesDirectory, "classic_camera", "capabilities.json");
                var root = JsonNode.Parse(File.ReadAllText(capabilityPath))!;
                var mode = root["properties"]!.AsArray().Single(property =>
                    property!["key"]!.GetValue<string>() == "background.mode")!;
                mode["allowedValues"] = new JsonArray("white", "blurry", "black");
                File.WriteAllText(capabilityPath, root.ToJsonString());
            }

            Repository = new ControlledRepository(new UserTemplateRepository(
                _serializer, new UserTemplateStoreOptions { DirectoryPath = UserDirectory }));
            Localization = new LocalizationService("en-US", preferencePath: null);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(Localization)
                .AddSingleton<IUserTemplateRepository>(Repository)
                .AddSingleton<UserTemplateService>()
                .BuildServiceProvider();
            Host = _services.GetRequiredService<MainViewModel>();
            Browser = new TemplateBrowserViewModel(
                Host,
                _services.GetRequiredService<TemplateLoader>(),
                _services.GetRequiredService<UserTemplateService>(),
                Localization,
                _templatesDirectory);
        }

        public string UserDirectory { get; }
        public MainViewModel Host { get; }
        public TemplateBrowserViewModel Browser { get; }
        public ControlledRepository Repository { get; }
        public LocalizationService Localization { get; }
        public TemplateBrowserGroupViewModel ClassicGroup => Browser.Groups.Single(group => group.Preset?.Id == "classic-camera");
        public TemplateBrowserGroupViewModel MinimalGroup => Browser.Groups.Single(group => group.Preset?.Id == "minimal");

        public Task InitializeAsync() => Browser.InitializeAsync(TestContext.Current.CancellationToken);

        public void SelectClassic() {
            ClassicGroup.Preset!.SelectCommand.Execute(null);
            Browser.RefreshState();
        }

        public async Task<UserTemplateDocument> SeedChildAsync(string name, string presetFolder = "classic_camera") {
            var loaded = _services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(_templatesDirectory, presetFolder, "template.json"));
            var now = DateTimeOffset.UtcNow;
            var document = _serializer.Create(
                Guid.NewGuid().ToString("N"), name, loaded.Template.Id,
                loaded.Template, loaded.Capabilities, BuiltInTemplateDefaults.Standard,
                new RuntimeTemplateOverrides(), now, now);
            await Repository.CreateAsync(document, TestContext.Current.CancellationToken);
            return document;
        }

        public void Dispose() {
            Browser.Dispose();
            _services.Dispose();
            Directory.Delete(_directoryPath, recursive: true);
        }
    }

    private sealed class ControlledRepository(IUserTemplateRepository inner) : IUserTemplateRepository {
        public bool FailCreates { get; set; }
        public bool FailUpdates { get; set; }
        public bool FailDeletes { get; set; }

        public Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            inner.LoadAllAsync(cancellationToken);

        public Task<UserTemplateDocument> LoadAsync(string id, CancellationToken cancellationToken = default) =>
            inner.LoadAsync(id, cancellationToken);

        public Task CreateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default) =>
            FailCreates
                ? Task.FromException(new IOException("Simulated create failure."))
                : inner.CreateAsync(document, cancellationToken);

        public Task UpdateAsync(
            UserTemplateDocument document,
            CancellationToken cancellationToken = default,
            DateTimeOffset? expectedUpdatedAt = null) =>
            FailUpdates
                ? Task.FromException(new IOException("Simulated update failure."))
                : inner.UpdateAsync(document, cancellationToken, expectedUpdatedAt);

        public Task<UserTemplateDocument> RenameAsync(string id, string name, CancellationToken cancellationToken = default) =>
            inner.RenameAsync(id, name, cancellationToken);

        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            FailDeletes
                ? Task.FromException(new IOException("Simulated delete failure."))
                : inner.DeleteAsync(id, cancellationToken);
    }
}
