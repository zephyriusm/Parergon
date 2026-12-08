using System.Text;
using Parergon.App.Services;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class AtomicFileWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "Parergon.AtomicFileWriterTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void WriteText_overwrite_move_writes_utf8_without_bom_and_cleans_temporary_files_on_failure()
    {
        var ct     = TestContext.Current.CancellationToken;
        var target = Path.Combine(_directory, "nested", "sample.txt");
        AtomicFileWriter.WriteText(target, "initial-中文", cancellationToken: ct);

        var bytes = File.ReadAllBytes(target);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        Assert.Equal("initial-中文", File.ReadAllText(target, Encoding.UTF8));

        AtomicFileWriter.WriteText(target, "updated", cancellationToken: ct);
        Assert.Equal("updated", File.ReadAllText(target, Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));

        Assert.Throws<IOException>(() =>
            AtomicFileWriter.WriteText(target, "boom",
                new AtomicFileWriteOptions
                {
                    ConflictMode = AtomicWriteConflictMode.Overwrite,
                    CommitMode   = AtomicWriteCommitMode.Move,
                    BeforeCommit = () => throw new IOException("BeforeCommit failed"),
                }, cancellationToken: ct));
        Assert.Equal("updated", File.ReadAllText(target, Encoding.UTF8));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(target)!, "*.tmp"));
    }

    [Fact]
    public void WriteText_overwrite_replace_existing_creates_then_replaces_without_backup_or_temp_files()
    {
        var ct     = TestContext.Current.CancellationToken;
        var target = Path.Combine(_directory, "replace.txt");
        AtomicFileWriter.WriteText(target, "first", AtomicFileWriteOptions.OverwriteReplace, cancellationToken: ct);
        Assert.Equal("first", File.ReadAllText(target));

        AtomicFileWriter.WriteText(target, "second", AtomicFileWriteOptions.OverwriteReplace, cancellationToken: ct);
        Assert.Equal("second", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void WriteBytes_create_new_throws_when_target_exists_and_preserves_existing_file()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_directory);
        var target = Path.Combine(_directory, "existing.json");
        File.WriteAllText(target, "original");

        var options = new AtomicFileWriteOptions
        {
            ConflictMode          = AtomicWriteConflictMode.CreateNew,
            CommitMode            = AtomicWriteCommitMode.Move,
            EnsureParentDirectory = false,
        };
        Assert.Throws<IOException>(() =>
            AtomicFileWriter.WriteBytes(target, Encoding.UTF8.GetBytes("replacement"), options, ct));
        Assert.Equal("original", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void WriteText_create_if_absent_keeps_existing_file_and_fails_when_target_is_directory()
    {
        var ct     = TestContext.Current.CancellationToken;
        var target = Path.Combine(_directory, "once.txt");
        AtomicFileWriter.WriteText(target, "first", AtomicFileWriteOptions.CreateIfAbsent, cancellationToken: ct);
        AtomicFileWriter.WriteText(target, "second", AtomicFileWriteOptions.CreateIfAbsent, cancellationToken: ct);
        Assert.Equal("first", File.ReadAllText(target));

        var directoryTarget = Path.Combine(_directory, "occupied-dir");
        Directory.CreateDirectory(directoryTarget);
        var error = Record.Exception(() =>
            AtomicFileWriter.WriteText(directoryTarget, "text", AtomicFileWriteOptions.CreateIfAbsent,
                cancellationToken: ct));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task WriteText_retry_on_transient_lock_succeeds_after_lock_release_and_throws_when_lock_persists()
    {
        var ct = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_directory);
        var target = Path.Combine(_directory, "settings.json");
        File.WriteAllText(target, "old");

        var retryOptions = new AtomicFileWriteOptions
        {
            ConflictMode         = AtomicWriteConflictMode.Overwrite,
            CommitMode           = AtomicWriteCommitMode.Move,
            RetryOnTransientLock = true,
            TempFilePrefix       = ".settings-",
        };

        var reader = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(60, ct);
            await reader.DisposeAsync();
        }, ct);

        AtomicFileWriter.WriteText(target, "new", retryOptions, cancellationToken: ct);
        await release;
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        if (OperatingSystem.IsWindows())
        {
            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = Record.Exception(() =>
                    AtomicFileWriter.WriteText(target, "blocked", retryOptions, cancellationToken: ct));
                Assert.True(error is IOException or UnauthorizedAccessException);
            }

            Assert.Equal("new", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
        }
    }

    [Fact]
    public async Task WriteBytesAsync_honors_flush_hook_and_cancellation_boundaries()
    {
        Directory.CreateDirectory(_directory);
        var       target             = Path.Combine(_directory, "async.dat");
        var       flushed            = false;
        using var cancelBeforeCommit = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AtomicFileWriter.WriteBytesAsync(
                target,
                Encoding.UTF8.GetBytes("cancelled"),
                new AtomicFileWriteOptions
                {
                    ConflictMode = AtomicWriteConflictMode.CreateNew,
                    BeforeFlush = _ =>
                    {
                        flushed = true;
                        cancelBeforeCommit.Cancel();
                    },
                },
                cancelBeforeCommit.Token));
        Assert.True(flushed);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        using var cancelAfterCommit = new CancellationTokenSource();
        await AtomicFileWriter.WriteBytesAsync(
            target,
            Encoding.UTF8.GetBytes("committed"),
            new AtomicFileWriteOptions
            {
                ConflictMode = AtomicWriteConflictMode.CreateNew,
                CustomCommit = (temp, dest, _) =>
                {
                    File.Move(temp, dest, overwrite: false);
                    cancelAfterCommit.Cancel();
                },
            },
            cancelAfterCommit.Token);
        Assert.Equal("committed", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void WriteWithTempFile_cleans_temporary_file_on_callback_error_and_commits_on_success()
    {
        var ct     = TestContext.Current.CancellationToken;
        var target = Path.Combine(_directory, "thumb.png");
        Assert.Throws<InvalidOperationException>(() =>
            AtomicFileWriter.WriteWithTempFile(
                target,
                temp =>
                {
                    File.WriteAllText(temp, "partial");
                    throw new InvalidOperationException("encode failed");
                },
                cancellationToken: ct));
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        AtomicFileWriter.WriteWithTempFile(target, temp => File.WriteAllText(temp, "png-bytes"),
            cancellationToken: ct);
        Assert.Equal("png-bytes", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }
}
