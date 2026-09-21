using Watermark.App.Models.Templates;

namespace Watermark.App.Services.Templates;

/// <summary>
/// Stores independent user templates without modifying their built-in presets.
/// </summary>
public interface IUserTemplateRepository {
    Task<IReadOnlyList<UserTemplateLoadResult>> LoadAllAsync(CancellationToken cancellationToken = default);

    Task<UserTemplateDocument> LoadAsync(string id, CancellationToken cancellationToken = default);

    Task CreateAsync(UserTemplateDocument document, CancellationToken cancellationToken = default);

    Task UpdateAsync(
        UserTemplateDocument document,
        CancellationToken cancellationToken = default,
        DateTimeOffset? expectedUpdatedAt = null);

    Task<UserTemplateDocument> RenameAsync(
        string id,
        string name,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}
