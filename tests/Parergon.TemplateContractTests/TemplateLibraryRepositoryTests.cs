using System.Text.Json;
using System.Text.Json.Nodes;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class TemplateLibraryRepositoryTests : IDisposable
{
    private readonly string _directoryPath = Path.Combine(Path.GetTempPath(), "Parergon.LibraryRepositoryTests",
        Guid.NewGuid().ToString("N"));

    private readonly TemplateDocumentSerializer _serializer = new();

    [Fact]
    public async Task Reading_a_missing_store_never_creates_it()
    {
        var repository = Repository();
        Assert.Empty(await repository.LoadAllAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            repository.LoadAsync(Guid.NewGuid().ToString("N"), TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task Create_and_structure_update_round_trip_with_owned_versions()
    {
        var repository = Repository();
        var created    = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        Assert.Equal(1, created.EntryVersion);
        Assert.Equal(1, created.CurrentRevision.ContentRevision);
        Assert.Equal(TemplateSourceKind.User, created.Source);
        Assert.Equal(created.TemplateId, Guid.ParseExact(created.TemplateId, "N").ToString("N"));
        var original   = created.CurrentRevision.Snapshot;
        var definition = original.Definition;
        var bar        = definition.InfoBars[0];
        var root       = (ContainerNode)bar.Root;
        var updatedSnapshot = _serializer.CreateSnapshot(definition with
        {
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = root.Children.Add(new ChildSlot
                        {
                            Node = new TextNode
                            {
                                NodeId = "added-node",
                                Content = new DesignTextContent
                                {
                                    Segments = [new LiteralSegment { Value = "Added" }]
                                }
                            },
                        })
                    }
                }
            ],
        });
        var updated = await repository.SaveAsync(created.TemplateId, created.EntryVersion,
            TemplateEntryMetadata.FromDocument(created), updatedSnapshot, TestContext.Current.CancellationToken);
        var loaded = await repository.LoadAsync(created.TemplateId, TestContext.Current.CancellationToken);
        Assert.Equal(2, loaded.EntryVersion);
        Assert.Equal(2, loaded.CurrentRevision.ContentRevision);
        Assert.Equal(created.CreatedAt, loaded.CreatedAt);
        Assert.True(loaded.UpdatedAt > created.UpdatedAt);
        Assert.Equal(_serializer.Serialize(updated), _serializer.Serialize(loaded));
        Assert.Equal(2, ((ContainerNode)loaded.CurrentRevision.Snapshot.Definition.InfoBars[0].Root).Children.Length);
    }

    [Fact]
    public async Task Noop_does_not_write_or_advance_counters_and_rename_changes_only_entry_revision()
    {
        var created = await Repository().CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var commits = 0;
        var repository = Repository((temporary, path, replace) =>
        {
            commits++;
            Commit(temporary, path, replace);
        });
        var unchanged = await repository.SaveAsync(created.TemplateId, 1, TemplateEntryMetadata.FromDocument(created),
            created.CurrentRevision.Snapshot, TestContext.Current.CancellationToken);
        Assert.Equal(0, commits);
        Assert.Equal(_serializer.Serialize(created), _serializer.Serialize(unchanged));
        var renamed =
            await repository.RenameAsync(created.TemplateId, 1, "Renamed", TestContext.Current.CancellationToken);
        Assert.Equal(1, commits);
        Assert.Equal(2, renamed.EntryVersion);
        Assert.Equal(1, renamed.CurrentRevision.ContentRevision);
        Assert.Equal(created.CurrentRevision.Snapshot.ContentHash, renamed.CurrentRevision.Snapshot.ContentHash);
    }

    [Fact]
    public async Task Independent_repository_instances_cannot_both_commit_one_expected_version()
    {
        var created = await Repository().CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);

        async Task<bool> Save(TemplateLibraryRepository repository, string name)
        {
            try
            {
                await repository.SaveAsync(created.TemplateId, 1, Metadata() with { Name = name },
                    created.CurrentRevision.Snapshot, TestContext.Current.CancellationToken);
                return true;
            }
            catch (TemplateLibraryConflictException exception)
            {
                Assert.Equal(2, exception.Latest!.EntryVersion);
                return false;
            }
        }

        var results = await Task.WhenAll(Save(Repository(), "One"), Save(Repository(), "Two"));
        Assert.Single(results, result => result);
        Assert.Single(results, result => !result);
    }

    [Fact]
    public async Task Stale_noop_and_delete_report_the_latest_document_without_overwriting_it()
    {
        var repository = Repository();
        var created    = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var renamed =
            await repository.RenameAsync(created.TemplateId, 1, "New name", TestContext.Current.CancellationToken);
        var conflict = await Assert.ThrowsAsync<TemplateLibraryConflictException>(() =>
            repository.SaveAsync(created.TemplateId, 1,
                TemplateEntryMetadata.FromDocument(renamed), renamed.CurrentRevision.Snapshot,
                TestContext.Current.CancellationToken));
        Assert.Equal(2, conflict.Latest!.EntryVersion);
        await Assert.ThrowsAsync<TemplateLibraryConflictException>(() =>
            repository.DeleteAsync(created.TemplateId, 1, TestContext.Current.CancellationToken));
        Assert.Equal("New name",
            (await repository.LoadAsync(created.TemplateId, TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Missing_targets_report_a_conflict_with_no_latest_document()
    {
        var repository = Repository();
        var id         = Guid.NewGuid().ToString("N");
        var conflict = await Assert.ThrowsAsync<TemplateLibraryConflictException>(() => repository.SaveAsync(id, 1,
            Metadata(), Snapshot(), TestContext.Current.CancellationToken));
        Assert.Null(conflict.Latest);
        Assert.False(Directory.Exists(_directoryPath));
        var created = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        await repository.DeleteAsync(created.TemplateId, 1, TestContext.Current.CancellationToken);
        conflict = await Assert.ThrowsAsync<TemplateLibraryConflictException>(() =>
            repository.RenameAsync(created.TemplateId, 1,
                "Name", TestContext.Current.CancellationToken));
        Assert.Null(conflict.Latest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Flush_and_commit_failures_keep_the_original_bytes_and_clean_temporary_files(bool failFlush)
    {
        var created = await Repository().CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var bytes = await File.ReadAllBytesAsync(DocumentPath(created.TemplateId),
            TestContext.Current.CancellationToken);
        var failing = failFlush
            ? Repository(Commit, _ => throw new IOException("Flush failed"))
            : Repository((_, _, _) => throw new IOException("Commit failed"));
        await Assert.ThrowsAsync<IOException>(() => failing.SaveAsync(created.TemplateId, 1,
            Metadata() with { Name = "Rejected" },
            created.CurrentRevision.Snapshot, TestContext.Current.CancellationToken));
        Assert.Equal(bytes,
            await File.ReadAllBytesAsync(DocumentPath(created.TemplateId), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_directoryPath, "*.tmp"));
        Assert.Equal(1,
            (await Repository().LoadAsync(created.TemplateId, TestContext.Current.CancellationToken)).EntryVersion);
    }

    [Fact]
    public async Task Creation_failure_does_not_publish_a_partial_document()
    {
        await Assert.ThrowsAsync<IOException>(() => Repository((_, _, _) => throw new IOException("Commit failed"))
            .CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_directoryPath, "*.json"));
        Assert.Empty(Directory.GetFiles(_directoryPath, "*.tmp"));
    }

    [Fact]
    public async Task Cancellation_before_commit_keeps_old_data_and_after_commit_reports_success()
    {
        var created = await Repository().CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var bytes = await File.ReadAllBytesAsync(DocumentPath(created.TemplateId),
            TestContext.Current.CancellationToken);
        using var before = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Repository(Commit, _ => before.Cancel())
            .SaveAsync(
                created.TemplateId, 1, Metadata() with { Name = "Before" }, created.CurrentRevision.Snapshot,
                before.Token));
        Assert.Equal(bytes,
            await File.ReadAllBytesAsync(DocumentPath(created.TemplateId), TestContext.Current.CancellationToken));
        using var after = new CancellationTokenSource();
        var committed = await Repository((temporary, path, replace) =>
        {
            Commit(temporary, path, replace);
            after.Cancel();
        }).SaveAsync(
            created.TemplateId, 1, Metadata() with { Name = "After" }, created.CurrentRevision.Snapshot, after.Token);
        Assert.Equal(2, committed.EntryVersion);
        Assert.Equal("After",
            (await Repository().LoadAsync(created.TemplateId, TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Waiting_for_another_process_lease_is_cancelable_and_the_lock_file_is_retained()
    {
        var created  = await Repository().CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var lockPath = Path.Combine(_directoryPath, TemplateLibraryRepository.LockFileName);
        using (var lease = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                Repository().RenameAsync(created.TemplateId, 1, "Waiting", cancellation.Token));
            Assert.Equal("Camera",
                (await Repository().LoadAsync(created.TemplateId, TestContext.Current.CancellationToken)).Name);
        }

        Assert.True(File.Exists(lockPath));
    }

    [Fact]
    public async Task Deleting_an_entry_preserves_other_entries_resources_and_captured_snapshots()
    {
        var repository = Repository();
        var created    = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var other = await repository.CreateAsync(Metadata() with { Name = "Other" }, Snapshot(),
            TestContext.Current.CancellationToken);
        var resourcePath = Path.Combine(_directoryPath, "personal.svg");
        await File.WriteAllTextAsync(resourcePath, "resource", TestContext.Current.CancellationToken);
        await repository.DeleteAsync(created.TemplateId, 1, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(DocumentPath(created.TemplateId)));
        Assert.Equal("Other",
            (await repository.LoadAsync(other.TemplateId, TestContext.Current.CancellationToken)).Name);
        Assert.Equal("resource", await File.ReadAllTextAsync(resourcePath, TestContext.Current.CancellationToken));
        Assert.Equal(created.CurrentRevision.Snapshot.ContentHash,
            _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(created.CurrentRevision.Snapshot))
                .ContentHash);
    }

    [Fact]
    public async Task A_store_path_that_is_a_file_is_not_reported_as_an_empty_library_or_a_missing_target()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_directoryPath)!);
        await File.WriteAllTextAsync(_directoryPath, "not a store", TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<IOException>(() => Repository().LoadAllAsync(TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<IOException>(() =>
            Repository().RenameAsync(Guid.NewGuid().ToString("N"), 1, "Rename", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Invalid_candidates_are_rejected_before_store_creation()
    {
        var snapshot = Snapshot();
        await Assert.ThrowsAsync<JsonException>(() =>
            Repository().CreateAsync(Metadata() with { Name = "" }, snapshot, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<JsonException>(() => Repository().CreateAsync(Metadata(),
            snapshot with { ContentHash = new string('0', 64) }, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(_directoryPath));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Repository().CreateAsync(Metadata(), snapshot, cancellation.Token));
        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task Damaged_mismatched_legacy_and_invalid_utf8_entries_are_isolated()
    {
        var repository = Repository();
        var created    = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), "{}",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), _serializer.Serialize(created),
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")), "{\"schemaVersion\":1}",
            TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(DocumentPath(Guid.NewGuid().ToString("N")),
            "{\"schemaVersion\":2,\"templateId\":\"deadbeef\"}", TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(DocumentPath(Guid.NewGuid().ToString("N")), [0xff, 0xfe, 0x00, 0xd8],
            TestContext.Current.CancellationToken);
        var results = await repository.LoadAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(6, results.Count);
        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => !result.IsSuccess),
            result => Assert.IsAssignableFrom<JsonException>(result.Error));
    }

    [Fact]
    public async Task Saved_user_template_file_uses_compact_format_and_accepts_direct_edits()
    {
        var repository     = Repository();
        var baseDefinition = Snapshot().Definition;
        var bar            = baseDefinition.InfoBars[0];
        var root           = (ContainerNode)bar.Root;
        var snapshot = _serializer.CreateSnapshot(baseDefinition with
        {
            InfoBars =
            [
                bar with
                {
                    Root = root with
                    {
                        Children = root.Children.Add(new ChildSlot
                        {
                            Node = new LogoNode
                            {
                                NodeId = "auto-logo", Source = new AutoLogoSource(), Size = null
                            },
                        }),
                    },
                }
            ],
        });

        var created  = await repository.CreateAsync(Metadata(), snapshot, TestContext.Current.CancellationToken);
        var path     = DocumentPath(created.TemplateId);
        var diskText = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"schemaVersion\"", diskText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"currentRevision\"", diskText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"contentHash\"", diskText, StringComparison.Ordinal);
        Assert.DoesNotContain("\"node\":", diskText, StringComparison.Ordinal);

        var diskNode = JsonNode.Parse(diskText)!.AsObject();
        Assert.False(diskNode.ContainsKey("source"));
        Assert.False(diskNode.ContainsKey("entryVersion"));
        Assert.False(diskNode.ContainsKey("contentRevision"));
        var logoJson = diskNode["frame"]!["bottom"]!["root"]!["children"]!.AsArray()
            .Single(node => node!["id"]!.GetValue<string>() == "auto-logo")!.AsObject();
        Assert.False(logoJson.ContainsKey("size"));

        diskNode["textStyle"]!["fontSize"] = 32;
        await File.WriteAllTextAsync(path, diskNode.ToJsonString(), TestContext.Current.CancellationToken);

        var reloaded = await repository.LoadAsync(created.TemplateId, TestContext.Current.CancellationToken);
        Assert.Equal(32, reloaded.CurrentRevision.Snapshot.Definition.RootTextStyle.FontSize!.Value!.Value);
        Assert.NotEqual(created.CurrentRevision.Snapshot.ContentHash, reloaded.CurrentRevision.Snapshot.ContentHash);

        var savedAfterHandEdit = await repository.SaveAsync(reloaded.TemplateId, reloaded.EntryVersion,
            Metadata() with { Name = "Hand edited" }, reloaded.CurrentRevision.Snapshot,
            TestContext.Current.CancellationToken);
        Assert.Equal(2, savedAfterHandEdit.EntryVersion);
        Assert.Equal("Hand edited", savedAfterHandEdit.Name);
    }

    [Fact]
    public async Task Built_in_entries_load_but_all_write_commands_are_rejected()
    {
        var repository = Repository();
        var created    = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);
        var builtin = created with
        {
            TemplateId = "builtin_sample",
            Source = TemplateSourceKind.BuiltIn,
            CurrentRevision = created.CurrentRevision with { TemplateId = "builtin_sample" },
        };
        await File.WriteAllTextAsync(DocumentPath(builtin.TemplateId), _serializer.Serialize(builtin),
            TestContext.Current.CancellationToken);
        Assert.Equal(TemplateSourceKind.BuiltIn,
            (await repository.LoadAsync(builtin.TemplateId, TestContext.Current.CancellationToken)).Source);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.SaveAsync(builtin.TemplateId, 1, Metadata(), Snapshot(), TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.RenameAsync(builtin.TemplateId, 1, "Denied", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.DeleteAsync(builtin.TemplateId, 1, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("C:\\outside")]
    [InlineData("..")]
    [InlineData("id\n")]
    [InlineData("CON")]
    [InlineData("nul.any")]
    [InlineData("PRN")]
    [InlineData("AUX.json")]
    [InlineData("COM1")]
    [InlineData("LPT9.old")]
    public async Task Paths_cannot_be_used_as_template_identities(string id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Repository().LoadAsync(id, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(_directoryPath));
    }

    [Fact]
    public async Task Container_blurred_photo_background_failure_stays_isolated_to_single_entry_on_LoadAll()
    {
        var repository = Repository();
        var valid      = await repository.CreateAsync(Metadata(), Snapshot(), TestContext.Current.CancellationToken);

        var badId     = Guid.NewGuid().ToString("N");
        var validJson = File.ReadAllText(DocumentPath(valid.TemplateId));
        var badJson = validJson
            .Replace(valid.TemplateId, badId, StringComparison.Ordinal)
            .Replace("\"camera-root\",", "\"camera-root\", \"background\": \"blurredPhoto\",",
                StringComparison.Ordinal);
        Assert.Contains("\"blurredPhoto\"", badJson, StringComparison.Ordinal);
        await File.WriteAllTextAsync(DocumentPath(badId), badJson, TestContext.Current.CancellationToken);

        var results = await repository.LoadAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, results.Count);
        var loadedValid = Assert.Single(results, item => item.IsSuccess);
        Assert.Equal(valid.TemplateId, loadedValid.Document!.TemplateId);
        var failed = Assert.Single(results, item => !item.IsSuccess);
        Assert.IsType<JsonException>(failed.Error);
        Assert.Contains("Only a solid background is supported on a container", failed.Error!.Message);
    }

    private TemplateLibraryRepository Repository(Action<string, string, bool>? commit = null,
        Action<FileStream>? flush = null) =>
        new(_serializer, new TemplateLibraryStoreOptions { DirectoryPath = _directoryPath }, commit ?? Commit, flush);

    private static void Commit(string temporary, string path, bool replace)
    {
        if (replace)
        {
            File.Replace(temporary, path, null);
        }
        else
        {
            File.Move(temporary, path);
        }
    }

    private string DocumentPath(string id) => Path.Combine(_directoryPath, id + ".json");
    private static TemplateEntryMetadata Metadata() => new() { Name = "Camera", PreviewSample = "default" };

    private TemplateSnapshot Snapshot()
    {
        using var json =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures",
                "template_v8_minimal.json")));
        return _serializer.CreateSnapshot(
            _serializer.DeserializeStoredDefinition(json.RootElement.GetProperty("definition").GetRawText()));
    }

    public void Dispose()
    {
        var fullPath = Path.GetFullPath(_directoryPath);
        var testRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.LibraryRepositoryTests")) +
                       Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(testRoot,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refusing to clean a directory outside this test's temporary root.");
        }

        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
        else if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }
}
