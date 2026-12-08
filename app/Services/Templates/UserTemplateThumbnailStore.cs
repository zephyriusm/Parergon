using Avalonia.Media.Imaging;
using Parergon.App.Services;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.Services.Templates;

/// <summary>
/// Thumbnails of the user's own templates, rendered on the Studio sample photo each time a template is saved.
/// They live beside the library entries; a missing file simply falls back to the registered preview.
/// </summary>
public sealed class UserTemplateThumbnailStore
{
    public UserTemplateThumbnailStore(TemplateLibraryStoreOptions options) : this(Path.Combine(options.DirectoryPath,
        "thumbnails"))
    {
    }

    public UserTemplateThumbnailStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        DirectoryPath = Path.GetFullPath(directoryPath);
    }

    public string DirectoryPath
    {
        get;
    }

    /// <summary>Raised after a template's thumbnail is written or removed, with its template ID.</summary>
    public event Action<string>? Changed;

    public string PathFor(string templateId)
    {
        if (!Guid.TryParseExact(templateId, "N", out _))
        {
            throw new ArgumentException("User template thumbnails are keyed by template ID.", nameof(templateId));
        }

        return Path.Combine(DirectoryPath, templateId + ".png");
    }

    public Bitmap? TryLoad(string templateId)
    {
        try
        {
            var path = PathFor(templateId);
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            return new Bitmap(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or InvalidOperationException)
        {
            return null;
        }
    }

    public void Save(string templateId, Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var path = PathFor(templateId);
        AtomicFileWriter.WriteWithTempFile(
            path,
            temporary => bitmap.Save(temporary, PngBitmapEncoderOptions.Default),
            new AtomicFileWriteOptions
            {
                ConflictMode          = AtomicWriteConflictMode.Overwrite,
                CommitMode            = AtomicWriteCommitMode.Move,
                EnsureParentDirectory = true,
                FlushToDisk           = false,
            });
        Changed?.Invoke(templateId);
    }

    public void Copy(string fromTemplateId, string toTemplateId)
    {
        var source = PathFor(fromTemplateId);
        if (!File.Exists(source))
        {
            return;
        }

        Directory.CreateDirectory(DirectoryPath);
        File.Copy(source, PathFor(toTemplateId), overwrite: true);
        Changed?.Invoke(toTemplateId);
    }

    public void Delete(string templateId)
    {
        try
        {
            var path = PathFor(templateId);
            if (!File.Exists(path))
            {
                return;
            }

            File.Delete(path);
            Changed?.Invoke(templateId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
