using System.Text.Json;
using Parergon.App.Services;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateExitPreferencesTests {
    [Fact]
    public void Missing_preference_keeps_confirmation_enabled_without_creating_directories() {
        var directory = CreateUniquePath();
        var paths = new ApplicationDataPaths(directory);

        var preferences = new TemplateExitPreferences(paths.TemplateExitPreferencePath);

        Assert.False(preferences.SuppressUnsavedChangesConfirmation);
        Assert.Equal(Path.Combine(paths.RootDirectory, "template-exit-preference.json"), paths.TemplateExitPreferencePath);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void Suppression_choice_survives_new_instances_and_can_be_disabled() {
        var path = Path.Combine(CreateUniquePath(), "template-exit-preference.json");
        var preferences = new TemplateExitPreferences(path);

        preferences.SetSuppressUnsavedChangesConfirmation(true);

        Assert.True(preferences.SuppressUnsavedChangesConfirmation);
        var reloaded = new TemplateExitPreferences(path);
        Assert.True(reloaded.SuppressUnsavedChangesConfirmation);
        using (var json = JsonDocument.Parse(File.ReadAllText(path))) {
            Assert.True(json.RootElement.GetProperty("suppressUnsavedChangesConfirmation").GetBoolean());
        }

        reloaded.SetSuppressUnsavedChangesConfirmation(false);

        Assert.False(reloaded.SuppressUnsavedChangesConfirmation);
        Assert.False(new TemplateExitPreferences(path).SuppressUnsavedChangesConfirmation);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"suppressUnsavedChangesConfirmation\":null}")]
    [InlineData("{\"suppressUnsavedChangesConfirmation\":\"true\"}")]
    public void Corrupt_or_incomplete_preference_safely_keeps_confirmation_enabled(string content) {
        var directory = CreateUniquePath();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "template-exit-preference.json");
        File.WriteAllText(path, content);

        var preferences = new TemplateExitPreferences(path);

        Assert.False(preferences.SuppressUnsavedChangesConfirmation);
        Assert.Equal(content, File.ReadAllText(path));
    }

    [Fact]
    public void Failed_write_does_not_activate_suppression() {
        var directory = CreateUniquePath();
        Directory.CreateDirectory(directory);
        var blockedParent = Path.Combine(directory, "blocked-parent");
        File.WriteAllText(blockedParent, "existing file");
        var preferences = new TemplateExitPreferences(Path.Combine(blockedParent, "template-exit-preference.json"));

        Assert.Throws<IOException>(() => preferences.SetSuppressUnsavedChangesConfirmation(true));

        Assert.False(preferences.SuppressUnsavedChangesConfirmation);
        Assert.Equal("existing file", File.ReadAllText(blockedParent));
    }

    [Fact]
    public void Unreadable_preference_keeps_confirmation_enabled() {
        var path = Path.Combine(CreateUniquePath(), "template-exit-preference.json");
        Directory.CreateDirectory(path);

        var preferences = new TemplateExitPreferences(path);

        Assert.False(preferences.SuppressUnsavedChangesConfirmation);
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public void Null_path_stores_preferences_only_in_memory() {
        var preferences = new TemplateExitPreferences(preferencePath: null);

        preferences.SetSuppressUnsavedChangesConfirmation(true);

        Assert.True(preferences.SuppressUnsavedChangesConfirmation);
        Assert.False(new TemplateExitPreferences(preferencePath: null).SuppressUnsavedChangesConfirmation);

        preferences.SetSuppressUnsavedChangesConfirmation(false);

        Assert.False(preferences.SuppressUnsavedChangesConfirmation);
    }

    private static string CreateUniquePath() => Path.Combine(
        Path.GetTempPath(), "Parergon.TemplateExitPreferencesTests", Guid.NewGuid().ToString("N"));
}
