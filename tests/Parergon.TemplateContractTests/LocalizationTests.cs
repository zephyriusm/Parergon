using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text;
using Parergon.App.Services.Localization;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LocalizationTestCollection {
    public const string Name = "Localization";
}

[Collection(LocalizationTestCollection.Name)]
public sealed class LocalizationTests {
    private const string ResourceBaseName = "Parergon.App.Services.Localization.Strings";

    private static readonly ResourceManager ResourceManager = new(
        ResourceBaseName,
        typeof(LocalizationService).Assembly);

    private static readonly string[] CriticalKeys = [
        "App_Title",
        "Window_Settings",
        "Window_Minimize",
        "Window_MaximizeRestore",
        "Window_Close",
        "Settings_Title",
        "Settings_Language",
        "Language_English",
        "Language_Chinese",
        "TemplateBrowser_Title",
        "Template_Minimal",
        "Template_ClassicCamera",
        "Template_BuryFrame",
        "Template_CardFrame",
        "ContentField_CameraMake",
        "Status_ImagesAddedWithFailures",
    ];

    [Fact]
    public void English_and_chinese_compiled_resources_have_matching_nonempty_keys() {
        var english = ReadResourceSet(CultureInfo.InvariantCulture);
        var chinese = ReadResourceSet(
            CultureInfo.GetCultureInfo(LocalizationService.ChineseCultureName));

        Assert.Empty(english.Keys.Except(chinese.Keys, StringComparer.Ordinal));
        Assert.Empty(chinese.Keys.Except(english.Keys, StringComparer.Ordinal));
        Assert.All(english, resource => Assert.False(
            string.IsNullOrWhiteSpace(resource.Value),
            $"English resource '{resource.Key}' is empty."));
        Assert.All(chinese, resource => Assert.False(
            string.IsNullOrWhiteSpace(resource.Value),
            $"Chinese resource '{resource.Key}' is empty."));
        Assert.All(english, resource => Assert.Equal(
            CompositeFormat.Parse(resource.Value).MinimumArgumentCount,
            CompositeFormat.Parse(chinese[resource.Key]).MinimumArgumentCount));
    }

    [Fact]
    public void Compiled_resources_include_the_critical_settings_and_template_keys() {
        var english = ReadResourceSet(CultureInfo.InvariantCulture);
        var chinese = ReadResourceSet(
            CultureInfo.GetCultureInfo(LocalizationService.ChineseCultureName));

        foreach (var key in CriticalKeys) {
            Assert.True(english.ContainsKey(key), $"English resource '{key}' is missing.");
            Assert.True(chinese.ContainsKey(key), $"Chinese resource '{key}' is missing.");
        }
    }

    [Fact]
    public void Localization_service_switches_languages_notifies_indexer_and_formats_arguments() {
        var originalCurrentUiCulture = CultureInfo.CurrentUICulture;
        var originalDefaultThreadCurrentUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        var localizationService = new LocalizationService(
            LocalizationService.EnglishCultureName,
            preferencePath: null);
        var changedProperties = new List<string?>();
        localizationService.PropertyChanged += (_, eventArgs) =>
            changedProperties.Add(eventArgs.PropertyName);

        try {
            Assert.Equal("Settings", localizationService.Get("Settings_Title"));

            localizationService.SetCulture(LocalizationService.ChineseCultureName);

            Assert.Equal("设置", localizationService.Get("Settings_Title"));
            Assert.Equal(
                "已添加 3 个图像；另有 2 个无法读取。",
                localizationService.Format("Status_ImagesAddedWithFailures", 3, 2));
            Assert.Contains("Item[]", changedProperties);

            changedProperties.Clear();
            localizationService.SetCulture(LocalizationService.ChineseCultureName);
            Assert.Empty(changedProperties);

            changedProperties.Clear();
            localizationService.SetCulture(LocalizationService.EnglishCultureName);

            Assert.Equal("Settings", localizationService.Get("Settings_Title"));
            Assert.Equal(
                "Added 3 image(s); 2 could not be read.",
                localizationService.Format("Status_ImagesAddedWithFailures", 3, 2));
            Assert.Contains("Item[]", changedProperties);
        }
        finally {
            localizationService.SetCulture(originalCurrentUiCulture.Name);
            CultureInfo.DefaultThreadCurrentUICulture = originalDefaultThreadCurrentUiCulture;
            CultureInfo.CurrentUICulture = originalCurrentUiCulture;
        }
    }

    [Fact]
    public void Template_directory_mapping_uses_stable_template_ids() {
        Assert.Equal("minimal", GalleryView.GetTemplateDirectoryName("minimal"));
        Assert.Equal(
            "classic_camera",
            GalleryView.GetTemplateDirectoryName("classic-camera"));
        Assert.Null(GalleryView.GetTemplateDirectoryName(null));
        Assert.Null(GalleryView.GetTemplateDirectoryName("Minimal"));
        Assert.Null(GalleryView.GetTemplateDirectoryName("Classic Camera"));
        Assert.Null(GalleryView.GetTemplateDirectoryName("经典相机"));
    }

    private static IReadOnlyDictionary<string, string> ReadResourceSet(CultureInfo culture) {
        var resourceSet = ResourceManager.GetResourceSet(
            culture,
            createIfNotExists: true,
            tryParents: false);
        Assert.NotNull(resourceSet);

        var resources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in resourceSet!) {
            var key = Assert.IsType<string>(entry.Key);
            var value = Assert.IsType<string>(entry.Value);
            Assert.True(resources.TryAdd(key, value), $"Duplicate resource key '{key}'.");
        }

        return resources;
    }
}
