using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LegacyApplicationDataMigrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Parergon.MigrationTests", Guid.NewGuid().ToString("N"));

    private ApplicationDataPaths Paths             => new(_directory);
    private CancellationToken    CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Default_paths_without_legacy_data_are_read_without_creating_directories()
    {
        var paths   = Paths;
        var options = new TemplateLibraryStoreOptions { DirectoryPath = paths.TemplateLibraryDirectory };

        Assert.EndsWith(Path.Combine("Parergon", "template-library"), options.DirectoryPath);
        _ = new LocalizationService(paths);
        Assert.Empty(
            await new TemplateLibraryRepository(new TemplateDocumentSerializer(), options).LoadAllAsync(
                CancellationToken));

        Assert.False(Directory.Exists(paths.RootDirectory));
        Assert.False(Directory.Exists(paths.LegacyRootDirectory));
    }

    [Fact]
    public void Valid_legacy_language_is_copied_once_and_the_original_is_retained()
    {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN\n");

        var localization = new LocalizationService(paths);

        Assert.Equal("zh-CN", localization.Culture.Name);
        Assert.Equal("zh-CN", File.ReadAllText(paths.LanguagePreferencePath));
        Assert.Equal("zh-CN\n", File.ReadAllText(paths.LegacyLanguagePreferencePath));
        Assert.True(File.Exists(paths.LanguageMigrationMarkerPath));

        File.Delete(paths.LanguagePreferencePath);
        Assert.Null(new LegacyApplicationDataMigration(paths).MigrateLanguagePreference());
        Assert.False(File.Exists(paths.LanguagePreferencePath));
    }

    [Fact]
    public void New_language_preference_has_priority_over_the_legacy_choice()
    {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN");
        WriteText(paths.LanguagePreferencePath, "en-US");

        Assert.Equal("en-US", new LocalizationService(paths).Culture.Name);
        Assert.Equal("en-US", File.ReadAllText(paths.LanguagePreferencePath));
        Assert.True(File.Exists(paths.LanguageMigrationMarkerPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-culture")]
    [InlineData("fr-FR")]
    public void Invalid_legacy_language_is_not_imported(string value)
    {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, value);

        Assert.Null(new LegacyApplicationDataMigration(paths).MigrateLanguagePreference());

        Assert.False(Directory.Exists(paths.RootDirectory));
        Assert.Equal(value, File.ReadAllText(paths.LegacyLanguagePreferencePath));
    }

    [Fact]
    public void Failed_language_write_remains_retryable_and_preserves_the_legacy_preference()
    {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN");
        Directory.CreateDirectory(paths.LanguagePreferencePath);

        Assert.Equal("zh-CN", new LocalizationService(paths).Culture.Name);
        Assert.False(File.Exists(paths.LanguageMigrationMarkerPath));
        Assert.Empty(Directory.GetFiles(paths.RootDirectory, "*.tmp"));

        Directory.Delete(paths.LanguagePreferencePath);
        Assert.Equal("zh-CN", new LocalizationService(paths).Culture.Name);
        Assert.Equal("zh-CN", File.ReadAllText(paths.LanguagePreferencePath));
        Assert.True(File.Exists(paths.LanguageMigrationMarkerPath));
        Assert.Equal("zh-CN", File.ReadAllText(paths.LegacyLanguagePreferencePath));
    }

    [Theory]
    [InlineData("Parergon")]
    [InlineData("WatermarkTools")]
    public async Task Retired_template_directories_are_never_scanned_or_migrated(string applicationDirectory)
    {
        var          paths            = Paths;
        var          retiredDirectory = Path.Combine(_directory, applicationDirectory, "user-templates");
        var          retiredPath      = Path.Combine(retiredDirectory, "11111111111111111111111111111111.json");
        const string retiredJson      = "{\"schemaVersion\":1,\"name\":\"Retired template\"}";
        WriteText(retiredPath, retiredJson);
        var original   = File.ReadAllBytes(retiredPath);
        var repository = CreateRepository();

        // An exclusive lease makes any accidental scan fail instead of silently accepting old data.
        using (var lease = new FileStream(retiredPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(await repository.LoadAllAsync(CancellationToken));
            Assert.Empty(await repository.LoadAllAsync(CancellationToken));
        }

        Assert.Equal(original, File.ReadAllBytes(retiredPath));
        Assert.Single(Directory.GetFiles(retiredDirectory));
        Assert.False(Directory.Exists(paths.TemplateLibraryDirectory));
        Assert.False(File.Exists(Path.Combine(paths.RootDirectory, ".legacy-templates-migrated-v1")));
        Assert.False(File.Exists(Path.Combine(paths.LegacyRootDirectory, ".legacy-templates-migrated-v1")));
    }

    [Fact]
    public async Task New_library_reads_current_entries_while_both_retired_directories_remain_untouched()
    {
        var paths      = Paths;
        var serializer = new TemplateDocumentSerializer();
        var document   = StudioTestFixtures.Document();
        WriteText(Path.Combine(paths.TemplateLibraryDirectory, document.TemplateId + ".json"),
            serializer.Serialize(document));
        var retiredPaths = new[] { paths.RootDirectory, paths.LegacyRootDirectory }
            .Select(directory => Path.Combine(directory, "user-templates", "11111111111111111111111111111111.json"))
            .ToArray();
        foreach (var retiredPath in retiredPaths)
        {
            WriteText(retiredPath, "{retired, invalid json}");
        }

        var originalBytes = retiredPaths.Select(File.ReadAllBytes).ToArray();
        var leases        = new List<FileStream>();
        try
        {
            foreach (var retiredPath in retiredPaths)
            {
                leases.Add(new FileStream(retiredPath, FileMode.Open, FileAccess.Read, FileShare.None));
            }

            var result = Assert.Single(await CreateRepository().LoadAllAsync(CancellationToken));
            Assert.True(result.IsSuccess);
            var loaded = result.Document!;
            Assert.Equal(document.TemplateId, loaded.TemplateId);
            Assert.Equal(document.Name, loaded.Name);
        }
        finally
        {
            foreach (var lease in leases)
            {
                lease.Dispose();
            }
        }

        for (var index = 0; index < retiredPaths.Length; index++)
        {
            Assert.Equal(originalBytes[index], File.ReadAllBytes(retiredPaths[index]));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(retiredPaths[index])!));
        }

        Assert.Single(Directory.GetFiles(paths.TemplateLibraryDirectory));
        Assert.False(File.Exists(Path.Combine(paths.RootDirectory, ".legacy-templates-migrated-v1")));
    }

    [Fact]
    public void Explicit_language_path_does_not_import_legacy_preferences()
    {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN");

        var localization = new LocalizationService("en-US", paths.LanguagePreferencePath);

        Assert.Equal("en-US", localization.Culture.Name);
        Assert.False(Directory.Exists(paths.RootDirectory));
    }

    private TemplateLibraryRepository CreateRepository() =>
        new(new TemplateDocumentSerializer(),
            new TemplateLibraryStoreOptions { DirectoryPath = Paths.TemplateLibraryDirectory });

    private static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose()
    {
        var target = Path.GetFullPath(_directory);
        var testRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.MigrationTests")) +
                       Path.DirectorySeparatorChar;
        if (!target.StartsWith(testRoot, StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParseExact(Path.GetFileName(target), "N", out _))
        {
            throw new InvalidOperationException("Refusing to remove a directory outside this test's isolated root.");
        }

        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }
    }
}
