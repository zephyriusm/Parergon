using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Templates.Documents;

public interface ITemplateLibraryRepository
{
    Task<IReadOnlyList<TemplateLibraryLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default);
    Task<TemplateLibraryDocument> LoadAsync(string templateId, CancellationToken cancellationToken = default);

    Task<TemplateLibraryDocument> CreateAsync(TemplateEntryMetadata metadata, TemplateSnapshot snapshot,
        CancellationToken cancellationToken = default);

    Task<TemplateLibraryDocument> SaveAsync(string templateId, long expectedEntryVersion,
        TemplateEntryMetadata metadata, TemplateSnapshot snapshot, CancellationToken cancellationToken = default);

    Task<TemplateLibraryDocument> RenameAsync(string templateId, long expectedEntryVersion, string name,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string templateId, long expectedEntryVersion, CancellationToken cancellationToken = default);
}

public sealed record TemplateLibraryLoadResult(string Path, TemplateLibraryDocument? Document, Exception? Error)
{
    public bool IsSuccess => Document is not null && Error is null;
}

public sealed class TemplateLibraryConflictException : InvalidOperationException
{
    public TemplateLibraryConflictException(string templateId, long expectedEntryVersion,
        TemplateLibraryDocument? latest)
        : base($"Template '{templateId}' changed since entry version {expectedEntryVersion}. Reload before saving.")
    {
        TemplateId           = templateId;
        ExpectedEntryVersion = expectedEntryVersion;
        Latest               = latest;
    }

    public string TemplateId
    {
        get;
    }

    public long ExpectedEntryVersion
    {
        get;
    }

    public TemplateLibraryDocument? Latest
    {
        get;
    }
}

public sealed record TemplateLibraryStoreOptions
{
    public required string DirectoryPath
    {
        get;
        init;
    }
}
