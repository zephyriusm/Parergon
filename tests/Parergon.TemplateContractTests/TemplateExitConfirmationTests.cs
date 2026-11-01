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

public sealed class TemplateExitConfirmationTests {
    static TemplateExitConfirmationTests() {
        var context = SynchronizationContext.Current;
        try {
            AvaloniaTestRuntime.EnsureInitialized();
        }
        finally {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirming_checked_exit_disables_prompts_for_active_and_inactive_changes(
        bool makeDirtyTemplateInactive) {
        using var fixture = new Fixture();
        fixture.EditBackground();
        if (makeDirtyTemplateInactive) {
            fixture.SelectPreset("minimal");
            Assert.False(fixture.Host.HasUnsavedTemplateChanges);
        }
        Assert.True(fixture.Host.HasAnyUnsavedTemplateChanges);
        var closeCount = 0;
        fixture.Browser.CloseConfirmed += () => closeCount++;

        Assert.False(fixture.Browser.RequestClose());
        Assert.True(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Browser.IsNameInputVisible);
        Assert.False(fixture.Browser.DoNotRemindOnExit);
        fixture.Browser.DoNotRemindOnExit = true;
        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(1, closeCount);
        Assert.True(fixture.Preferences.SuppressUnsavedChangesConfirmation);
        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.False(fixture.Browser.IsExitReminderOptionVisible);
        Assert.True(fixture.Host.HasAnyUnsavedTemplateChanges);
        Assert.True(fixture.Browser.RequestClose());
        Assert.False(fixture.Browser.IsDialogOpen);
    }

    [Fact]
    public void Canceling_checked_exit_preserves_edits_and_resets_the_next_confirmation() {
        using var fixture = new Fixture();
        fixture.EditBackground();
        var closeCount = 0;
        fixture.Browser.CloseConfirmed += () => closeCount++;
        Assert.False(fixture.Browser.RequestClose());
        fixture.Browser.DoNotRemindOnExit = true;

        fixture.Browser.CancelCommand.Execute(null);

        Assert.Equal(0, closeCount);
        Assert.False(fixture.Preferences.SuppressUnsavedChangesConfirmation);
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.False(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Browser.RequestClose());
        Assert.True(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Browser.DoNotRemindOnExit);
    }

    [Fact]
    public async Task Confirming_unchecked_exit_keeps_the_next_reminder_enabled() {
        using var fixture = new Fixture();
        fixture.EditBackground();
        var closeCount = 0;
        fixture.Browser.CloseConfirmed += () => closeCount++;
        Assert.False(fixture.Browser.RequestClose());
        Assert.False(fixture.Browser.DoNotRemindOnExit);

        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(1, closeCount);
        Assert.False(fixture.Preferences.SuppressUnsavedChangesConfirmation);
        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.False(fixture.Browser.RequestClose());
        Assert.True(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Browser.DoNotRemindOnExit);
    }

    [Fact]
    public async Task Confirmed_suppression_is_reused_by_a_new_preference_service_and_host() {
        var preferencePath = Path.Combine(Path.GetTempPath(),
            "ParergonTemplateExitTests", $"{Guid.NewGuid():N}.json");
        using (var fixture = new Fixture(new TemplateExitPreferences(preferencePath))) {
            fixture.EditBackground();
            Assert.False(fixture.Browser.RequestClose());
            fixture.Browser.DoNotRemindOnExit = true;
            await fixture.Browser.ConfirmCommand.ExecuteAsync(null);
            Assert.True(File.Exists(preferencePath));
        }

        var restoredPreferences = new TemplateExitPreferences(preferencePath);
        Assert.True(restoredPreferences.SuppressUnsavedChangesConfirmation);
        using var restarted = new Fixture(restoredPreferences);
        restarted.EditBackground();
        Assert.True(restarted.Host.HasUnsavedTemplateChanges);
        Assert.True(restarted.Browser.RequestClose());
        Assert.False(restarted.Browser.IsDialogOpen);
        Assert.False(restarted.Browser.IsExitReminderOptionVisible);
    }

    [Fact]
    public async Task Suppression_does_not_allow_exit_while_template_loading_is_busy() {
        using var fixture = new Fixture();
        fixture.Preferences.SetSuppressUnsavedChangesConfirmation(true);
        fixture.EditBackground();
        var pendingLoad = new TaskCompletionSource<IReadOnlyList<UserTemplateLoadResult>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Repository.PendingLoad = pendingLoad;
        using var browser = fixture.CreateBrowserWithoutThumbnails();
        var initialization = browser.InitializeAsync(TestContext.Current.CancellationToken);
        try {
            Assert.True(browser.IsBusy);
            Assert.False(browser.RequestClose());
            Assert.False(browser.IsDialogOpen);
            Assert.True(browser.HasError);
        }
        finally {
            pendingLoad.TrySetResult([]);
            await initialization;
        }

        Assert.False(browser.IsBusy);
        Assert.True(browser.RequestClose());
    }

    [Fact]
    public void Save_as_hides_the_exit_option_and_its_open_dialog_still_blocks_suppressed_exit() {
        using var fixture = new Fixture();
        fixture.Preferences.SetSuppressUnsavedChangesConfirmation(true);
        fixture.EditBackground();
        Assert.True(fixture.Browser.SaveAsCommand.CanExecute(null));

        fixture.Browser.SaveAsCommand.Execute(null);

        Assert.True(fixture.Browser.IsDialogOpen);
        Assert.True(fixture.Browser.IsNameInputVisible);
        Assert.False(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Browser.DoNotRemindOnExit);
        Assert.False(fixture.Browser.RequestClose());
        Assert.True(fixture.Browser.IsDialogOpen);
        fixture.Browser.CancelCommand.Execute(null);
        Assert.True(fixture.Browser.RequestClose());
    }

    [Fact]
    public async Task A_preference_write_failure_keeps_the_confirmation_open_and_does_not_close() {
        var blockedParent = Path.Combine(Path.GetTempPath(), $"ParergonExitBlocked-{Guid.NewGuid():N}");
        File.WriteAllText(blockedParent, "This file cannot be a preferences directory.");
        using var fixture = new Fixture(new TemplateExitPreferences(Path.Combine(blockedParent, "exit.json")));
        fixture.EditBackground();
        var closeCount = 0;
        fixture.Browser.CloseConfirmed += () => closeCount++;
        Assert.False(fixture.Browser.RequestClose());
        fixture.Browser.DoNotRemindOnExit = true;

        await fixture.Browser.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(0, closeCount);
        Assert.True(fixture.Browser.IsDialogOpen);
        Assert.True(fixture.Browser.IsExitReminderOptionVisible);
        Assert.True(fixture.Browser.DoNotRemindOnExit);
        Assert.True(fixture.Browser.HasDialogError);
        Assert.False(fixture.Preferences.SuppressUnsavedChangesConfirmation);
        Assert.True(fixture.Host.HasUnsavedTemplateChanges);
        Assert.False(fixture.Browser.IsBusy);
    }

    [Fact]
    public void A_clean_session_closes_without_showing_the_exit_option() {
        using var fixture = new Fixture();

        Assert.False(fixture.Host.HasAnyUnsavedTemplateChanges);
        Assert.True(fixture.Browser.RequestClose());
        Assert.False(fixture.Browser.IsDialogOpen);
        Assert.False(fixture.Browser.IsExitReminderOptionVisible);
        Assert.False(fixture.Preferences.SuppressUnsavedChangesConfirmation);
    }

    private sealed class Fixture : IDisposable {
        private readonly ServiceProvider _services;
        private readonly TemplateLoader _loader;
        private readonly LocalizationService _localization;

        public Fixture(TemplateExitPreferences? preferences = null) {
            Preferences = preferences ?? new TemplateExitPreferences(preferencePath: null);
            Repository = new ReadOnlyRepository();
            _localization = new LocalizationService("en-US", preferencePath: null);
            _services = new ServiceCollection().AddWatermarkApplication()
                .AddSingleton<ILocalizationService>(_localization)
                .AddSingleton<IUserTemplateRepository>(Repository)
                .AddSingleton<UserTemplateService>()
                .AddSingleton(Preferences)
                .BuildServiceProvider();
            _loader = _services.GetRequiredService<TemplateLoader>();
            Host = _services.GetRequiredService<MainViewModel>();
            SelectPreset("classic_camera");
        }

        public MainViewModel Host { get; }
        public TemplateBrowserViewModel Browser => Host.TemplateBrowser;
        public TemplateExitPreferences Preferences { get; }
        public ReadOnlyRepository Repository { get; }

        public void SelectPreset(string folder) {
            var loaded = _loader.LoadWithCapabilities(
                Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", folder, "template.json"));
            Host.SetActiveTemplate(loaded.Template, loaded.Capabilities);
        }

        public void EditBackground() {
            var result = Host.ApplyPropertyEdit(new PropertyEditCommand(
                new BackgroundModeKey(), new BackgroundModeValue(BackgroundMode.Black)));
            Assert.True(result.Status == PropertyEditStatus.Committed, result.Error ?? result.Status.ToString());
            Assert.True(Host.HasUnsavedTemplateChanges);
        }

        public TemplateBrowserViewModel CreateBrowserWithoutThumbnails() => new(
            Host, _loader, _services.GetRequiredService<UserTemplateService>(), _localization,
            exitPreferences: Preferences);

        public void Dispose() => _services.Dispose();
    }

    private sealed class ReadOnlyRepository : IUserTemplateRepository {
        public TaskCompletionSource<IReadOnlyList<UserTemplateLoadResult>>? PendingLoad { get; set; }

        public Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default) {
            cancellationToken.ThrowIfCancellationRequested();
            return PendingLoad is { } pending
                ? pending.Task.WaitAsync(cancellationToken)
                : Task.FromResult<IReadOnlyList<UserTemplateLoadResult>>([]);
        }

        public Task<UserTemplateDocument> LoadAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Exit confirmation tests do not load user template documents.");

        public Task CreateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Exit confirmation tests do not persist user template documents.");

        public Task UpdateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default,
            DateTimeOffset? expectedUpdatedAt = null) =>
            throw new NotSupportedException("Exit confirmation tests do not update user template documents.");

        public Task<UserTemplateDocument> RenameAsync(string id, string name,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Exit confirmation tests do not rename user template documents.");

        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Exit confirmation tests do not mutate user template storage.");
    }
}
