namespace Parergon.App.Services.Images;

/// <summary>
/// Indicates that an image could not be opened as a supported source image.
/// </summary>
public sealed class ImageLoadException : Exception
{
    public ImageLoadException(
        string sourcePath,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        SourcePath = sourcePath;
    }

    public string SourcePath
    {
        get;
    }
}
