namespace Parergon.Updates;

/// <summary>
/// 应用更新协调器：串联版本检查、下载校验与安装执行计划，并维护线程安全的状态快照。
/// </summary>
public sealed class UpdateManager : IDisposable
{
    private readonly UpdateOptions       _options;
    private readonly GitHubReleaseClient _releaseClient;
    private readonly PackageDownloader   _downloader;
    private readonly SemaphoreSlim       _operationGate = new(1, 1);
    private readonly HttpClient?         _ownedHttpClient;
    private          string?             _mirrorPrefix;
    private          UpdateStateSnapshot _state;
    private          bool                _disposed;

    public UpdateManager(AppVersion currentVersion, UpdateOptions options, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;

        HttpClient effectiveClient;
        if (httpClient is not null)
        {
            effectiveClient = httpClient;
        }
        else
        {
            _ownedHttpClient = new HttpClient { Timeout = options.RequestTimeout };
            effectiveClient  = _ownedHttpClient;
        }

        _releaseClient = new GitHubReleaseClient(currentVersion, effectiveClient);
        _downloader    = new PackageDownloader(currentVersion, effectiveClient);
        _mirrorPrefix  = string.IsNullOrWhiteSpace(options.MirrorPrefix) ? null : options.MirrorPrefix.Trim();
        _state = new UpdateStateSnapshot(
            UpdateStatus.Idle,
            currentVersion,
            AvailableRelease: null,
            Progress: null,
            DownloadedPackagePath: null,
            ErrorMessage: null,
            LastCheckedAt: null);
    }

    public UpdateStateSnapshot State => Volatile.Read(ref _state);

    public string? MirrorPrefix
    {
        get => Volatile.Read(ref _mirrorPrefix);
        set => Volatile.Write(ref _mirrorPrefix, string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public event Action<UpdateStateSnapshot>? StateChanged;

    public async Task<UpdateStateSnapshot> CheckForUpdatesAsync(
        string? skippedVersion = null,
        bool ignoreSkipped = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var rid = _options.RuntimeIdentifierOverride ?? GitHubReleaseClient.DetectCurrentRuntimeIdentifier();
            if (string.IsNullOrWhiteSpace(rid))
            {
                return PublishState(State with
                {
                    Status = UpdateStatus.Failed,
                    ErrorMessage = "Current OS or CPU architecture is not supported for updates.",
                });
            }

            PublishState(State with { Status = UpdateStatus.Checking, Progress = null, ErrorMessage = null, });

            var release = await _releaseClient.FetchLatestReleaseAsync(
                _options.RepositoryOwner,
                _options.RepositoryName,
                rid,
                MirrorPrefix,
                cancellationToken).ConfigureAwait(false);

            var checkedAt = DateTimeOffset.UtcNow;
            if (release is null || release.Version <= State.CurrentVersion)
            {
                return PublishState(State with
                {
                    Status = UpdateStatus.UpToDate,
                    AvailableRelease = null,
                    DownloadedPackagePath = null,
                    ErrorMessage = null,
                    LastCheckedAt = checkedAt,
                });
            }

            if (!ignoreSkipped
                && !string.IsNullOrWhiteSpace(skippedVersion)
                && string.Equals(skippedVersion.Trim(), release.Version.ToString(), StringComparison.Ordinal))
            {
                return PublishState(State with
                {
                    Status = UpdateStatus.UpToDate,
                    AvailableRelease = null,
                    DownloadedPackagePath = null,
                    ErrorMessage = null,
                    LastCheckedAt = checkedAt,
                });
            }

            _options.Log?.Invoke($"Update available: {release.Version} ({release.PackageAsset.Name}).");
            return PublishState(State with
            {
                Status = UpdateStatus.UpdateAvailable,
                AvailableRelease = release,
                DownloadedPackagePath = null,
                ErrorMessage = null,
                LastCheckedAt = checkedAt,
            });
        }
        catch (OperationCanceledException)
        {
            return PublishState(State with
            {
                Status = State.AvailableRelease is not null ? UpdateStatus.UpdateAvailable : UpdateStatus.Idle,
            });
        }
        catch (Exception exception)
        {
            _options.Log?.Invoke($"Update check failed: {exception.Message}");
            return PublishState(State with { Status = UpdateStatus.Failed, ErrorMessage = exception.Message, });
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<UpdateStateSnapshot> DownloadAvailableUpdateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var release = State.AvailableRelease
                          ?? throw new InvalidOperationException("No available release has been discovered yet.");

            PublishState(State with
            {
                Status = UpdateStatus.Downloading,
                Progress = new UpdateDownloadProgress(0,
                    release.PackageAsset.SizeBytes > 0 ? release.PackageAsset.SizeBytes : null),
                ErrorMessage = null,
            });

            var progress = new Progress<UpdateDownloadProgress>(updateProgress =>
            {
                var current = State;
                if (current.Status == UpdateStatus.Downloading)
                {
                    PublishState(current with { Progress = updateProgress });
                }
            });

            var path = await _downloader.DownloadAndVerifyAsync(
                release,
                _options.UpdatesDirectory,
                progress,
                cancellationToken,
                onVerifying: () => PublishState(State with { Status = UpdateStatus.Verifying })).ConfigureAwait(false);

            _options.Log?.Invoke($"Downloaded and verified update package '{path}'.");
            return PublishState(State with
            {
                Status = UpdateStatus.ReadyToInstall, DownloadedPackagePath = path, ErrorMessage = null,
            });
        }
        catch (OperationCanceledException)
        {
            return PublishState(State with
            {
                Status = State.AvailableRelease is not null ? UpdateStatus.UpdateAvailable : UpdateStatus.Idle,
                Progress = null,
                ErrorMessage = null,
            });
        }
        catch (Exception exception)
        {
            _options.Log?.Invoke($"Update download failed: {exception.Message}");
            return PublishState(State with
            {
                Status = UpdateStatus.Failed, Progress = null, ErrorMessage = exception.Message,
            });
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public UpdateInstallPlan PrepareInstall(int currentProcessId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var current = State;
        if (current.Status != UpdateStatus.ReadyToInstall
            || current.AvailableRelease is null
            || string.IsNullOrWhiteSpace(current.DownloadedPackagePath))
        {
            throw new InvalidOperationException("No verified update package is ready to install.");
        }

        return PlatformUpdateLauncher.PrepareInstallPlan(
            current.AvailableRelease,
            current.DownloadedPackagePath,
            _options,
            currentProcessId);
    }

    public void ExecuteInstall(UpdateInstallPlan plan)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        PlatformUpdateLauncher.ExecuteInstallPlan(plan);
    }

    /// <summary>在非忙碌状态下清空暂存的可用更新并回到空闲状态（用于跳过版本或静默检查失败恢复）。</summary>
    public void ResetToIdle()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var current = State;
        if (current.Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Verifying)
        {
            return;
        }

        PublishState(current with
        {
            Status = UpdateStatus.Idle,
            AvailableRelease = null,
            Progress = null,
            DownloadedPackagePath = null,
            ErrorMessage = null,
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _releaseClient.Dispose();
        _downloader.Dispose();
        _ownedHttpClient?.Dispose();
        _operationGate.Dispose();
    }

    private UpdateStateSnapshot PublishState(UpdateStateSnapshot next)
    {
        Volatile.Write(ref _state, next);
        StateChanged?.Invoke(next);
        return next;
    }
}
