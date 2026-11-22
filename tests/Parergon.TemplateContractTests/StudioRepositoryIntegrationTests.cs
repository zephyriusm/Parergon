using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class StudioRepositoryIntegrationTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "Parergon.StudioRepositoryTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Structural_edits_save_reload_and_advance_the_exact_draft_baseline()
    {
        var repository = Repository();
        var original   = await CreateAsync(repository);
        var draft      = StudioDraft.FromLibrary(original);
        AddNode(draft);

        var result   = await new StudioSaveService(repository).SaveAsync(draft, TestContext.Current.CancellationToken);
        var reloaded = await Repository().LoadAsync(original.TemplateId, TestContext.Current.CancellationToken);

        Assert.True(result.BaselineAccepted);
        Assert.Equal(2, reloaded.EntryVersion);
        Assert.Equal(2, reloaded.CurrentRevision.ContentRevision);
        Assert.Equal(2, ((ContainerNode)reloaded.CurrentRevision.Snapshot.Definition.InfoBars[0].Root).Children.Length);
        Assert.Equal(reloaded.CurrentRevision.Snapshot.ContentHash, draft.Baseline!.Snapshot.ContentHash);
        Assert.Equal(2, draft.SaveTarget!.ExpectedEntryVersion);
        Assert.False(draft.HasUnsavedChanges);
        Assert.Single(((ContainerNode)original.CurrentRevision.Snapshot.Definition.InfoBars[0].Root).Children);
    }

    [Fact]
    public async Task Failed_atomic_commit_preserves_old_bytes_and_the_unsaved_draft()
    {
        var original = await CreateAsync(Repository());
        var path     = Path.Combine(_directory, original.TemplateId + ".json");
        var bytes    = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var draft    = StudioDraft.FromLibrary(original);
        AddNode(draft);
        var baseline = draft.Baseline;
        var target   = draft.SaveTarget;
        var failing = new TemplateLibraryRepository(new TemplateDocumentSerializer(),
            new TemplateLibraryStoreOptions { DirectoryPath = _directory },
            (_, _, _) => throw new IOException("Injected atomic commit failure."));

        await Assert.ThrowsAsync<IOException>(() =>
            new StudioSaveService(failing).SaveAsync(draft, TestContext.Current.CancellationToken));

        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(2, ((ContainerNode)draft.WorkingDefinition.InfoBars[0].Root).Children.Length);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task Save_as_rebinds_a_new_head_and_leaves_the_original_library_entry_unchanged()
    {
        var repository = Repository();
        var original   = await CreateAsync(repository);
        var draft      = StudioDraft.FromLibrary(original);
        AddNode(draft);

        var result =
            await new StudioSaveService(repository).SaveAsAsync(draft, "Independent",
                TestContext.Current.CancellationToken);
        var source = await repository.LoadAsync(original.TemplateId, TestContext.Current.CancellationToken);

        Assert.NotEqual(original.TemplateId, result.Document.TemplateId);
        Assert.Equal(1, result.Document.EntryVersion);
        Assert.Equal(1, result.Document.CurrentRevision.ContentRevision);
        Assert.Equal(result.Document.TemplateId, draft.SaveTarget!.TemplateId);
        Assert.Equal("Independent", draft.Metadata.Name);
        Assert.False(draft.HasUnsavedChanges);
        Assert.Equal(original.CurrentRevision.Snapshot.ContentHash, source.CurrentRevision.Snapshot.ContentHash);
        Assert.Equal(original.TemplateId, result.Document.Origin!.TemplateId);
        Assert.Equal(original.ThumbnailId, result.Document.ThumbnailId);
        Assert.Equal(2, (await repository.LoadAllAsync(TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task Save_copy_writes_a_new_entry_without_accepting_the_source_session_baseline()
    {
        var repository = Repository();
        var original   = await CreateAsync(repository);
        var draft      = StudioDraft.FromLibrary(original);
        AddNode(draft);
        var baseline = draft.Baseline;
        var target   = draft.SaveTarget;
        var metadata = draft.Metadata;

        var result =
            await new StudioSaveService(repository).SaveCopyAsync(draft, "Copy", TestContext.Current.CancellationToken);

        Assert.False(result.BaselineAccepted);
        Assert.NotEqual(original.TemplateId, result.Document.TemplateId);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(target, draft.SaveTarget);
        Assert.Equal(metadata, draft.Metadata);
        Assert.True(draft.HasUnsavedChanges);
        Assert.Equal(2, (await repository.LoadAllAsync(TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task External_rename_conflicts_without_changing_disk_or_accepting_a_new_baseline()
    {
        var repository = Repository();
        var original   = await CreateAsync(repository);
        var draft      = StudioDraft.FromLibrary(original);
        AddNode(draft);
        var baseline = draft.Baseline;
        var external = await Repository()
            .RenameAsync(original.TemplateId, 1, "External", TestContext.Current.CancellationToken);

        var conflict = await Assert.ThrowsAsync<TemplateLibraryConflictException>(() =>
            new StudioSaveService(repository).SaveAsync(draft, TestContext.Current.CancellationToken));

        Assert.Equal(external.EntryVersion, conflict.Latest!.EntryVersion);
        Assert.Equal("External",
            (await repository.LoadAsync(original.TemplateId, TestContext.Current.CancellationToken)).Name);
        Assert.Same(baseline, draft.Baseline);
        Assert.Equal(1, draft.SaveTarget!.ExpectedEntryVersion);
        Assert.True(draft.HasUnsavedChanges);
    }

    private TemplateLibraryRepository Repository() => new(new TemplateDocumentSerializer(),
        new TemplateLibraryStoreOptions { DirectoryPath = _directory });

    private static void AddNode(StudioDraft draft)
    {
        var bar  = draft.WorkingDefinition.InfoBars[0];
        var root = (ContainerNode)bar.Root;
        draft.UpdateContent(draft.WorkingDefinition with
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
                                NodeId = "studio-added",
                                Content = new DesignTextContent
                                {
                                    Segments = [new LiteralSegment { Value = "New structure" }]
                                }
                            },
                        })
                    }
                }
            ],
        });
    }

    private static async Task<TemplateLibraryDocument> CreateAsync(TemplateLibraryRepository repository)
    {
        var serializer = new TemplateDocumentSerializer();
        using var example =
            JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures",
                "template_v8_minimal.json")));
        var snapshot = serializer.CreateSnapshot(
            serializer.DeserializeStoredDefinition(example.RootElement.GetProperty("definition").GetRawText()));
        return await repository.CreateAsync(
            new TemplateEntryMetadata { Name = "Original", ThumbnailId = "preview.classic" },
            snapshot, TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.StudioRepositoryTests")) +
                     Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(_directory);
        if (!target.StartsWith(parent,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The test directory escaped its temporary root.");
        }

        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }
    }
}
