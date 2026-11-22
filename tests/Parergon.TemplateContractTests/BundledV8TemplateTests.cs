using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.Services.Templates.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class BundledV8TemplateTests : IDisposable
{
    private readonly string _parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Parergon.BundledV8Tests"));
    private readonly string _root;
    private readonly TemplateDocumentSerializer _serializer = new();

    public BundledV8TemplateTests() => _root = Path.Combine(_parent, Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Formal_template_loads_as_a_deterministic_detached_v8_revision_without_creating_the_user_store()
    {
        var catalog = CreateCatalog();
        var first   = await catalog.LoadAsync("builtin.classic-camera-v8", TestContext.Current.CancellationToken);
        var second  = await catalog.LoadAsync(first.TemplateId, TestContext.Current.CancellationToken);
        Assert.Equal(TemplateSourceKind.BuiltIn, first.Source);
        Assert.Equal(9, first.CurrentRevision.Snapshot.Definition.FormatVersion);
        Assert.Equal(1, first.CurrentRevision.ContentRevision);
        Assert.Equal("v8.classic-camera", first.ThumbnailId);
        Assert.Equal(_serializer.Serialize(first), _serializer.Serialize(second));
        Assert.NotSame(first.CurrentRevision.Snapshot.Definition, second.CurrentRevision.Snapshot.Definition);
        Assert.Empty(new TemplateDocumentValidator().Validate(first));
        Assert.False(Directory.Exists(UserDirectory));
        var draft = StudioDraft.FromLibrary(first);
        Assert.Null(draft.SaveTarget);
        Assert.False(draft.HasUnsavedChanges);
        Assert.Equal(first.TemplateId, draft.Source.TemplateId);
    }

    [Fact]
    public async Task Builtin_is_read_only_and_save_as_publishes_an_independent_user_revision()
    {
        var catalog  = CreateCatalog();
        var builtin  = await catalog.LoadAsync("builtin.classic-camera-v8", TestContext.Current.CancellationToken);
        var metadata = TemplateEntryMetadata.FromDocument(builtin);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.SaveAsync(builtin.TemplateId,
            builtin.EntryVersion,
            metadata, builtin.CurrentRevision.Snapshot, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.RenameAsync(builtin.TemplateId,
            builtin.EntryVersion,
            "Renamed", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.DeleteAsync(builtin.TemplateId,
            builtin.EntryVersion,
            TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(UserDirectory));

        var draft   = StudioDraft.FromLibrary(builtin);
        var service = new StudioSaveService(catalog);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAsync(draft, TestContext.Current.CancellationToken));
        var written = await service.SaveAsAsync(draft, "My classic design", TestContext.Current.CancellationToken);
        Assert.Equal(TemplateSourceKind.User, written.Document.Source);
        Assert.NotEqual(builtin.TemplateId, written.Document.TemplateId);
        Assert.Equal(1, written.Document.CurrentRevision.ContentRevision);
        Assert.Equal(builtin.TemplateId, written.Document.Origin!.TemplateId);
        Assert.Equal(written.Document.TemplateId, draft.SaveTarget!.TemplateId);
        Assert.False(draft.HasUnsavedChanges);
        Assert.Equal(builtin.CurrentRevision.Snapshot.ContentHash,
            written.Document.CurrentRevision.Snapshot.ContentHash);
        var reread = await catalog.LoadAsync(builtin.TemplateId, TestContext.Current.CancellationToken);
        Assert.Equal(_serializer.Serialize(builtin), _serializer.Serialize(reread));
        Assert.Equal(8,
            (await catalog.LoadAllAsync(TestContext.Current.CancellationToken)).Count(result => result.IsSuccess));
    }

    [Fact]
    public async Task A_user_file_cannot_impersonate_or_shadow_a_bundled_identity()
    {
        var catalog = CreateCatalog();
        var builtin = await catalog.LoadAsync("builtin.classic-camera-v8", TestContext.Current.CancellationToken);
        Directory.CreateDirectory(UserDirectory);
        var forged = builtin with { Name = "An attempted shadow" };
        await File.WriteAllTextAsync(Path.Combine(UserDirectory, builtin.TemplateId + ".json"),
            _serializer.Serialize(forged), TestContext.Current.CancellationToken);
        var entries = await catalog.LoadAllAsync(TestContext.Current.CancellationToken);
        Assert.Single(entries, result => result.IsSuccess && result.Document!.TemplateId == builtin.TemplateId);
        Assert.Single(entries, result => result.Error is JsonException);
        Assert.Equal(builtin.Name,
            (await catalog.LoadAsync(builtin.TemplateId, TestContext.Current.CancellationToken)).Name);
    }

    [Fact]
    public async Task Duplicate_bundle_ids_fail_without_selecting_one_by_directory_order()
    {
        var directory = Path.Combine(_root, "duplicates");
        CopyFormalTemplate(Path.Combine(directory, "one"));
        CopyFormalTemplate(Path.Combine(directory, "two"));
        var catalog = CreateCatalog(directory);
        var entries = await catalog.LoadAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, result => Assert.IsType<JsonException>(result.Error));
        await Assert.ThrowsAsync<JsonException>(() =>
            catalog.LoadAsync("builtin.classic-camera-v8", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Invalid_entry_metadata_is_isolated_and_disabling_bundles_does_not_scan_the_directory()
    {
        var directory = Path.Combine(_root, "mixed");
        CopyFormalTemplate(Path.Combine(directory, "valid"));
        var invalidDirectory = Path.Combine(directory, "invalid");
        CopyFormalTemplate(invalidDirectory);
        var path  = Path.Combine(invalidDirectory, "template.json");
        var entry = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(path,
            entry.Replace("\"name\":", "\"name\": \"duplicate\", \"name\":", StringComparison.Ordinal),
            TestContext.Current.CancellationToken);
        var entries = await CreateCatalog(directory).LoadAllAsync(TestContext.Current.CancellationToken);
        Assert.Single(entries, result => result.IsSuccess);
        Assert.Single(entries, result => result.Error is JsonException);
        var disabled =
            new BundledTemplateLibraryRepository(CreateUserStore(), _serializer, new BundledTemplateLibraryOptions());
        Assert.Empty(await disabled.LoadAllAsync(TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(UserDirectory));
    }

    private        string UserDirectory    => Path.Combine(_root, "user");
    private static string BundledDirectory => Path.Combine(AppContext.BaseDirectory, "templates");

    private TemplateLibraryRepository CreateUserStore() =>
        new(_serializer, new TemplateLibraryStoreOptions { DirectoryPath = UserDirectory });

    private BundledTemplateLibraryRepository CreateCatalog(string? directory = null) => new(CreateUserStore(),
        _serializer,
        new BundledTemplateLibraryOptions { DirectoryPath = directory ?? BundledDirectory });

    private static void CopyFormalTemplate(string destination)
    {
        Directory.CreateDirectory(destination);
        File.Copy(Path.Combine(BundledDirectory, "classic_camera", "template.json"),
            Path.Combine(destination, "template.json"));
    }

    public void Dispose()
    {
        var resolved = Path.GetFullPath(_root);
        if (resolved.StartsWith(_parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(resolved))
        {
            Directory.Delete(resolved, recursive: true);
        }
    }
}
