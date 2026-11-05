using System.Text;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ApplicationConfigurationServiceTests : IDisposable {
    private readonly string _directory = Path.Combine(
        AppContext.BaseDirectory, "test-artifacts", "application-configuration", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ApplicationPathsUseParergonSettingsJson() {
        var paths = new ApplicationDataPaths(_directory);

        Assert.Equal(Path.Combine(_directory, "Parergon", "settings.json"), paths.SettingsPath);
    }

    [Fact]
    public void LoadingMissingFilesDoesNotCreateDirectories() {
        var service = new ApplicationConfigurationService(
            Path.Combine(_directory, "config", "defaults.json"),
            Path.Combine(_directory, "user", "settings.json"));

        Assert.False(Directory.Exists(_directory));
        Assert.False(service.Configuration.Global.CameraModelSymbols);
        Assert.Equal(50, service.Configuration.TemplateDefaults.Background.Blur);
        Assert.Equal(10m, service.Configuration.TemplateDefaults.BackgroundShadowPercent);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public void NullPathsAllowInMemoryPreferences() {
        var service = new ApplicationConfigurationService(null, null);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.SetCameraModelSymbols(true);
        service.SetCameraModelSymbols(true);

        Assert.True(service.Configuration.Global.CameraModelSymbols);
        Assert.Equal(1, changes);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void PreferencesPersistAcrossRestartAndReturningToDefaultRemovesOverride() {
        var settingsPath = Path.Combine(_directory, "settings.json");
        var service = new ApplicationConfigurationService(null, settingsPath);

        service.SetCameraModelSymbols(true);

        Assert.True(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
        var document = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.Equal(1, document["schemaVersion"]!.GetValue<int>());
        Assert.True(document["global"]!["cameraModelSymbols"]!.GetValue<bool>());
        Assert.Null(document["templateDefaults"]);

        service.SetCameraModelSymbols(false);

        Assert.False(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
        Assert.Null(JsonNode.Parse(File.ReadAllText(settingsPath))!["global"]);
        Assert.Empty(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));
    }

    [Fact]
    public void UserFalseZeroAndNullOverrideDefaultsWhileOtherValuesInherit() {
        var defaultsPath = Write("defaults.json", """
            {
              "schemaVersion": 1,
              "global": { "cameraModelSymbols": true },
              "templateDefaults": {
                "borderPercent": 7,
                "backgroundShadowPercent": 31,
                "background": { "mode": "black", "blur": 72 },
                "infoBar": {
                  "backgroundColor": "#FF123456",
                  "defaultFontId": "Inter.Regular",
                  "itemGapLogical": 4,
                  "autoForeground": true
                }
              }
            }
            """);
        var settingsPath = Write("settings.json", """
            {
              "schemaVersion": 1,
              "global": { "cameraModelSymbols": false },
              "templateDefaults": {
                "borderPercent": 0,
                "background": { "blur": 0 },
                "infoBar": {
                  "backgroundColor": null,
                  "defaultFontId": null,
                  "itemGapLogical": 0,
                  "autoForeground": false
                }
              }
            }
            """);

        var service = new ApplicationConfigurationService(defaultsPath, settingsPath);

        Assert.Empty(service.Warnings);
        Assert.False(service.Configuration.Global.CameraModelSymbols);
        var defaults = service.Configuration.TemplateDefaults;
        Assert.Equal(0m, defaults.BorderPercent);
        Assert.Equal(31m, defaults.BackgroundShadowPercent);
        Assert.Equal(BackgroundMode.Black, defaults.Background.Mode);
        Assert.Equal(0, defaults.Background.Blur);
        Assert.Null(defaults.InfoBar.BackgroundColor);
        Assert.Null(defaults.InfoBar.DefaultFontId);
        Assert.Equal(0m, defaults.InfoBar.ItemGapLogical);
        Assert.False(defaults.InfoBar.AutoForeground);
    }

    [Fact]
    public void SavingGlobalPreferencePreservesTemplateDefaultOverrides() {
        var settingsPath = Write("settings.json", """
            {
              "schemaVersion": 1,
              "templateDefaults": {
                "borderPercent": 4,
                "infoBar": { "backgroundColor": null, "rowGapLogical": 0 }
              }
            }
            """);
        var before = JsonNode.Parse(File.ReadAllText(settingsPath))!["templateDefaults"]!.DeepClone();
        var service = new ApplicationConfigurationService(null, settingsPath);

        service.SetCameraModelSymbols(true);

        var after = JsonNode.Parse(File.ReadAllText(settingsPath))!["templateDefaults"];
        Assert.True(JsonNode.DeepEquals(before, after));
        Assert.Equal(4m, new ApplicationConfigurationService(null, settingsPath).Configuration.TemplateDefaults.BorderPercent);
    }

    [Fact]
    public void SameValueDoesNotWriteOrRaiseChanged() {
        var settingsPath = Write("settings.json", """{"schemaVersion":1} """);
        var original = File.ReadAllText(settingsPath);
        var service = new ApplicationConfigurationService(null, settingsPath);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.SetCameraModelSymbols(false);

        Assert.Equal(original, File.ReadAllText(settingsPath));
        Assert.Equal(0, changes);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":2,\"global\":{\"cameraModelSymbols\":true}}")]
    [InlineData("{\"schemaVersion\":1,\"global\":{\"cameraModelSymbols\":1}}")]
    [InlineData("{\"schemaVersion\":1,\"global\":{\"unknown\":true}}")]
    [InlineData("{\"schemaVersion\":1,\"global\":null}")]
    [InlineData("{\"schemaVersion\":1,\"unknown\":true}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":null}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"background\":null}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"metadataDefaults\":null}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"infoBar\":null}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"borderPercent\":-1}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"borderPercent\":\"4\"}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"background\":{\"blur\":\"50\"}}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"background\":{\"blur\":101}}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"background\":{\"mode\":\"missing\"}}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"infoBar\":{\"logoBaseScale\":0}}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"infoBar\":{\"logoScalePercent\":76}}}")]
    [InlineData("{\"schemaVersion\":1,\"templateDefaults\":{\"borderColor\":\"white\"}}")]
    [InlineData("{\"schemaVersion\":1,\"global\":{\"cameraModelSymbols\":true,\"cameraModelSymbols\":false}}")]
    public void InvalidUserConfigurationFallsBackToValidDefaults(string invalidJson) {
        var defaultsPath = Write("defaults.json", """
            { "schemaVersion": 1, "global": { "cameraModelSymbols": true } }
            """);
        var settingsPath = Write("settings.json", invalidJson);

        var service = new ApplicationConfigurationService(defaultsPath, settingsPath);

        Assert.True(service.Configuration.Global.CameraModelSymbols);
        Assert.Single(service.Warnings);
        Assert.Contains(settingsPath, service.Warnings[0]);
    }

    [Fact]
    public void InvalidDefaultsFallBackToBuiltInWhileValidUserSettingsStillLoad() {
        var defaultsPath = Write("defaults.json", """{"schemaVersion":99}""");
        var settingsPath = Write("settings.json", """
            { "schemaVersion": 1, "global": { "cameraModelSymbols": true } }
            """);

        var service = new ApplicationConfigurationService(defaultsPath, settingsPath);

        Assert.True(service.Configuration.Global.CameraModelSymbols);
        Assert.Equal(0m, service.Configuration.TemplateDefaults.BorderPercent);
        Assert.Single(service.Warnings);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"schemaVersion\":99,\"templateDefaults\":{\"borderPercent\":4}}")]
    [InlineData("{\"schemaVersion\":1,\"futureSetting\":true,\"templateDefaults\":{\"borderPercent\":4}}")]
    public void InvalidSettingsAreBackedUpByteForByteOnlyWhenFirstReplaced(string invalidJson) {
        Directory.CreateDirectory(_directory);
        var settingsPath = Path.Combine(_directory, "settings.json");
        byte[] originalBytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(invalidJson)];
        File.WriteAllBytes(settingsPath, originalBytes);
        var existingBackupPath = Write("settings.json.invalid-existing.bak", "Earlier backup");
        var service = new ApplicationConfigurationService(null, settingsPath);

        Assert.Single(service.Warnings);
        service.SetCameraModelSymbols(false);
        Assert.Equal(originalBytes, File.ReadAllBytes(settingsPath));
        Assert.Single(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));

        service.SetCameraModelSymbols(true);

        var backupPath = Assert.Single(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"),
            path => path != existingBackupPath);
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));
        Assert.Equal("Earlier backup", File.ReadAllText(existingBackupPath));
        Assert.True(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);

        service.SetCameraModelSymbols(false);
        service.SetCameraModelSymbols(true);

        Assert.Equal(2, Directory.GetFiles(_directory, "settings.json.invalid-*.bak").Length);
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));
    }

    [Fact]
    public async Task ReplacingSettingsWaitsOutABriefLockHeldByAnotherReader() {
        Directory.CreateDirectory(_directory);
        var settingsPath = Write("settings.json", "old");
        var replacement = Write(".settings-replacement.tmp", "new");
        // Without FileShare.Delete, Windows refuses to replace the file while this handle is open.
        var reader = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () => {
            await Task.Delay(60, TestContext.Current.CancellationToken);
            await reader.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        ApplicationConfigurationService.ReplaceWithRetry(replacement, settingsPath);
        await release;

        Assert.Equal("new", File.ReadAllText(settingsPath));
        Assert.False(File.Exists(replacement));
    }

    [Fact]
    public void ReplacingSettingsStillFailsWhenTheLockOutlastsTheRetries() {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(_directory);
        var settingsPath = Write("settings.json", "old");
        var replacement = Write(".settings-replacement.tmp", "new");
        using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            var error = Assert.ThrowsAny<Exception>(() => ApplicationConfigurationService.ReplaceWithRetry(replacement, settingsPath));
            Assert.True(error is UnauthorizedAccessException or IOException, error.GetType().Name);
        }
        Assert.Equal("old", File.ReadAllText(settingsPath));
        Assert.True(File.Exists(replacement));
    }

    [Fact]
    public void InvalidEncodingIsPreservedWithoutTranscodingInBackup() {
        Directory.CreateDirectory(_directory);
        var settingsPath = Path.Combine(_directory, "settings.json");
        byte[] originalBytes = [0xFF, 0xFE, 0xFD, 0x00, 0x80];
        File.WriteAllBytes(settingsPath, originalBytes);
        var service = new ApplicationConfigurationService(null, settingsPath);

        service.SetCameraModelSymbols(true);

        var backupPath = Assert.Single(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));
    }

    [Fact]
    public void FailedBackupPreservesOriginalAndCanBeRetriedAfterAccessIsRestored() {
        var settingsPath = Write("settings.json", "Invalid configuration");
        var originalBytes = File.ReadAllBytes(settingsPath);
        var service = new ApplicationConfigurationService(null, settingsPath);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        using (var lockedSettings = new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            var exception = Record.Exception(() => service.SetCameraModelSymbols(true));
            Assert.True(exception is IOException or UnauthorizedAccessException,
                $"Expected a backup failure, received {exception?.GetType().Name ?? "no exception"}.");
            Assert.False(service.Configuration.Global.CameraModelSymbols);
            Assert.Equal(0, changes);
        }

        Assert.Equal(originalBytes, File.ReadAllBytes(settingsPath));
        service.SetCameraModelSymbols(true);

        Assert.True(service.Configuration.Global.CameraModelSymbols);
        Assert.Equal(1, changes);
        Assert.Contains(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"),
            path => File.ReadAllBytes(path).SequenceEqual(originalBytes));
    }

    [Fact]
    public void FailedSaveDoesNotPublishNewValueOrRaiseChanged() {
        Directory.CreateDirectory(_directory);
        var service = new ApplicationConfigurationService(null, _directory);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var exception = Record.Exception(() => service.SetCameraModelSymbols(true));
        Assert.True(exception is IOException or UnauthorizedAccessException,
            $"Expected a filesystem failure, received {exception?.GetType().Name ?? "no exception"}.");

        Assert.False(service.Configuration.Global.CameraModelSymbols);
        Assert.Equal(0, changes);
    }

    public void Dispose() {
        if (Directory.Exists(_directory)) {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string Write(string name, string content) {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }
}
