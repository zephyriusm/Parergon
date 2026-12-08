using System.Diagnostics;
using System.Text;

namespace Parergon.App.Services;

/// <summary>目标文件已存在时的冲突处理策略。</summary>
internal enum AtomicWriteConflictMode
{
    Overwrite,
    CreateNew,
    CreateIfAbsent,
}

/// <summary>临时文件落盘后替换目标路径的提交方式。</summary>
internal enum AtomicWriteCommitMode
{
    Move,
    ReplaceExisting,
}

/// <summary>描述一次原子写入在目录准备、刷盘、并发冲突与锁退避上的显式语义。</summary>
internal sealed record AtomicFileWriteOptions
{
    public static AtomicFileWriteOptions OverwriteReplace
    {
        get;
    } = new() { ConflictMode = AtomicWriteConflictMode.Overwrite, CommitMode = AtomicWriteCommitMode.ReplaceExisting, };

    public static AtomicFileWriteOptions CreateIfAbsent
    {
        get;
    } = new() { ConflictMode = AtomicWriteConflictMode.CreateIfAbsent, CommitMode = AtomicWriteCommitMode.Move, };

    public AtomicWriteConflictMode ConflictMode
    {
        get;
        init;
    } = AtomicWriteConflictMode.Overwrite;

    public AtomicWriteCommitMode CommitMode
    {
        get;
        init;
    } = AtomicWriteCommitMode.Move;

    public bool EnsureParentDirectory
    {
        get;
        init;
    } = true;

    public bool FlushToDisk
    {
        get;
        init;
    } = true;

    public bool RetryOnTransientLock
    {
        get;
        init;
    }

    public string TempFilePrefix
    {
        get;
        init;
    } = ".";

    public Action? BeforeCommit
    {
        get;
        init;
    }

    public Action<FileStream>? BeforeFlush
    {
        get;
        init;
    }

    public Action<string, string, bool>? CustomCommit
    {
        get;
        init;
    }
}

/// <summary>统一的临时文件原子写入与替换工具，按显式选项保留各业务场景的并发与刷盘语义。</summary>
internal static class AtomicFileWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false);

    // Windows 上杀毒软件或搜索索引器可能在读取备份后短暂占用目标文件，短暂退避重试可避免偶发替换失败。
    private static readonly TimeSpan[] ReplaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(20),
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
    ];

    public static void WriteText(
        string path,
        string text,
        AtomicFileWriteOptions? options = null,
        Encoding? encoding = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = (encoding ?? Utf8NoBom).GetBytes(text);
        WriteBytes(path, bytes, options, cancellationToken);
    }

    public static void WriteBytes(
        string path,
        ReadOnlySpan<byte> bytes,
        AtomicFileWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var resolved = options ?? new AtomicFileWriteOptions();
        if (!TryPrepareTarget(path, resolved, cancellationToken, out var fullPath, out var temporaryPath))
        {
            return;
        }

        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                cancellationToken.ThrowIfCancellationRequested();
                resolved.BeforeFlush?.Invoke(stream);
                if (resolved.FlushToDisk)
                {
                    stream.Flush(flushToDisk: true);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            resolved.BeforeCommit?.Invoke();
            Commit(temporaryPath, fullPath, resolved);
        }
        finally
        {
            CleanupTemporary(temporaryPath);
        }
    }

    public static void WriteWithTempFile(
        string path,
        Action<string> writeTempFile,
        AtomicFileWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writeTempFile);
        var resolved = options ?? new AtomicFileWriteOptions();
        if (!TryPrepareTarget(path, resolved, cancellationToken, out var fullPath, out var temporaryPath))
        {
            return;
        }

        try
        {
            writeTempFile(temporaryPath);
            cancellationToken.ThrowIfCancellationRequested();
            resolved.BeforeCommit?.Invoke();
            Commit(temporaryPath, fullPath, resolved);
        }
        finally
        {
            CleanupTemporary(temporaryPath);
        }
    }

    public static async Task WriteBytesAsync(
        string path,
        ReadOnlyMemory<byte> bytes,
        AtomicFileWriteOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var resolved = options ?? new AtomicFileWriteOptions();
        if (!TryPrepareTarget(path, resolved, cancellationToken, out var fullPath, out var temporaryPath))
        {
            return;
        }

        try
        {
            await using (var stream = new FileStream(temporaryPath, new FileStreamOptions
                         {
                             Mode    = FileMode.CreateNew,
                             Access  = FileAccess.Write,
                             Share   = FileShare.None,
                             Options = FileOptions.Asynchronous,
                         }))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                resolved.BeforeFlush?.Invoke(stream);
                if (resolved.FlushToDisk)
                {
                    stream.Flush(flushToDisk: true);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            resolved.BeforeCommit?.Invoke();
            Commit(temporaryPath, fullPath, resolved);
            // 提交完成后不再检查取消令牌，避免把已落盘的写入误报为取消。
        }
        finally
        {
            CleanupTemporary(temporaryPath);
        }
    }

    internal static void MoveWithRetry(string sourcePath, string destinationPath, bool overwrite = true)
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite);
                return;
            }
            catch (Exception exception) when (attempt < ReplaceRetryDelays.Length
                                              && exception is UnauthorizedAccessException or IOException
                                              && exception is not (FileNotFoundException or DirectoryNotFoundException
                                                  or PathTooLongException))
            {
                Thread.Sleep(ReplaceRetryDelays[attempt]);
            }
        }
    }

    private static bool TryPrepareTarget(
        string path,
        AtomicFileWriteOptions options,
        CancellationToken cancellationToken,
        out string fullPath,
        out string temporaryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        fullPath = Path.GetFullPath(path);
        if (options.ConflictMode == AtomicWriteConflictMode.CreateIfAbsent && File.Exists(fullPath))
        {
            temporaryPath = string.Empty;
            return false;
        }

        var directory = Path.GetDirectoryName(fullPath)
                        ?? throw new InvalidOperationException("Target file path has no parent directory.");
        if (options.EnsureParentDirectory)
        {
            Directory.CreateDirectory(directory);
        }

        temporaryPath = Path.Combine(directory, $"{options.TempFilePrefix}{Guid.NewGuid():N}.tmp");
        return true;
    }

    private static void Commit(string temporaryPath, string fullPath, AtomicFileWriteOptions options)
    {
        if (options.CustomCommit is not null)
        {
            options.CustomCommit(temporaryPath, fullPath, options.ConflictMode == AtomicWriteConflictMode.Overwrite);
            return;
        }

        switch (options.ConflictMode)
        {
            case AtomicWriteConflictMode.CreateNew:
                File.Move(temporaryPath, fullPath, overwrite: false);
                break;

            case AtomicWriteConflictMode.CreateIfAbsent:
                try
                {
                    File.Move(temporaryPath, fullPath, overwrite: false);
                }
                catch (IOException) when (File.Exists(fullPath))
                {
                    // 并发创建已完成时保留既有文件。
                }

                break;

            case AtomicWriteConflictMode.Overwrite:
                if (options.CommitMode == AtomicWriteCommitMode.ReplaceExisting && File.Exists(fullPath))
                {
                    File.Replace(temporaryPath, fullPath, destinationBackupFileName: null);
                }
                else if (options.RetryOnTransientLock)
                {
                    MoveWithRetry(temporaryPath, fullPath, overwrite: true);
                }
                else
                {
                    File.Move(temporaryPath, fullPath, overwrite: true);
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(options), options.ConflictMode, null);
        }
    }

    private static void CleanupTemporary(string temporaryPath)
    {
        if (string.IsNullOrEmpty(temporaryPath))
        {
            return;
        }

        try
        {
            File.Delete(temporaryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Atomic write temporary file could not be removed: {exception.Message}");
        }
    }
}
