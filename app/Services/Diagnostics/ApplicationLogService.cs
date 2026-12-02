using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Parergon.App.Models.Diagnostics;

namespace Parergon.App.Services.Diagnostics;

/// <summary>应用文件日志配置项。</summary>
public sealed record ApplicationLogOptions
{
    public const long DefaultMaxFileBytes    = 5L * 1024 * 1024;
    public const int  DefaultMaxRetainedFiles = 10;

    public string LogDirectory     { get; init; } = new ApplicationDataPaths().LogsDirectory;
    public long   MaxFileBytes     { get; init; } = DefaultMaxFileBytes;
    public int    MaxRetainedFiles { get; init; } = DefaultMaxRetainedFiles;
}

/// <summary>
/// 异步文件日志写入与轮转服务：常规日志经无锁队列后台落盘，Critical 致命故障同步强制刷盘。
/// </summary>
public sealed class ApplicationLogService : IDisposable
{
    private const int ChannelCapacity = 512;

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly IDiagnosticReporter        _reporter;
    private readonly ApplicationLogOptions      _options;
    private readonly object                     _streamSync = new();
    private readonly Channel<DiagnosticEntry>   _channel;
    private          Task?                      _writerTask;
    private          FileStream?                _activeStream;
    private          string?                    _activeFilePath;
    private          DateOnly                   _activeDate;
    private          bool                       _useProcessScopedName;
    private          bool                       _sessionStarted;
    private          bool                       _disposed;

    public ApplicationLogService(
        IDiagnosticReporter reporter,
        ApplicationLogOptions? options = null)
    {
        _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
        _options  = options ?? new ApplicationLogOptions();
        if (_options.MaxFileBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxFileBytes must be positive.");
        }

        if (_options.MaxRetainedFiles <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxRetainedFiles must be positive.");
        }

        _channel = Channel.CreateBounded<DiagnosticEntry>(new BoundedChannelOptions(ChannelCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode     = BoundedChannelFullMode.DropOldest,
        });
    }

    /// <summary>日志存储根目录绝对路径。</summary>
    public string LogDirectory => Path.GetFullPath(_options.LogDirectory);

    /// <summary>当前正在写入的日志文件路径（尚未启动文件会话时为 null）。</summary>
    public string? ActiveLogFilePath
    {
        get
        {
            lock (_streamSync)
            {
                return _activeFilePath;
            }
        }
    }

    public long MaxFileBytes     => _options.MaxFileBytes;
    public int  MaxRetainedFiles => _options.MaxRetainedFiles;

    /// <summary>最近一次底层文件写入异常类型（仅排障自检使用，不影响业务线程）。</summary>
    public string? LastWriteFailureType { get; private set; }

    /// <summary>
    /// 启动文件落盘会话：写入会话环境头、清理超额历史日志，并将启动早期已缓存的记录补写入盘。
    /// </summary>
    public void StartSession()
    {
        DiagnosticEntry[] buffered;
        lock (_streamSync)
        {
            if (_disposed || _sessionStarted)
            {
                return;
            }

            _sessionStarted = true;
            WriteSessionHeaderCore();
            PruneRetainedFilesCore();
            buffered = [.. _reporter.RecentEntries];
            _reporter.EntryReported += OnEntryReported;
            _writerTask = Task.Run(ProcessQueueAsync);
        }

        foreach (var entry in buffered)
        {
            EnqueueOrFlush(entry);
        }
    }

    /// <summary>排空后台等待队列并强制将缓冲区刷入物理磁盘。</summary>
    public void Flush()
    {
        lock (_streamSync)
        {
            if (!_sessionStarted)
            {
                return;
            }

            while (_channel.Reader.TryRead(out var pending))
            {
                WriteEntryCore(pending, flushToDisk: false);
            }

            try
            {
                _activeStream?.Flush(flushToDisk: true);
            }
            catch (Exception exception)
            {
                LastWriteFailureType = exception.GetType().Name;
            }
        }
    }

    private void OnEntryReported(DiagnosticEntry entry)
    {
        if (_disposed)
        {
            return;
        }

        EnqueueOrFlush(entry);
    }

    private void EnqueueOrFlush(DiagnosticEntry entry)
    {
        if (entry.Severity >= DiagnosticSeverity.Critical)
        {
            // 致命异常绕过异步等待，先排空既有队列再同步强制刷盘，确保崩溃退出前遗言落盘。
            lock (_streamSync)
            {
                while (_channel.Reader.TryRead(out var earlier))
                {
                    WriteEntryCore(earlier, flushToDisk: false);
                }

                WriteEntryCore(entry, flushToDisk: true);
            }

            return;
        }

        _channel.Writer.TryWrite(entry);
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            await foreach (var entry in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                lock (_streamSync)
                {
                    if (_disposed)
                    {
                        break;
                    }

                    WriteEntryCore(entry, flushToDisk: false);
                }
            }
        }
        catch (Exception exception)
        {
            LastWriteFailureType = exception.GetType().Name;
        }
    }

    private void WriteSessionHeaderCore()
    {
        try
        {
            var today  = DateOnly.FromDateTime(DateTime.Now);
            var header = DiagnosticLogFormatter.FormatSessionHeader(_reporter.MinimumLogSeverity);
            var bytes  = Utf8NoBom.GetBytes(header);
            EnsureStreamCore(today, bytes.Length);
            if (_activeStream is null)
            {
                return;
            }

            if (_activeStream.Length > 0)
            {
                var newline = Utf8NoBom.GetBytes(Environment.NewLine);
                _activeStream.Write(newline, 0, newline.Length);
            }

            _activeStream.Write(bytes, 0, bytes.Length);
            _activeStream.Flush();
        }
        catch (Exception exception)
        {
            LastWriteFailureType = exception.GetType().Name;
        }
    }

    private void WriteEntryCore(DiagnosticEntry entry, bool flushToDisk)
    {
        try
        {
            var localDate = DateOnly.FromDateTime(entry.Timestamp.ToLocalTime().DateTime);
            var formatted = DiagnosticLogFormatter.FormatEntry(entry);
            var bytes     = Utf8NoBom.GetBytes(formatted);
            EnsureStreamCore(localDate, bytes.Length);
            if (_activeStream is null)
            {
                return;
            }

            _activeStream.Write(bytes, 0, bytes.Length);
            _activeStream.Flush(flushToDisk);
            if (_rotatedDuringEnsure)
            {
                _rotatedDuringEnsure = false;
                PruneRetainedFilesCore();
            }
        }
        catch (Exception exception)
        {
            LastWriteFailureType = exception.GetType().Name;
        }
    }

    private bool _rotatedDuringEnsure;

    private void EnsureStreamCore(DateOnly date, int incomingBytes)
    {
        if (_activeStream is not null)
        {
            var dateChanged = date != _activeDate;
            var sizeExceeded = _activeStream.Length > 0 &&
                               _activeStream.Length + incomingBytes > _options.MaxFileBytes;
            if (!dateChanged && !sizeExceeded)
            {
                return;
            }

            CloseStreamCore();
            _rotatedDuringEnsure = true;
        }

        Directory.CreateDirectory(LogDirectory);
        var dateStamp = date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        if (!_useProcessScopedName)
        {
            if (TryOpenCandidateStream(dateStamp, processScoped: false, incomingBytes, out var stream, out var path))
            {
                _activeStream   = stream;
                _activeFilePath = path;
                _activeDate     = date;
                return;
            }

            _useProcessScopedName = true;
        }

        if (TryOpenCandidateStream(dateStamp, processScoped: true, incomingBytes, out var fallbackStream, out var fallbackPath))
        {
            _activeStream   = fallbackStream;
            _activeFilePath = fallbackPath;
            _activeDate     = date;
        }
    }

    private bool TryOpenCandidateStream(
        string dateStamp,
        bool processScoped,
        int incomingBytes,
        out FileStream? openedStream,
        out string? openedPath)
    {
        var basePrefix = processScoped
            ? $"parergon-{dateStamp}-p{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}"
            : $"parergon-{dateStamp}";

        for (var index = 0; index < 1000; index++)
        {
            var fileName = index == 0
                ? $"{basePrefix}.log"
                : $"{basePrefix}.{index.ToString("00", CultureInfo.InvariantCulture)}.log";
            var fullPath = Path.Combine(LogDirectory, fileName);

            try
            {
                if (File.Exists(fullPath))
                {
                    var info = new FileInfo(fullPath);
                    if (info.Length > 0 && info.Length + incomingBytes > _options.MaxFileBytes)
                    {
                        continue;
                    }
                }

                var stream = new FileStream(
                    fullPath,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.ReadWrite);
                openedStream = stream;
                openedPath   = fullPath;
                return true;
            }
            catch (IOException)
            {
                if (!processScoped && index == 0)
                {
                    // 默认主文件被另一进程占用，交由调用方切换至进程后缀文件。
                    break;
                }
            }
            catch (UnauthorizedAccessException)
            {
                break;
            }
        }

        openedStream = null;
        openedPath   = null;
        return false;
    }

    private void PruneRetainedFilesCore()
    {
        try
        {
            if (!Directory.Exists(LogDirectory))
            {
                return;
            }

            var files = new DirectoryInfo(LogDirectory)
                .GetFiles("parergon-*.log", SearchOption.TopDirectoryOnly)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ThenByDescending(file => file.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            for (var i = _options.MaxRetainedFiles; i < files.Length; i++)
            {
                if (string.Equals(files[i].FullName, _activeFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    files[i].Delete();
                }
                catch
                {
                    // 被外部查看器锁定的旧文件留待下次启动清理。
                }
            }
        }
        catch (Exception exception)
        {
            LastWriteFailureType = exception.GetType().Name;
        }
    }

    private void CloseStreamCore()
    {
        try
        {
            _activeStream?.Flush();
            _activeStream?.Dispose();
        }
        catch (Exception exception)
        {
            LastWriteFailureType = exception.GetType().Name;
        }
        finally
        {
            _activeStream = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _reporter.EntryReported -= OnEntryReported;
        _channel.Writer.TryComplete();

        try
        {
            _writerTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // 关闭阶段超时不阻塞退出，下方在锁内兜底排空剩余项。
        }

        lock (_streamSync)
        {
            if (_disposed)
            {
                return;
            }

            while (_channel.Reader.TryRead(out var remaining))
            {
                WriteEntryCore(remaining, flushToDisk: false);
            }

            _disposed = true;
            CloseStreamCore();
        }
    }
}
