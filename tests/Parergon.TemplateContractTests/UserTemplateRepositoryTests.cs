using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Templates;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class UserTemplateRepositoryTests : IDisposable {
    private readonly string _directoryPath = Path.Combine(
        Path.GetTempPath(), "Parergon.RepositoryTests", Guid.NewGuid().ToString("N"));
    private readonly UserTemplateSerializer _serializer = new();

    [Fact]
    public async Task Configuring_and_reading_a_missing_store_does_not_create_it() {
        var repository = CreateRepository();

        Assert.False(Directory.Exists(_directoryPath));
        Assert.Empty(await repository.LoadAllAsync(cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => repository.LoadAsync(Guid.NewGuid().ToString("N"), cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task Create_and_load_preserve_the_complete_document() {
        var repository = CreateRepository();
        var document = CreateDocument();

        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var loaded = await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(_serializer.Serialize(document), _serializer.Serialize(loaded));
        Assert.Equal(DocumentPath(document.Id), Assert.Single(Directory.GetFiles(_directoryPath)));
        var result = Assert.Single(await repository.LoadAllAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(document.Id, result.Document!.Id);
    }

    [Fact]
    public async Task Creating_an_existing_id_never_overwrites_the_original() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var original = await File.ReadAllBytesAsync(DocumentPath(document.Id), cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<IOException>(
            () => repository.CreateAsync(document with { Name = "Duplicate" }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(original, await File.ReadAllBytesAsync(DocumentPath(document.Id), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Update_persists_a_new_configuration_and_preserves_creation_identity() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var updated = document with {
            Name = "Edited",
            UpdatedAt = document.UpdatedAt.AddMinutes(1),
            SavedOverrides = new RuntimeTemplateOverrides {
                SidebarWidth = new SidebarWidthRuntimeOverride { Percent = 4m },
            },
        };

        await repository.UpdateAsync(updated, expectedUpdatedAt: document.UpdatedAt, cancellationToken: TestContext.Current.CancellationToken);
        var loaded = await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Edited", loaded.Name);
        Assert.Equal(4m, loaded.SavedOverrides.SidebarWidth!.Percent);
        Assert.Equal(document.CreatedAt, loaded.CreatedAt);
        Assert.Equal(document.PresetRevision, loaded.PresetRevision);
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Update_does_not_create_a_missing_document() {
        var repository = CreateRepository();
        Directory.CreateDirectory(_directoryPath);

        await Assert.ThrowsAsync<FileNotFoundException>(() => repository.UpdateAsync(CreateDocument(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Update_rejects_a_changed_creation_time() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateAsync(document with {
            CreatedAt = document.CreatedAt.AddSeconds(-1),
            UpdatedAt = document.UpdatedAt.AddMinutes(1),
        }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(document.CreatedAt, (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).CreatedAt);
    }

    [Fact]
    public async Task Update_rejects_a_different_valid_baseline() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var changedBaseline = CreateDocument(
            document.Id,
            new BuiltInTemplateDefaults { BorderPercent = 3m }) with {
            CreatedAt = document.CreatedAt,
            UpdatedAt = document.UpdatedAt.AddMinutes(1),
        };
        Assert.NotEqual(document.PresetRevision, changedBaseline.PresetRevision);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateAsync(changedBaseline, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(document.PresetRevision, (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).PresetRevision);
    }

    [Fact]
    public async Task A_stale_expected_version_cannot_overwrite_a_newer_save() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var firstSave = document with { Name = "First save", UpdatedAt = document.UpdatedAt.AddMinutes(1) };
        await repository.UpdateAsync(firstSave, expectedUpdatedAt: document.UpdatedAt, cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateAsync(document with {
            Name = "Stale save",
            UpdatedAt = document.UpdatedAt.AddMinutes(2),
        }, expectedUpdatedAt: document.UpdatedAt, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("First save", (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Update_rejects_an_unchanged_version_timestamp() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.UpdateAsync(document with { Name = "Unversioned edit" }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(document.Name, (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Rename_changes_only_display_name_and_update_time_without_moving_the_file() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var newName = "Travel / 旅行 : 2026";

        var renamed = await repository.RenameAsync(document.Id, newName, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(newName, renamed.Name);
        Assert.Equal(document.Id, renamed.Id);
        Assert.True(renamed.UpdatedAt > document.UpdatedAt);
        Assert.Equal(_serializer.Serialize(document), _serializer.Serialize(renamed with {
            Name = document.Name,
            UpdatedAt = document.UpdatedAt,
        }));
        Assert.Equal(DocumentPath(document.Id), Assert.Single(Directory.GetFiles(_directoryPath)));
        Assert.Equal(newName, (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Delete_removes_only_the_selected_id() {
        var repository = CreateRepository();
        var first = CreateDocument();
        var second = CreateDocument();
        await repository.CreateAsync(first, cancellationToken: TestContext.Current.CancellationToken);
        await repository.CreateAsync(second, cancellationToken: TestContext.Current.CancellationToken);

        await repository.DeleteAsync(first.Id, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(File.Exists(DocumentPath(first.Id)));
        Assert.Equal(second.Id, (await repository.LoadAsync(second.Id, cancellationToken: TestContext.Current.CancellationToken)).Id);
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Damaged_empty_unsupported_and_mismatched_files_are_isolated_from_valid_templates() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), "{bad json", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), " ", cancellationToken: TestContext.Current.CancellationToken);
        var unsupported = JsonNode.Parse(_serializer.Serialize(CreateDocument()))!;
        unsupported["schemaVersion"] = 999;
        await File.WriteAllTextAsync(DocumentPath(unsupported["id"]!.GetValue<string>()), unsupported.ToJsonString(), cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), _serializer.Serialize(document), cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_directoryPath, "not-an-id.json"), "{}", cancellationToken: TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_directoryPath, ".interrupted.tmp"), "partial write", cancellationToken: TestContext.Current.CancellationToken);

        var results = await repository.LoadAllAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(6, results.Count);
        Assert.Equal(document.Id, Assert.Single(results, result => result.IsSuccess).Document!.Id);
        Assert.All(results.Where(result => !result.IsSuccess), result => {
            Assert.Null(result.Document);
            Assert.IsAssignableFrom<JsonException>(result.Error);
            Assert.False(string.IsNullOrWhiteSpace(result.Error!.Message));
        });
    }

    [Fact]
    public async Task A_locked_file_reports_an_io_error_without_hiding_other_templates() {
        var repository = CreateRepository();
        var lockedDocument = CreateDocument();
        var readableDocument = CreateDocument();
        await repository.CreateAsync(lockedDocument, cancellationToken: TestContext.Current.CancellationToken);
        await repository.CreateAsync(readableDocument, cancellationToken: TestContext.Current.CancellationToken);
        using var lockedFile = new FileStream(
            DocumentPath(lockedDocument.Id), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var results = await repository.LoadAllAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(readableDocument.Id, Assert.Single(results, result => result.IsSuccess).Document!.Id);
        Assert.IsAssignableFrom<IOException>(Assert.Single(results, result => !result.IsSuccess).Error);
    }

    [Fact]
    public async Task A_store_path_that_is_a_file_reports_an_error_instead_of_an_empty_store() {
        Directory.CreateDirectory(Path.GetDirectoryName(_directoryPath)!);
        await File.WriteAllTextAsync(_directoryPath, "This is a file.", cancellationToken: TestContext.Current.CancellationToken);
        var repository = CreateRepository();

        await Assert.ThrowsAnyAsync<IOException>(() => repository.LoadAllAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("..\\outside")]
    [InlineData("C:\\outside")]
    [InlineData("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("")]
    public async Task Invalid_ids_are_rejected_before_file_access(string id) {
        var repository = CreateRepository();
        var document = CreateDocument() with { Id = id };

        await Assert.ThrowsAsync<ArgumentException>(() => repository.LoadAsync(id, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateAsync(document, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.RenameAsync(id, "Name", cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.DeleteAsync(id, cancellationToken: TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task A_failed_atomic_replacement_retains_the_original_file_and_cleans_the_temporary_file() {
        var document = CreateDocument();
        await CreateRepository().CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var original = await File.ReadAllBytesAsync(DocumentPath(document.Id), cancellationToken: TestContext.Current.CancellationToken);
        var repository = CreateRepository((temporaryPath, targetPath, replace) => {
            Assert.True(replace);
            Assert.Equal(DocumentPath(document.Id), targetPath);
            Assert.True(File.Exists(temporaryPath));
            Assert.True(new FileInfo(temporaryPath).Length > 0);
            throw new IOException("Simulated replacement failure.");
        });

        await Assert.ThrowsAsync<IOException>(() => repository.UpdateAsync(document with {
            Name = "Failed save",
            UpdatedAt = document.UpdatedAt.AddMinutes(1),
        }, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(original, await File.ReadAllBytesAsync(DocumentPath(document.Id), cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task A_failed_creation_cleans_the_temporary_file_without_creating_a_document() {
        var repository = CreateRepository((_, _, _) => throw new IOException("Simulated create failure."));

        await Assert.ThrowsAsync<IOException>(() => repository.CreateAsync(CreateDocument(), cancellationToken: TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task An_already_canceled_create_does_not_create_the_store() {
        var repository = CreateRepository();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.CreateAsync(CreateDocument(), cancellation.Token));

        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task Cancellation_after_the_atomic_commit_is_reported_as_success() {
        using var cancellation = new CancellationTokenSource();
        var repository = CreateRepository((temporaryPath, targetPath, _) => {
            File.Move(temporaryPath, targetPath);
            cancellation.Cancel();
        });
        var document = CreateDocument();

        await repository.CreateAsync(document, cancellation.Token);

        Assert.True(cancellation.IsCancellationRequested);
        Assert.Equal(document.Id, (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).Id);
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Canceling_a_waiting_operation_does_not_write_its_document() {
        var commitReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseCommit = new ManualResetEventSlim();
        var repository = CreateRepository((temporaryPath, targetPath, _) => {
            commitReached.SetResult();
            if (!releaseCommit.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)) {
                throw new TimeoutException("The test did not release the blocked commit.");
            }

            File.Move(temporaryPath, targetPath);
        });
        var first = CreateDocument();
        var second = CreateDocument();
        var firstWrite = Task.Run(() => repository.CreateAsync(first, cancellationToken: TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        try {
            await commitReached.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken: TestContext.Current.CancellationToken);
            using var cancellation = new CancellationTokenSource();
            var waitingWrite = repository.CreateAsync(second, cancellation.Token);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitingWrite);
        }
        finally {
            releaseCommit.Set();
            await firstWrite;
        }

        Assert.False(File.Exists(DocumentPath(second.Id)));
        Assert.Equal(DocumentPath(first.Id), Assert.Single(Directory.GetFiles(_directoryPath)));
    }

    [Fact]
    public async Task Concurrent_creation_of_one_id_has_exactly_one_winner() {
        var repository = CreateRepository();
        var document = CreateDocument();
        var attempts = Enumerable.Range(0, 6).Select(async index => {
            try {
                await repository.CreateAsync(document with { Name = $"Candidate {index}" }, cancellationToken: TestContext.Current.CancellationToken);
                return true;
            }
            catch (IOException) {
                return false;
            }
        });

        var outcomes = await Task.WhenAll(attempts);

        Assert.Single(outcomes, success => success);
        Assert.StartsWith("Candidate ", (await repository.LoadAsync(document.Id, cancellationToken: TestContext.Current.CancellationToken)).Name);
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    [Fact]
    public async Task Concurrent_updates_with_one_expected_version_cannot_both_commit() {
        var repository = CreateRepository();
        var document = CreateDocument();
        await repository.CreateAsync(document, cancellationToken: TestContext.Current.CancellationToken);
        var attempts = Enumerable.Range(0, 2).Select(async index => {
            try {
                await repository.UpdateAsync(document with {
                    Name = $"Save {index}",
                    UpdatedAt = document.UpdatedAt.AddMinutes(index + 1),
                }, expectedUpdatedAt: document.UpdatedAt, cancellationToken: TestContext.Current.CancellationToken);
                return true;
            }
            catch (InvalidOperationException) {
                return false;
            }
        });

        var outcomes = await Task.WhenAll(attempts);

        Assert.Single(outcomes, success => success);
        Assert.Single(Directory.GetFiles(_directoryPath));
    }

    private UserTemplateRepository CreateRepository(Action<string, string, bool>? commitFile = null) {
        var options = new UserTemplateStoreOptions { DirectoryPath = _directoryPath };
        return commitFile is null
            ? new UserTemplateRepository(_serializer, options)
            : new UserTemplateRepository(_serializer, options, commitFile);
    }

    private UserTemplateDocument CreateDocument(string? id = null, BuiltInTemplateDefaults? defaults = null) {
        var loaded = new TemplateLoader(new TemplateJsonSerializer(), new WatermarkTemplateValidator())
            .LoadWithCapabilities(Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates", "classic_camera", "template.json"));
        var now = new DateTimeOffset(2026, 9, 17, 1, 2, 3, TimeSpan.Zero);
        return _serializer.Create(
            id ?? Guid.NewGuid().ToString("N"),
            "Custom",
            loaded.Template.Id,
            loaded.Template,
            loaded.Capabilities,
            defaults ?? BuiltInTemplateDefaults.Standard,
            new RuntimeTemplateOverrides(),
            now,
            now);
    }

    private string DocumentPath(string id) => Path.Combine(_directoryPath, $"{id}.json");

    public void Dispose() {
        // This path is a per-test GUID below our dedicated temporary directory;
        // neither the production application directory nor user files are used.
        if (Directory.Exists(_directoryPath)) {
            Directory.Delete(_directoryPath, recursive: true);
        }
        else if (File.Exists(_directoryPath)) {
            File.Delete(_directoryPath);
        }
    }
}
