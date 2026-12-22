using System.Text;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ApplicationConfigurationServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        AppContext.BaseDirectory, "test-artifacts", "application-configuration", Guid.NewGuid().ToString("N"));

    [Fact]
    public void BuiltInEmbeddedDefaultsLoadWithoutDiskConfigDirectory()
    {
        var service = ApplicationConfigurationService.CreateBuiltInDefaultsOnly();

        Assert.Empty(service.Warnings);
        Assert.True(service.Configuration.Global.CameraModelSymbols);
    }

    [Fact]
    public void ApplicationPathsUseParergonSettingsJson()
    {
        var paths = new ApplicationDataPaths(_directory);

        Assert.Equal(Path.Combine(_directory, "Parergon", "settings.json"), paths.SettingsPath);
    }

    [Fact]
    public void LoadingMissingFilesDoesNotCreateDirectories()
    {
        var service = new ApplicationConfigurationService(
            Path.Combine(_directory, "config", "defaults.json"),
            Path.Combine(_directory, "user", "settings.json"));

        Assert.False(Directory.Exists(_directory));
        Assert.False(service.Configuration.Global.CameraModelSymbols);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public void NullPathsAllowInMemoryPreferences()
    {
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
    public void PreferencesPersistAcrossRestartAndReturningToDefaultRemovesOverride()
    {
        var settingsPath = Path.Combine(_directory, "settings.json");
        var service      = new ApplicationConfigurationService(null, settingsPath);

        service.SetCameraModelSymbols(true);

        Assert.True(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
        var document = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.Equal(1, document["schemaVersion"]!.GetValue<int>());
        Assert.True(document["global"]!["cameraModelSymbols"]!.GetValue<bool>());

        service.SetCameraModelSymbols(false);

        Assert.False(new ApplicationConfigurationService(null, settingsPath).Configuration.Global.CameraModelSymbols);
        Assert.Null(JsonNode.Parse(File.ReadAllText(settingsPath))!["global"]);
        Assert.Empty(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));
    }

    [Fact]
    public void UserFalseOverridesADefaultTrue()
    {
        var defaultsPath = Write("defaults.json", """
                                                  { "schemaVersion": 1, "global": { "cameraModelSymbols": true } }
                                                  """);
        var settingsPath = Write("settings.json", """
                                                  { "schemaVersion": 1, "global": { "cameraModelSymbols": false } }
                                                  """);

        var service = new ApplicationConfigurationService(defaultsPath, settingsPath);

        Assert.Empty(service.Warnings);
        Assert.False(service.Configuration.Global.CameraModelSymbols);
    }

    [Fact]
    public void RetiredTemplateDefaultsInOlderSettingsAreIgnoredAndDroppedOnTheNextSave()
    {
        var settingsPath = Write("settings.json", """
                                                  {
                                                    "schemaVersion": 1,
                                                    "global": { "cameraModelSymbols": false },
                                                    "templateDefaults": { "borderPercent": 4, "infoBar": { "backgroundColor": null } }
                                                  }
                                                  """);
        var service = new ApplicationConfigurationService(null, settingsPath);

        Assert.Empty(service.Warnings);
        Assert.False(service.Configuration.Global.CameraModelSymbols);
        service.SetCameraModelSymbols(true);

        var document = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.Null(document["templateDefaults"]);
        Assert.True(document["global"]!["cameraModelSymbols"]!.GetValue<bool>());
        Assert.Empty(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));
    }

    [Fact]
    public void SameValueDoesNotWriteOrRaiseChanged()
    {
        var settingsPath = Write("settings.json", """{"schemaVersion":1} """);
        var original     = File.ReadAllText(settingsPath);
        var service      = new ApplicationConfigurationService(null, settingsPath);
        var changes      = 0;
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
    [InlineData("{\"schemaVersion\":1,\"global\":{\"cameraModelSymbols\":true,\"cameraModelSymbols\":false}}")]
    public void InvalidUserConfigurationFallsBackToValidDefaults(string invalidJson)
    {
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
    public void InvalidDefaultsFallBackToBuiltInWhileValidUserSettingsStillLoad()
    {
        var defaultsPath = Write("defaults.json", """{"schemaVersion":99}""");
        var settingsPath = Write("settings.json", """
                                                  { "schemaVersion": 1, "global": { "cameraModelSymbols": true } }
                                                  """);

        var service = new ApplicationConfigurationService(defaultsPath, settingsPath);

        Assert.True(service.Configuration.Global.CameraModelSymbols);
        Assert.Single(service.Warnings);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"schemaVersion\":99,\"global\":{\"cameraModelSymbols\":true}}")]
    [InlineData("{\"schemaVersion\":1,\"futureSetting\":true}")]
    public void InvalidSettingsAreBackedUpByteForByteOnlyWhenFirstReplaced(string invalidJson)
    {
        Directory.CreateDirectory(_directory);
        var    settingsPath  = Path.Combine(_directory, "settings.json");
        byte[] originalBytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(invalidJson)];
        File.WriteAllBytes(settingsPath, originalBytes);
        var existingBackupPath = Write("settings.json.invalid-existing.bak", "Earlier backup");
        var service            = new ApplicationConfigurationService(null, settingsPath);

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
    public async Task ReplacingSettingsWaitsOutABriefLockHeldByAnotherReader()
    {
        Directory.CreateDirectory(_directory);
        var settingsPath = Write("settings.json", "old");
        var replacement  = Write(".settings-replacement.tmp", "new");
        // Without FileShare.Delete, Windows refuses to replace the file while this handle is open.
        var reader       = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(60, TestContext.Current.CancellationToken);
            await reader.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        ApplicationConfigurationService.ReplaceWithRetry(replacement, settingsPath);
        await release;

        Assert.Equal("new", File.ReadAllText(settingsPath));
        Assert.False(File.Exists(replacement));
    }

    [Fact]
    public void ReplacingSettingsStillFailsWhenTheLockOutlastsTheRetries()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(_directory);
        var settingsPath = Write("settings.json", "old");
        var replacement  = Write(".settings-replacement.tmp", "new");
        using (new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Assert.ThrowsAny<Exception>(() =>
                ApplicationConfigurationService.ReplaceWithRetry(replacement, settingsPath));
            Assert.True(error is UnauthorizedAccessException or IOException, error.GetType().Name);
        }

        Assert.Equal("old", File.ReadAllText(settingsPath));
        Assert.True(File.Exists(replacement));
    }

    [Fact]
    public void InvalidEncodingIsPreservedWithoutTranscodingInBackup()
    {
        Directory.CreateDirectory(_directory);
        var    settingsPath  = Path.Combine(_directory, "settings.json");
        byte[] originalBytes = [0xFF, 0xFE, 0xFD, 0x00, 0x80];
        File.WriteAllBytes(settingsPath, originalBytes);
        var service = new ApplicationConfigurationService(null, settingsPath);

        service.SetCameraModelSymbols(true);

        var backupPath = Assert.Single(Directory.GetFiles(_directory, "settings.json.invalid-*.bak"));
        Assert.Equal(originalBytes, File.ReadAllBytes(backupPath));
    }

    [Fact]
    public void FailedBackupPreservesOriginalAndCanBeRetriedAfterAccessIsRestored()
    {
        var settingsPath  = Write("settings.json", "Invalid configuration");
        var originalBytes = File.ReadAllBytes(settingsPath);
        var service       = new ApplicationConfigurationService(null, settingsPath);
        var changes       = 0;
        service.Changed += (_, _) => changes++;

        using (var lockedSettings = new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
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
    public void FailedSaveDoesNotPublishNewValueOrRaiseChanged()
    {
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

    [Fact]
    public void ExportDefaultsAndSkipDialogPersistSparsely()
    {
        var settingsPath = Path.Combine(_directory, "settings.json");
        var service      = new ApplicationConfigurationService(null, settingsPath);
        var customFolder = Path.Combine(_directory, "CustomExports");

        service.SetExportDefaults(customFolder, Parergon.App.Models.Exporting.OutputFormatMode.Jpeg, 88,
            appendSuffix: false, outputSuffix: "_custom");
        service.SetSkipExportDialog(true);

        var reloaded = new ApplicationConfigurationService(null, settingsPath);
        Assert.Equal(Path.GetFullPath(customFolder), reloaded.Configuration.Export.DefaultOutputFolder);
        Assert.Equal(Parergon.App.Models.Exporting.OutputFormatMode.Jpeg,
            reloaded.Configuration.Export.DefaultFormatMode);
        Assert.Equal(88, reloaded.Configuration.Export.DefaultJpegQuality);
        Assert.False(reloaded.Configuration.Export.AppendSuffix);
        Assert.Equal("_custom", reloaded.Configuration.Export.OutputSuffix);
        Assert.True(reloaded.Configuration.Export.SkipExportDialog);

        service.SetExportDefaults(null, Parergon.App.Models.Exporting.OutputFormatMode.Auto, 95, appendSuffix: true,
            outputSuffix: "_watermarked");
        service.SetSkipExportDialog(false);

        Assert.Null(JsonNode.Parse(File.ReadAllText(settingsPath))!["export"]);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":1,\"export\":{\"defaultJpegQuality\":101}}")]
    [InlineData("{\"schemaVersion\":1,\"export\":{\"outputSuffix\":\"bad/suffix\"}}")]
    public void InvalidExportSettingsFallBackToDefaults(string invalidJson)
    {
        var settingsPath = Write("settings.json", invalidJson);
        var service      = new ApplicationConfigurationService(null, settingsPath);

        Assert.Single(service.Warnings);
        Assert.Equal(95, service.Configuration.Export.DefaultJpegQuality);
        Assert.Equal("_watermarked", service.Configuration.Export.OutputSuffix);
    }

    [Fact]
    public void AppearanceSettingsAndCustomThemesCoexistSparselyWithGlobalAndExport()
    {
        var settingsPath = Path.Combine(_directory, "settings.json");
        var service      = new ApplicationConfigurationService(null, settingsPath);
        service.SetCameraModelSymbols(true);

        var customTheme = new Parergon.App.Models.Appearance.ThemeDefinition
        {
            Id    = "user.studio-teal",
            Name  = "Studio Teal",
            Light = new("#0D9488", "#FFFFFF", "#18181B"),
            Dark  = new("#14B8A6", "#1C2124", "#F4F5F7"),
        };

        service.SetAppearanceMode(Parergon.App.Models.Appearance.ApplicationTheme.Light);
        service.UpsertCustomTheme(customTheme, activate: true);

        var reloaded = new ApplicationConfigurationService(null, settingsPath);
        Assert.True(reloaded.Configuration.Global.CameraModelSymbols);
        Assert.Equal(Parergon.App.Models.Appearance.ApplicationTheme.Light, reloaded.Configuration.Appearance.Mode);
        Assert.Equal("user.studio-teal", reloaded.Configuration.Appearance.ActiveThemeId);
        Assert.Single(reloaded.Configuration.Appearance.CustomThemes);

        Assert.True(reloaded.RemoveCustomTheme("user.studio-teal",
            Parergon.App.Models.Appearance.BuiltInThemes.DefaultThemeId));
        reloaded.ResetAppearance();

        var doc = JsonNode.Parse(File.ReadAllText(settingsPath))!.AsObject();
        Assert.True(doc["global"]!["cameraModelSymbols"]!.GetValue<bool>());
        Assert.Null(doc["appearance"]);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1,"appearance":{"mode":"invalid"}}""")]
    [InlineData("""{"schemaVersion":1,"appearance":{"activeThemeId":""}}""")]
    [InlineData(
        """{"schemaVersion":1,"appearance":{"customThemes":[{"id":"builtin.spoof","name":"Bad","light":{"accent":"#0064FA","background":"#FFFFFF","foreground":"#1C1F23"},"dark":{"accent":"#2575F0","background":"#232429","foreground":"#F4F5F7"}}]}}""")]
    public void InvalidAppearanceSettingsFallBackToDefaults(string invalidJson)
    {
        var settingsPath = Write("settings.json", invalidJson);
        var service      = new ApplicationConfigurationService(null, settingsPath);

        Assert.Single(service.Warnings);
        Assert.Equal(Parergon.App.Models.Appearance.ApplicationTheme.Dark, service.Configuration.Appearance.Mode);
        Assert.Equal(Parergon.App.Models.Appearance.BuiltInThemes.DefaultThemeId,
            service.Configuration.Appearance.ActiveThemeId);
        Assert.Empty(service.Configuration.Appearance.CustomThemes);
    }

    [Fact]
    public void UpdateSectionPreferencesPersistSparselyAndNoopDoesNotRaiseChanged()
    {
        var settingsPath = Path.Combine(_directory, "settings.json");
        var service      = new ApplicationConfigurationService(null, settingsPath);
        var changes      = 0;
        service.Changed += (_, _) => changes++;

        service.SetUpdateAutoCheck(true);
        service.SetUpdateAutoCheck(true);
        service.SetSkippedUpdateVersion("1.2.3");
        service.SetUpdateMirrorPrefix("https://mirror.example.com/");
        Assert.Equal(3, changes);

        var reloaded = new ApplicationConfigurationService(null, settingsPath);
        Assert.True(reloaded.Configuration.Update.AutoCheck);
        Assert.Equal("1.2.3", reloaded.Configuration.Update.SkippedVersion);
        Assert.Equal("https://mirror.example.com/", reloaded.Configuration.Update.MirrorPrefix);

        reloaded.SetUpdateAutoCheck(false);
        reloaded.SetSkippedUpdateVersion(null);
        reloaded.SetUpdateMirrorPrefix("   ");
        Assert.Null(JsonNode.Parse(File.ReadAllText(settingsPath))!["update"]);

        var inMemory = new ApplicationConfigurationService(null, null);
        Assert.Equal(new Parergon.App.Models.Configuration.ApplicationConfiguration(), inMemory.Configuration);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string Write(string name, string content)
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }
}
