using Microsoft.Extensions.DependencyInjection;
using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Templates;
using Parergon.App.Services.WatermarkEditing;
using Parergon.App.ViewModels;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class UserTemplatePersistenceIntegrationTests {
    static UserTemplatePersistenceIntegrationTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            // The headless runtime has no dispatcher pump. Keep asynchronous
            // test continuations on xUnit's context after initializing Avalonia.
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Fact]
    public async Task Save_reload_update_and_save_as_keep_layout_rules_and_one_parent_level() {
        using var fixture = new Fixture();
        var viewModel = fixture.ViewModel;
        fixture.OpenClassic(allowBlurry: true);
        Edit(viewModel, new InfoBarPositionKey(), new InfoBarPositionValue(CanvasSide.Top));
        Edit(viewModel, new InfoBarSizeKey(), new PercentageValue(18m));
        Edit(viewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black));
        Edit(viewModel, new LogoSourceKey(LogoSlot.Logo1), new LogoSourceValue(LogoSource.Registered("brand.nikon")));
        Edit(viewModel, new LogoSourceKey(LogoSlot.Logo1), new LogoSourceValue(LogoSource.Auto));
        var slot = LensSlot(viewModel);
        slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
        slot.SimpleCustomText = "Travel signature";

        var saved = await viewModel.SaveActiveTemplateAsAsync("Travel", TestContext.Current.CancellationToken);
        Assert.False(viewModel.ContentEditor.IsDirty);
        Assert.False(viewModel.HasUnsavedTemplateChanges);
        Assert.Equal(saved.Id, viewModel.ActiveTemplateEntryId);
        Assert.Equal("classic-camera", saved.PresetId);
        Assert.Equal("classic-camera", saved.BaseTemplateSnapshot.Id);
        var loaded = await fixture.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken);
        Assert.True(RuntimeTemplateOverridesComparer.AreEqual(saved.SavedOverrides, loaded.SavedOverrides));
        var builder = new EffectiveTemplateBuilder(new WatermarkTemplateValidator());
        var effective = builder.Build(loaded.BaseTemplateSnapshot, loaded.SavedOverrides, loaded.DefaultsSnapshot);
        Assert.Equal(18m, effective.Frame.Top.Percent);
        Assert.Equal(loaded.BaseTemplateSnapshot.Frame.Bottom.Percent, effective.Frame.Top.TemplatePercent);
        Assert.Empty(loaded.SavedOverrides.Logos);
        var source = Assert.IsType<AutoLogoSource>(effective.InfoBars.SelectMany(bar => bar.Items)
            .OfType<EffectiveLogoInfoBarItem>().Single(item => item.Id == "primary-logo").ConfiguredSource);
        var logoResolver = new LogoSourceResolver(new LogoRegistry());
        Assert.True(logoResolver.TryResolve(source, "SONY", out var sony));
        Assert.True(logoResolver.TryResolve(source, "NIKON", out var nikon));
        Assert.NotEqual(sony!.AssetId, nikon!.AssetId);

        using var restarted = new Fixture(fixture.DirectoryPath);
        var documentAfterRestart = await restarted.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken);
        restarted.ViewModel.SetActiveUserTemplate(documentAfterRestart);
        Assert.False(restarted.ViewModel.HasUnsavedTemplateChanges);
        Assert.Equal("Travel signature", LensSlot(restarted.ViewModel).SimpleCustomText);
        Edit(restarted.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry));
        var updated = await restarted.ViewModel.SaveActiveTemplateAsync(TestContext.Current.CancellationToken);
        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal(saved.CreatedAt, updated.CreatedAt);
        Assert.Equal(saved.PresetRevision, updated.PresetRevision);
        Assert.True(updated.UpdatedAt > saved.UpdatedAt);
        Assert.False(restarted.ViewModel.HasUnsavedTemplateChanges);
        var sibling = await restarted.ViewModel.SaveActiveTemplateAsAsync("Exhibition", TestContext.Current.CancellationToken);
        Assert.NotEqual(saved.Id, sibling.Id);
        Assert.Equal(saved.PresetId, sibling.PresetId);
        Assert.Equal(saved.PresetRevision, sibling.PresetRevision);
        Assert.Equal(2, (await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task Invalid_content_blocks_saving_and_keeps_the_draft() {
        using var fixture = new Fixture();
        fixture.OpenClassic();
        LensSlot(fixture.ViewModel).ClearAllCommand.Execute(null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ViewModel.SaveActiveTemplateAsAsync("Invalid", TestContext.Current.CancellationToken));
        Assert.True(fixture.ViewModel.ContentEditor.IsDirty);
        Assert.True(fixture.ViewModel.ContentEditor.HasError);
        Assert.Empty(LensSlot(fixture.ViewModel).Tokens);
        Assert.True(fixture.ViewModel.HasUnsavedTemplateChanges);
        Assert.Empty(await fixture.Repository.LoadAllAsync(TestContext.Current.CancellationToken));
        Assert.Equal("classic-camera", fixture.ViewModel.ActiveTemplateEntryId);
    }

    [Fact]
    public async Task Failed_write_preserves_disk_and_saved_session_baseline() {
        using var fixture = new Fixture();
        fixture.OpenClassic(allowBlurry: true);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black));
        var saved = await fixture.ViewModel.SaveActiveTemplateAsAsync("Travel", TestContext.Current.CancellationToken);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry));
        fixture.Repository.FailUpdates = true;

        await Assert.ThrowsAsync<IOException>(() => fixture.ViewModel.SaveActiveTemplateAsync(TestContext.Current.CancellationToken));
        Assert.True(fixture.ViewModel.HasUnsavedTemplateChanges);
        var disk = await fixture.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken);
        Assert.Equal(saved.UpdatedAt, disk.UpdatedAt);
        Assert.Equal(BackgroundMode.Black, disk.SavedOverrides.BackgroundModeOverride);
        fixture.ViewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.False(fixture.ViewModel.HasUnsavedTemplateChanges);
        Assert.Equal(BackgroundMode.Black, SelectedBackground(fixture.ViewModel));
    }

    [Fact]
    public async Task Edits_during_a_write_remain_unsaved_and_restore_to_the_written_snapshot() {
        using var fixture = new Fixture();
        fixture.OpenClassic(allowBlurry: true);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black));
        var saved = await fixture.ViewModel.SaveActiveTemplateAsAsync("Travel", TestContext.Current.CancellationToken);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry));
        fixture.Repository.DelayUpdates = true;
        var saving = fixture.ViewModel.SaveActiveTemplateAsync(TestContext.Current.CancellationToken);
        await fixture.Repository.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.White));
        fixture.Repository.ReleaseWrite.TrySetResult();
        await saving;

        Assert.Equal(BackgroundMode.White, SelectedBackground(fixture.ViewModel));
        Assert.True(fixture.ViewModel.HasUnsavedTemplateChanges);
        Assert.Equal(BackgroundMode.Blurry, (await fixture.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken)).SavedOverrides.BackgroundModeOverride);
        fixture.ViewModel.RestoreSavedTemplateCommand.Execute(null);
        Assert.Equal(BackgroundMode.Blurry, SelectedBackground(fixture.ViewModel));
        Assert.False(fixture.ViewModel.HasUnsavedTemplateChanges);
    }

    [Fact]
    public async Task Stale_session_cannot_overwrite_a_renamed_template() {
        using var fixture = new Fixture();
        fixture.OpenClassic();
        var saved = await fixture.ViewModel.SaveActiveTemplateAsAsync("Original", TestContext.Current.CancellationToken);
        var renamed = await fixture.Repository.RenameAsync(saved.Id, "Renamed", TestContext.Current.CancellationToken);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black));

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.ViewModel.SaveActiveTemplateAsync(TestContext.Current.CancellationToken));
        var disk = await fixture.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken);
        Assert.Equal("Renamed", disk.Name);
        Assert.Equal(renamed.UpdatedAt, disk.UpdatedAt);
        Assert.True(fixture.ViewModel.HasUnsavedTemplateChanges);
    }

    [Theory]
    [InlineData("selection")]
    [InlineData("parameters")]
    [InlineData("content")]
    public async Task Save_as_does_not_interrupt_a_later_selection_or_edit(string laterAction) {
        using var fixture = new Fixture();
        fixture.OpenClassic(allowBlurry: true);
        Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black));
        fixture.Repository.DelayCreates = true;
        var saving = fixture.ViewModel.SaveActiveTemplateAsAsync("Travel", TestContext.Current.CancellationToken);
        await fixture.Repository.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        if (laterAction == "selection") {
            var other = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
                .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "minimal", "template.json"));
            fixture.ViewModel.SetActiveTemplate(other.Template, other.Capabilities);
        }
        else if (laterAction == "parameters") {
            Edit(fixture.ViewModel, new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Blurry));
        }
        else {
            var slot = LensSlot(fixture.ViewModel);
            slot.ApplyOption(slot.PickerOptions.Single(option => option.Kind == ContentPickerItemKind.CustomText));
            slot.SimpleCustomText = "A newer draft";
        }
        var currentEntryId = fixture.ViewModel.ActiveTemplateEntryId;
        fixture.Repository.ReleaseWrite.TrySetResult();
        var saved = await saving;

        Assert.Equal(currentEntryId, fixture.ViewModel.ActiveTemplateEntryId);
        Assert.NotEqual(saved.Id, currentEntryId);
        Assert.Equal(BackgroundMode.Black, saved.SavedOverrides.BackgroundModeOverride);
        Assert.Equal(laterAction != "selection", fixture.ViewModel.HasUnsavedTemplateChanges);
        if (laterAction == "parameters") {
            Assert.Equal(BackgroundMode.Blurry, SelectedBackground(fixture.ViewModel));
        }
        else if (laterAction == "content") {
            Assert.True(fixture.ViewModel.ContentEditor.IsDirty);
            Assert.Equal("A newer draft", LensSlot(fixture.ViewModel).SimpleCustomText);
        }

        fixture.ViewModel.SetActiveUserTemplate(await fixture.Repository.LoadAsync(saved.Id, TestContext.Current.CancellationToken));
        Assert.Equal(BackgroundMode.Black, SelectedBackground(fixture.ViewModel));
        Assert.False(fixture.ViewModel.HasUnsavedTemplateChanges);
    }

    private static void Edit(MainViewModel viewModel, WatermarkPropertyKey key, WatermarkPropertyValue value) {
        var result = viewModel.ApplyPropertyEdit(new PropertyEditCommand(key, value));
        Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
    }

    private static ContentSlotEditorViewModel LensSlot(MainViewModel viewModel) {
        return viewModel.ContentEditor.InfoBars.SelectMany(group => group.Slots)
            .Single(slot => slot.Target.ItemId == "lens-model");
    }

    private static BackgroundMode SelectedBackground(MainViewModel viewModel) {
        return viewModel.BackgroundEditor.ModeOptions.Single(option => option.IsSelected).Value;
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        private readonly bool _ownsDirectory;

        public Fixture(string? directoryPath = null) {
            _ownsDirectory = directoryPath is null;
            DirectoryPath = directoryPath ?? Directory.CreateTempSubdirectory("WatermarkUserTemplateIntegration-").FullName;
            var serializer = new UserTemplateSerializer();
            Repository = new ControlledRepository(new UserTemplateRepository(
                serializer, new UserTemplateStoreOptions { DirectoryPath = DirectoryPath }));
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(new LocalizationService("en-US", preferencePath: null))
                .AddSingleton<IUserTemplateRepository>(Repository)
                .AddSingleton<UserTemplateService>()
                .BuildServiceProvider();
            ViewModel = _services.GetRequiredService<MainViewModel>();
        }

        public string DirectoryPath { get; }
        public MainViewModel ViewModel { get; }
        public ControlledRepository Repository { get; }

        public void OpenClassic(bool allowBlurry = false) {
            var loaded = _services.GetRequiredService<TemplateLoader>().LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
            // Save/restore races need a third distinct state. Persist this explicit
            // fixture capability with the document without changing the built-in preset.
            var capabilities = allowBlurry
                ? new ResolvedCapabilitySet(loaded.Capabilities.Select(capability =>
                    capability.PropertyKey is BackgroundModeKey
                        ? capability with { AllowedBackgroundModes = [BackgroundMode.White, BackgroundMode.Blurry, BackgroundMode.Black] }
                        : capability))
                : loaded.Capabilities;
            ViewModel.SetActiveTemplate(loaded.Template, capabilities);
        }

        public void Dispose() {
            Repository.ReleaseWrite.TrySetResult();
            _services.Dispose();
            if (_ownsDirectory) {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        }
    }

    private sealed class ControlledRepository(IUserTemplateRepository inner) : IUserTemplateRepository {
        public bool FailUpdates { get; set; }
        public bool DelayUpdates { get; set; }
        public bool DelayCreates { get; set; }
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) =>
            inner.LoadAllAsync(cancellationToken);
        public Task<UserTemplateDocument> LoadAsync(string id, CancellationToken cancellationToken = default) =>
            inner.LoadAsync(id, cancellationToken);
        public async Task CreateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default) {
            if (DelayCreates) {
                WriteStarted.TrySetResult();
                await ReleaseWrite.Task.WaitAsync(cancellationToken);
            }
            await inner.CreateAsync(document, cancellationToken);
        }
        public Task<UserTemplateDocument> RenameAsync(string id, string name, CancellationToken cancellationToken = default) =>
            inner.RenameAsync(id, name, cancellationToken);
        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            inner.DeleteAsync(id, cancellationToken);

        public async Task UpdateAsync(
            UserTemplateDocument document,
            CancellationToken cancellationToken = default,
            DateTimeOffset? expectedUpdatedAt = null) {
            if (FailUpdates) {
                throw new IOException("Simulated storage failure.");
            }
            if (DelayUpdates) {
                WriteStarted.TrySetResult();
                await ReleaseWrite.Task.WaitAsync(cancellationToken);
            }
            await inner.UpdateAsync(document, cancellationToken, expectedUpdatedAt);
        }
    }
}
