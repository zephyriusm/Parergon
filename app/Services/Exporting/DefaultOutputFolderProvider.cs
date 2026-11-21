namespace Parergon.App.Services.Exporting;

/// <summary>Resolves the platform-appropriate default directory for exported images without creating it on disk.</summary>
public static class DefaultOutputFolderProvider
{
    public const string DefaultFolderName = "Parergon";

    public static string GetDefaultFolder() =>
        ResolveDefaultFolder(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string ResolveDefaultFolder(string? picturesDirectory, string? userProfileDirectory = null)
    {
        var pictures = string.IsNullOrWhiteSpace(picturesDirectory)
            ? null
            : picturesDirectory.Trim();

        if (pictures is null && !string.IsNullOrWhiteSpace(userProfileDirectory))
        {
            pictures = Path.Combine(userProfileDirectory.Trim(), "Pictures");
        }

        if (string.IsNullOrWhiteSpace(pictures))
        {
            return string.Empty;
        }

        return Path.GetFullPath(Path.Combine(pictures, DefaultFolderName));
    }
}
