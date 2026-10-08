using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class LegacyApplicationDataMigrationTests : IDisposable {
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "Parergon.MigrationTests", Guid.NewGuid().ToString("N"));
    private readonly UserTemplateSerializer _serializer = new();

    private ApplicationDataPaths Paths => new(_directory);
    private CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Default_paths_without_legacy_data_are_read_without_creating_directories() {
        var paths = Paths;
        var options = new UserTemplateStoreOptions(paths);

        Assert.EndsWith(Path.Combine("Parergon", "user-templates"), options.DirectoryPath);
        _ = new LocalizationService(paths);
        Assert.Empty(await new UserTemplateRepository(_serializer, options).LoadAllAsync(CancellationToken));

        Assert.False(Directory.Exists(paths.RootDirectory));
        Assert.False(Directory.Exists(paths.LegacyRootDirectory));
    }

    [Fact]
    public void Valid_legacy_language_is_copied_once_and_the_original_is_retained() {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN\n");

        var localization = new LocalizationService(paths);

        Assert.Equal("zh-CN", localization.Culture.Name);
        Assert.Equal("zh-CN", File.ReadAllText(paths.LanguagePreferencePath));
        Assert.Equal("zh-CN\n", File.ReadAllText(paths.LegacyLanguagePreferencePath));
        Assert.True(File.Exists(paths.LanguageMigrationMarkerPath));
        Assert.False(File.Exists(paths.TemplatesMigrationMarkerPath));

        File.Delete(paths.LanguagePreferencePath);
        Assert.Null(new LegacyApplicationDataMigration(paths).MigrateLanguagePreference());
        Assert.False(File.Exists(paths.LanguagePreferencePath));
    }

    [Fact]
    public void New_language_preference_has_priority_over_the_legacy_choice() {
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
    public void Invalid_legacy_language_is_not_imported(string value) {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, value);

        Assert.Null(new LegacyApplicationDataMigration(paths).MigrateLanguagePreference());

        Assert.False(Directory.Exists(paths.RootDirectory));
        Assert.Equal(value, File.ReadAllText(paths.LegacyLanguagePreferencePath));
    }

    [Fact]
    public void Failed_language_write_remains_retryable_and_preserves_the_legacy_preference() {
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

    [Fact]
    public async Task Templates_are_validated_and_copied_without_replacing_new_documents() {
        var paths = Paths;
        var preserved = CreateDocument("11111111111111111111111111111111", "Old name");
        var imported = CreateDocument("22222222222222222222222222222222", "Imported");
        WriteDocument(paths.LegacyUserTemplatesDirectory, preserved);
        WriteDocument(paths.LegacyUserTemplatesDirectory, imported);
        WriteDocument(paths.UserTemplatesDirectory, preserved with { Name = "New name" });
        WriteText(Path.Combine(paths.LegacyUserTemplatesDirectory, "not-an-id.json"), _serializer.Serialize(imported));
        WriteText(Path.Combine(paths.LegacyUserTemplatesDirectory, "33333333333333333333333333333333.json"), "{bad json");
        WriteText(Path.Combine(paths.LegacyUserTemplatesDirectory, "44444444444444444444444444444444.json"), _serializer.Serialize(imported));

        var results = await CreateRepository().LoadAllAsync(CancellationToken);

        Assert.Equal(2, results.Count);
        Assert.All(results, result => Assert.True(result.IsSuccess));
        Assert.Equal("New name", results.Single(result => result.Document!.Id == preserved.Id).Document!.Name);
        Assert.Equal(_serializer.Serialize(imported), _serializer.Serialize(results.Single(
            result => result.Document!.Id == imported.Id).Document!));
        Assert.Equal(5, Directory.GetFiles(paths.LegacyUserTemplatesDirectory, "*.json").Length);
        Assert.Equal(2, Directory.GetFiles(paths.UserTemplatesDirectory, "*.json").Length);
        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
        Assert.False(File.Exists(paths.LanguageMigrationMarkerPath));
    }

    [Fact]
    public async Task A_deleted_migrated_template_is_not_imported_again_after_restart() {
        var paths = Paths;
        var document = CreateDocument();
        WriteDocument(paths.LegacyUserTemplatesDirectory, document);
        var repository = CreateRepository();

        await repository.DeleteAsync(document.Id, CancellationToken);

        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
        Assert.True(File.Exists(DocumentPath(paths.LegacyUserTemplatesDirectory, document.Id)));
        Assert.Empty(await CreateRepository().LoadAllAsync(CancellationToken));
        Assert.False(File.Exists(DocumentPath(paths.UserTemplatesDirectory, document.Id)));
    }

    [Fact]
    public async Task An_interrupted_template_import_keeps_committed_files_and_retries_missing_files() {
        var paths = Paths;
        var first = CreateDocument("11111111111111111111111111111111");
        var second = CreateDocument("22222222222222222222222222222222");
        WriteDocument(paths.LegacyUserTemplatesDirectory, first);
        WriteDocument(paths.LegacyUserTemplatesDirectory, second);
        var failed = new UserTemplateRepository(_serializer, new UserTemplateStoreOptions(paths),
            (temporaryPath, destination, _) => {
                if (Path.GetFileNameWithoutExtension(destination) == second.Id) {
                    throw new IOException("Simulated commit failure.");
                }
                File.Move(temporaryPath, destination);
            });

        var failedResults = await failed.LoadAllAsync(CancellationToken);

        Assert.Single(failedResults, result => result.Error is IOException);
        Assert.Equal(first.Id, Assert.Single(failedResults, result => result.IsSuccess).Document!.Id);

        Assert.False(File.Exists(paths.TemplatesMigrationMarkerPath));
        Assert.Equal(_serializer.Serialize(first), File.ReadAllText(DocumentPath(paths.UserTemplatesDirectory, first.Id)));
        Assert.False(File.Exists(DocumentPath(paths.UserTemplatesDirectory, second.Id)));
        Assert.Empty(Directory.GetFiles(paths.UserTemplatesDirectory, "*.tmp"));
        Assert.Equal(2, Directory.GetFiles(paths.LegacyUserTemplatesDirectory, "*.json").Length);

        Assert.Equal(2, (await CreateRepository().LoadAllAsync(CancellationToken)).Count);
        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
    }

    [Fact]
    public async Task A_locked_legacy_file_reports_an_error_without_hiding_current_templates() {
        var paths = Paths;
        var current = CreateDocument("11111111111111111111111111111111", "Current");
        var legacy = CreateDocument("22222222222222222222222222222222", "Legacy");
        WriteDocument(paths.UserTemplatesDirectory, current);
        WriteDocument(paths.LegacyUserTemplatesDirectory, legacy);
        var repository = CreateRepository();

        using (var lockedFile = new FileStream(DocumentPath(paths.LegacyUserTemplatesDirectory, legacy.Id),
            FileMode.Open, FileAccess.Read, FileShare.None)) {
            var results = await repository.LoadAllAsync(CancellationToken);

            Assert.Equal(2, results.Count);
            var failure = Assert.Single(results, result => result.Error is IOException);
            Assert.Equal(paths.LegacyUserTemplatesDirectory, failure.FilePath);
            Assert.Equal(current.Id, Assert.Single(results, result => result.IsSuccess).Document!.Id);
            Assert.Equal("Current", (await repository.LoadAsync(current.Id, CancellationToken)).Name);
            await Assert.ThrowsAsync<IOException>(() => repository.DeleteAsync(current.Id, CancellationToken));
            Assert.True(File.Exists(DocumentPath(paths.UserTemplatesDirectory, current.Id)));
            Assert.False(File.Exists(paths.TemplatesMigrationMarkerPath));
            Assert.False(File.Exists(DocumentPath(paths.UserTemplatesDirectory, legacy.Id)));
        }

        var retried = await repository.LoadAllAsync(CancellationToken);
        Assert.Equal(2, retried.Count);
        Assert.All(retried, result => Assert.True(result.IsSuccess));
        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
    }

    [Fact]
    public async Task A_locked_legacy_file_still_reports_migration_failure_when_the_new_store_is_missing() {
        var paths = Paths;
        var legacy = CreateDocument();
        WriteDocument(paths.LegacyUserTemplatesDirectory, legacy);

        using (var lockedFile = new FileStream(DocumentPath(paths.LegacyUserTemplatesDirectory, legacy.Id),
            FileMode.Open, FileAccess.Read, FileShare.None)) {
            var failure = Assert.Single(await CreateRepository().LoadAllAsync(CancellationToken));

            Assert.IsType<IOException>(failure.Error);
            Assert.Null(failure.Document);
            Assert.False(Directory.Exists(paths.RootDirectory));
        }

        Assert.True(Assert.Single(await CreateRepository().LoadAllAsync(CancellationToken)).IsSuccess);
        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
    }

    [Fact]
    public async Task Cancellation_after_a_template_commit_does_not_mark_the_import_complete() {
        var paths = Paths;
        var document = CreateDocument();
        WriteDocument(paths.LegacyUserTemplatesDirectory, document);
        using var cancellation = new CancellationTokenSource();
        var cancelled = new UserTemplateRepository(_serializer, new UserTemplateStoreOptions(paths),
            (temporaryPath, destination, _) => {
                File.Move(temporaryPath, destination);
                cancellation.Cancel();
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.LoadAllAsync(cancellation.Token));

        Assert.False(File.Exists(paths.TemplatesMigrationMarkerPath));
        Assert.Equal(_serializer.Serialize(document), File.ReadAllText(DocumentPath(paths.UserTemplatesDirectory, document.Id)));
        Assert.Single(await CreateRepository().LoadAllAsync(CancellationToken));
        Assert.True(File.Exists(paths.TemplatesMigrationMarkerPath));
    }

    [Fact]
    public async Task Invalid_legacy_templates_do_not_create_a_new_store() {
        var paths = Paths;
        WriteText(Path.Combine(paths.LegacyUserTemplatesDirectory, "11111111111111111111111111111111.json"), "{bad json");

        Assert.Empty(await CreateRepository().LoadAllAsync(CancellationToken));

        Assert.False(Directory.Exists(paths.RootDirectory));
    }

    [Fact]
    public async Task Explicit_template_directory_disables_legacy_import_even_when_it_matches_the_default() {
        var paths = Paths;
        WriteDocument(paths.LegacyUserTemplatesDirectory, CreateDocument());
        var options = new UserTemplateStoreOptions(paths) { DirectoryPath = paths.UserTemplatesDirectory };
        var repository = new UserTemplateRepository(_serializer, options);

        Assert.Empty(await repository.LoadAllAsync(CancellationToken));

        Assert.False(Directory.Exists(paths.RootDirectory));
        Assert.Null(options.MigrationPaths);
    }

    [Fact]
    public void Explicit_language_path_does_not_import_legacy_preferences() {
        var paths = Paths;
        WriteText(paths.LegacyLanguagePreferencePath, "zh-CN");

        var localization = new LocalizationService("en-US", paths.LanguagePreferencePath);

        Assert.Equal("en-US", localization.Culture.Name);
        Assert.False(Directory.Exists(paths.RootDirectory));
    }

    private UserTemplateRepository CreateRepository() =>
        new(_serializer, new UserTemplateStoreOptions(Paths));

    private UserTemplateDocument CreateDocument(string? id = null, string name = "Custom") {
        var loaded = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "templates", "classic_camera", "template.json"));
        var now = new DateTimeOffset(2026, 9, 17, 1, 2, 3, TimeSpan.Zero);
        return _serializer.Create(id ?? Guid.NewGuid().ToString("N"), name,
            loaded.Template.Id, loaded.Template, loaded.Capabilities,
            BuiltInTemplateDefaults.Standard, new RuntimeTemplateOverrides(), now, now);
    }

    private void WriteDocument(string directory, UserTemplateDocument document) =>
        WriteText(DocumentPath(directory, document.Id), _serializer.Serialize(document));

    private static string DocumentPath(string directory, string id) => Path.Combine(directory, $"{id}.json");

    private static void WriteText(string path, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public void Dispose() {
        // Only this test's fresh GUID directory is ever removed.
        if (Directory.Exists(_directory)) {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
