using System.Text;
using System.Text.Json;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>
/// 共享模板文件的严格 UTF-8 读取、符号链接检查与内置模板目录枚举辅助。
/// </summary>
internal static class TemplateFileIo
{
    public const string BundledIdentityPrefix   = "builtin.";
    public const string BundledTemplateFileName = "template.json";

    public static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public static bool IsBundledIdentity(string? identity) =>
        !string.IsNullOrWhiteSpace(identity) && identity.StartsWith(BundledIdentityPrefix, StringComparison.Ordinal);

    public static string[] EnumerateBundledDirectoryPaths(string rootDirectory)
    {
        var directories = Directory.GetDirectories(rootDirectory);
        Array.Sort(directories, StringComparer.Ordinal);
        return directories;
    }

    public static string GetBundledTemplateFilePath(string directory) =>
        Path.Combine(directory, BundledTemplateFileName);

    public static string ReadStrictUtf8(string path, string invalidUtf8Message)
    {
        try
        {
            return File.ReadAllText(path, StrictUtf8);
        }
        catch (DecoderFallbackException exception)
        {
            throw new JsonException(invalidUtf8Message, exception);
        }
    }

    public static async Task<string> ReadStrictUtf8Async(string path, string invalidUtf8Message,
        CancellationToken cancellationToken, bool shareDelete = false)
    {
        byte[] bytes;
        if (shareDelete)
        {
            await using var stream = new FileStream(path, new FileStreamOptions
            {
                Mode    = FileMode.Open,
                Access  = FileAccess.Read,
                Share   = FileShare.Read | FileShare.Delete,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
            });
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            try
            {
                return StrictUtf8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
            }
            catch (DecoderFallbackException exception)
            {
                throw new JsonException(invalidUtf8Message, exception);
            }
        }

        bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new JsonException(invalidUtf8Message, exception);
        }
    }
}
