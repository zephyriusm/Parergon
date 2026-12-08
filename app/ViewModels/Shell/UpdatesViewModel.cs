using System.Globalization;
using System.Reflection;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Localization;
using Parergon.Updates;

namespace Parergon.App.ViewModels.Shell;

/// <summary>
/// 桌面端应用更新视图模型：直接对接 <see cref="UpdateManager"/>，不经过 WorkspaceViewModel 透传。
/// 负责将后台更新状态切换回 UI 线程、管理镜像与自动检查配置、驱动更新弹窗与安装计划请求。
/// </summary>
public sealed class UpdatesViewModel : ViewModelBase, IDisposable
{
    private readonly UpdateManager                   _updateManager;
    private readonly ApplicationConfigurationService _configuration;
    private readonly ILocalizationService            _localization;
    private readonly IDiagnosticReporter             _diagnostics;
    private readonly Action<UpdateInstallPlan>       _executeNonExitingInstall;
    private readonly Func<int>                       _processIdProvider;
    private          UpdateStateSnapshot             _snapshot;
    private          CancellationTokenSource?        _downloadCts;
    private          string                          _mirrorPrefixInput;
    private          string                          _mirrorPrefixError        = string.Empty;
    private          string                          _mirrorPrefixSavedMessage = string.Empty;
    private          string                          _installErrorMessage      = string.Empty;
    private          bool                            _isUpdateDialogOpen;
    private          bool                            _disposed;

    public UpdatesViewModel(
        UpdateManager updateManager,
        ApplicationConfigurationService configuration,
        ILocalizationService localization,
        IDiagnosticReporter diagnostics,
        Action<UpdateInstallPlan>? executeNonExitingInstall = null,
        Func<int>? processIdProvider = null)
    {
        _updateManager            = updateManager ?? throw new ArgumentNullException(nameof(updateManager));
        _configuration            = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _localization             = localization ?? throw new ArgumentNullException(nameof(localization));
        _diagnostics              = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _executeNonExitingInstall = executeNonExitingInstall ?? PlatformUpdateLauncher.ExecuteInstallPlan;
        _processIdProvider        = processIdProvider ?? (static () => Environment.ProcessId);

        _snapshot          = _updateManager.State;
        _mirrorPrefixInput = _configuration.Configuration.Update.MirrorPrefix ?? string.Empty;

        CheckForUpdatesCommand = new AsyncRelayCommand(CheckForUpdatesAsync, () => !_disposed && !IsBusy);
        DownloadUpdateCommand  = new AsyncRelayCommand(DownloadUpdateAsync, CanDownloadUpdate);
        CancelDownloadCommand  = new RelayCommand(CancelDownload, () => !_disposed && IsDownloadOrVerifyActive);
        InstallUpdateCommand   = new RelayCommand(InstallUpdate, () => !_disposed && IsReadyToInstall);
        SkipVersionCommand =
            new RelayCommand(SkipCurrentAvailableVersion, () => !_disposed && HasUpdateAvailable && !IsBusy);
        OpenUpdateDialogCommand =
            new RelayCommand(() => IsUpdateDialogOpen = true, () => !_disposed && HasUpdateAvailable);
        CloseUpdateDialogCommand = new RelayCommand(() => IsUpdateDialogOpen = false);
        ApplyMirrorPrefixCommand = new RelayCommand(ApplyMirrorPrefix, () => !_disposed && !IsBusy);
        ClearMirrorPrefixCommand = new RelayCommand(ClearMirrorPrefix, () => !_disposed && !IsBusy);

        _updateManager.StateChanged  += OnUpdateManagerStateChanged;
        _localization.CultureChanged += OnLocalizationChanged;
        _configuration.Changed       += OnConfigurationChanged;
    }

    /// <summary>当 Windows 便携覆盖等需要宿主先退出的更新计划准备就绪时触发，由主窗口执行安全关闭流。</summary>
    public event Action<UpdateInstallPlan>? HostExitInstallRequested;

    public IAsyncRelayCommand CheckForUpdatesCommand
    {
        get;
    }

    public IAsyncRelayCommand DownloadUpdateCommand
    {
        get;
    }

    public IRelayCommand CancelDownloadCommand
    {
        get;
    }

    public IRelayCommand InstallUpdateCommand
    {
        get;
    }

    public IRelayCommand SkipVersionCommand
    {
        get;
    }

    public IRelayCommand OpenUpdateDialogCommand
    {
        get;
    }

    public IRelayCommand CloseUpdateDialogCommand
    {
        get;
    }

    public IRelayCommand ApplyMirrorPrefixCommand
    {
        get;
    }

    public IRelayCommand ClearMirrorPrefixCommand
    {
        get;
    }

    public UpdateStatus Status => _snapshot.Status;

    public string CurrentVersionText => $"v{_snapshot.CurrentVersion}";

    public bool AutoCheckEnabled
    {
        get => _configuration.Configuration.Update.AutoCheck;
        set
        {
            if (_disposed || _configuration.Configuration.Update.AutoCheck == value)
            {
                return;
            }

            _configuration.SetUpdateAutoCheck(value);
            OnPropertyChanged();
        }
    }

    public string MirrorPrefixInput
    {
        get => _mirrorPrefixInput;
        set
        {
            if (SetProperty(ref _mirrorPrefixInput, value))
            {
                ClearMirrorMessages();
            }
        }
    }

    public string MirrorPrefixError
    {
        get => _mirrorPrefixError;
        private set
        {
            if (SetProperty(ref _mirrorPrefixError, value))
            {
                OnPropertyChanged(nameof(HasMirrorPrefixError));
            }
        }
    }

    public bool HasMirrorPrefixError => !string.IsNullOrEmpty(MirrorPrefixError);

    public string MirrorPrefixSavedMessage
    {
        get => _mirrorPrefixSavedMessage;
        private set
        {
            if (SetProperty(ref _mirrorPrefixSavedMessage, value))
            {
                OnPropertyChanged(nameof(HasMirrorPrefixSavedMessage));
            }
        }
    }

    public bool HasMirrorPrefixSavedMessage => !string.IsNullOrEmpty(MirrorPrefixSavedMessage);

    public bool IsChecking               => _snapshot.Status == UpdateStatus.Checking;
    public bool IsDownloading            => _snapshot.Status == UpdateStatus.Downloading;
    public bool IsVerifying              => _snapshot.Status == UpdateStatus.Verifying;
    public bool IsDownloadOrVerifyActive => _snapshot.Status is UpdateStatus.Downloading or UpdateStatus.Verifying;

    public bool IsBusy =>
        _snapshot.Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Verifying;

    public bool HasUpdateAvailable => _snapshot.AvailableRelease is not null;

    public bool IsReadyToInstall => _snapshot.Status == UpdateStatus.ReadyToInstall
                                    && _snapshot.AvailableRelease is not null
                                    && !string.IsNullOrWhiteSpace(_snapshot.DownloadedPackagePath);

    public bool ShowHeaderUpdateBadge =>
        _snapshot.AvailableRelease is not null
        && _snapshot.Status is UpdateStatus.UpdateAvailable
            or UpdateStatus.Downloading
            or UpdateStatus.Verifying
            or UpdateStatus.ReadyToInstall;

    public string HeaderUpdateBadgeText =>
        _snapshot.AvailableRelease is { } release ? $"v{release.Version}" : string.Empty;

    public string HeaderUpdateBadgeToolTip => IsReadyToInstall
        ? _localization.Format("Updates_BadgeTipReady", AvailableVersionText)
        : _localization.Format("Updates_BadgeTip", AvailableVersionText);

    public string AvailableVersionText =>
        _snapshot.AvailableRelease is { } release ? $"v{release.Version}" : string.Empty;

    public string VersionTransitionText =>
        _snapshot.AvailableRelease is { } release
            ? $"v{_snapshot.CurrentVersion} → v{release.Version}"
            : CurrentVersionText;

    public string PackageSizeText =>
        _snapshot.AvailableRelease?.PackageAsset.SizeBytes is > 0 and var size
            ? FormatByteSize(size)
            : string.Empty;

    public bool HasPackageSize => !string.IsNullOrEmpty(PackageSizeText);

    public string ReleaseNotesText =>
        string.IsNullOrWhiteSpace(_snapshot.AvailableRelease?.ReleaseNotes)
            ? _localization.Get("Updates_NoReleaseNotes", "No release notes were published for this version.")
            : _snapshot.AvailableRelease.ReleaseNotes.Trim();

    public Uri? ReleasePageUri =>
        _snapshot.AvailableRelease is { } release &&
        Uri.TryCreate(release.ReleasePageUrl, UriKind.Absolute, out var uri)
            ? uri
            : null;

    public bool HasReleasePageUri => ReleasePageUri is not null;

    public double DownloadProgressValue => _snapshot.Status == UpdateStatus.Verifying
        ? 100.0
        : _snapshot.Progress?.Percentage ?? 0.0;

    public bool IsDownloadProgressIndeterminate =>
        _snapshot.Status == UpdateStatus.Verifying
        || (_snapshot.Status == UpdateStatus.Downloading && _snapshot.Progress?.Percentage is null);

    public string DownloadProgressText
    {
        get
        {
            if (_snapshot.Status == UpdateStatus.Verifying)
            {
                return _localization.Get("Updates_StatusVerifying", "Verifying SHA-256 checksum...");
            }

            if (_snapshot.Status != UpdateStatus.Downloading || _snapshot.Progress is null)
            {
                return string.Empty;
            }

            var received = FormatByteSize(_snapshot.Progress.BytesReceived);
            if (_snapshot.Progress.TotalBytes is > 0 and var total)
            {
                return _localization.Format("Updates_ProgressBytes", received, FormatByteSize(total));
            }

            return _localization.Format("Updates_ProgressReceivedOnly", received);
        }
    }

    public string StatusSummaryText => _snapshot.Status switch
    {
        UpdateStatus.Checking => _localization.Get("Updates_Checking", "Checking for updates..."),
        UpdateStatus.UpToDate => _localization.Format("Updates_StatusUpToDate", CurrentVersionText),
        UpdateStatus.UpdateAvailable => _localization.Format("Updates_StatusAvailable", AvailableVersionText),
        UpdateStatus.Downloading => DownloadProgressValue > 0 && !IsDownloadProgressIndeterminate
            ? _localization.Format("Updates_StatusDownloadingPercent", $"{DownloadProgressValue:0}%")
            : _localization.Get("Updates_StatusDownloading", "Downloading update..."),
        UpdateStatus.Verifying => _localization.Get("Updates_StatusVerifying", "Verifying SHA-256 checksum..."),
        UpdateStatus.ReadyToInstall => _localization.Format("Updates_StatusReady", AvailableVersionText),
        UpdateStatus.Failed => string.IsNullOrWhiteSpace(ErrorMessage)
            ? _localization.Get("Updates_StatusFailed", "Update failed.")
            : _localization.Format("Updates_StatusFailedReason", ErrorMessage),
        _ => _localization.Format("Updates_StatusIdle", CurrentVersionText),
    };

    public string InstallActionLabel => _snapshot.AvailableRelease?.PackageFormat switch
    {
        PlatformPackageFormat.MacOsDmg => _localization.Get("Updates_OpenDmg", "Open Disk Image"),
        PlatformPackageFormat.LinuxDeb => _localization.Get("Updates_OpenPackageFolder", "Open Package Folder"),
        _ => _localization.Get("Updates_InstallAndRestart", "Install & Restart"),
    };

    public string ManualInstallCommand =>
        IsReadyToInstall
        && _snapshot.AvailableRelease?.PackageFormat == PlatformPackageFormat.LinuxDeb
        && !string.IsNullOrWhiteSpace(_snapshot.DownloadedPackagePath)
            ? $"sudo apt install \"{Path.GetFullPath(_snapshot.DownloadedPackagePath)}\""
            : string.Empty;

    public bool HasManualInstallCommand => !string.IsNullOrEmpty(ManualInstallCommand);

    public string ErrorMessage => !string.IsNullOrEmpty(_installErrorMessage)
        ? _installErrorMessage
        : _snapshot.Status == UpdateStatus.Failed
            ? _snapshot.ErrorMessage ?? _localization.Get("Updates_StatusFailed", "Update failed.")
            : string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsUpdateDialogOpen
    {
        get => _isUpdateDialogOpen;
        set => SetProperty(ref _isUpdateDialogOpen, value);
    }

    public bool ShowDownloadButton => _snapshot.AvailableRelease is not null
                                      && _snapshot.Status == UpdateStatus.UpdateAvailable;

    public bool ShowCancelDownloadButton => IsDownloadOrVerifyActive;

    public bool ShowInstallButton => IsReadyToInstall;

    public bool ShowRetryButton => _snapshot.AvailableRelease is not null
                                   && _snapshot.Status == UpdateStatus.Failed;

    public bool ShowSkipVersionButton => _snapshot.AvailableRelease is not null
                                         && !IsBusy
                                         && !IsReadyToInstall;

    public static AppVersion ResolveCurrentApplicationVersion()
    {
        var assembly      = typeof(UpdatesViewModel).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (AppVersion.TryParse(informational, out var parsed))
        {
            return parsed;
        }

        if (assembly.GetName().Version is { } asmVersion && asmVersion.Major >= 0 && asmVersion.Minor >= 0)
        {
            return new AppVersion(asmVersion.Major, asmVersion.Minor, Math.Max(0, asmVersion.Build));
        }

        return new AppVersion(1, 0, 0);
    }

    /// <summary>供应用启动延迟阶段调用的静默更新检查：遵循跳过版本与静默降级策略，不弹出错误提示。</summary>
    public async Task CheckForUpdatesSilentAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        _updateManager.MirrorPrefix = _configuration.Configuration.Update.MirrorPrefix;
        var skipped = _configuration.Configuration.Update.SkippedVersion;
        var result = await _updateManager
            .CheckForUpdatesAsync(skippedVersion: skipped, ignoreSkipped: false, cancellationToken)
            .ConfigureAwait(false);

        if (!_disposed && result.Status == UpdateStatus.Failed)
        {
            _diagnostics.ReportWarning("App.Updates", $"Silent update check failed: {result.ErrorMessage}");
            _updateManager.ResetToIdle();
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_disposed)
        {
            return;
        }

        _installErrorMessage        = string.Empty;
        _updateManager.MirrorPrefix = _configuration.Configuration.Update.MirrorPrefix;
        var skipped = _configuration.Configuration.Update.SkippedVersion;
        await _updateManager.CheckForUpdatesAsync(skippedVersion: skipped, ignoreSkipped: true);

        if (!_disposed && Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(_updateManager.State);
        }
    }

    private bool CanDownloadUpdate() => !_disposed
                                        && _snapshot.AvailableRelease is not null
                                        && !IsBusy
                                        && !IsReadyToInstall;

    private async Task DownloadUpdateAsync()
    {
        if (_disposed || !CanDownloadUpdate())
        {
            return;
        }

        _installErrorMessage = string.Empty;
        var cts      = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _downloadCts, cts);
        previous?.Cancel();
        previous?.Dispose();

        try
        {
            await _updateManager.DownloadAvailableUpdateAsync(cts.Token);
        }
        finally
        {
            Interlocked.CompareExchange(ref _downloadCts, null, cts);
            cts.Dispose();
        }

        if (!_disposed && Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(_updateManager.State);
        }
    }

    private void CancelDownload()
    {
        var cts = Volatile.Read(ref _downloadCts);
        cts?.Cancel();
    }

    private void InstallUpdate()
    {
        if (_disposed || !IsReadyToInstall)
        {
            return;
        }

        try
        {
            _installErrorMessage = string.Empty;
            var plan = _updateManager.PrepareInstall(_processIdProvider());
            if (plan.RequiresHostExit)
            {
                IsUpdateDialogOpen = false;
                HostExitInstallRequested?.Invoke(plan);
                return;
            }

            _executeNonExitingInstall(plan);
            RefreshDerivedProperties();
        }
        catch (Exception exception)
        {
            _installErrorMessage = exception.Message;
            _diagnostics.ReportError("App.Updates", "Failed to prepare or launch update installation.", exception);
            RefreshDerivedProperties();
        }
    }

    private void SkipCurrentAvailableVersion()
    {
        if (_disposed || _snapshot.AvailableRelease is not { } release || IsBusy)
        {
            return;
        }

        _configuration.SetSkippedUpdateVersion(release.Version.ToString());
        IsUpdateDialogOpen   = false;
        _installErrorMessage = string.Empty;
        _updateManager.ResetToIdle();
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(_updateManager.State);
        }
    }

    private void ApplyMirrorPrefix()
    {
        if (_disposed || IsBusy)
        {
            return;
        }

        ClearMirrorMessages();
        try
        {
            _configuration.SetUpdateMirrorPrefix(MirrorPrefixInput);
            var normalized = _configuration.Configuration.Update.MirrorPrefix;
            _updateManager.MirrorPrefix = normalized;
            _mirrorPrefixInput          = normalized ?? string.Empty;
            OnPropertyChanged(nameof(MirrorPrefixInput));
            MirrorPrefixSavedMessage = _localization.Get("Settings_UpdateMirrorSaved", "Mirror setting saved.");
        }
        catch (ArgumentException)
        {
            MirrorPrefixError = _localization.Get(
                "Settings_UpdateMirrorInvalid",
                "Mirror prefix must be an absolute http:// or https:// URL.");
        }
    }

    private void ClearMirrorPrefix()
    {
        if (_disposed || IsBusy)
        {
            return;
        }

        MirrorPrefixInput = string.Empty;
        ApplyMirrorPrefix();
    }

    private void ClearMirrorMessages()
    {
        MirrorPrefixError        = string.Empty;
        MirrorPrefixSavedMessage = string.Empty;
    }

    private void OnUpdateManagerStateChanged(UpdateStateSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(_updateManager.State);
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    ApplySnapshot(_updateManager.State);
                }
            }, DispatcherPriority.Normal);
        }
    }

    private void OnLocalizationChanged(object? sender, EventArgs e) => RefreshDerivedProperties();

    private void OnConfigurationChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        void SyncConfig()
        {
            if (_disposed)
            {
                return;
            }

            OnPropertyChanged(nameof(AutoCheckEnabled));
            var savedMirror = _configuration.Configuration.Update.MirrorPrefix ?? string.Empty;
            if (!string.Equals(_mirrorPrefixInput, savedMirror, StringComparison.Ordinal))
            {
                _mirrorPrefixInput = savedMirror;
                OnPropertyChanged(nameof(MirrorPrefixInput));
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncConfig();
        }
        else
        {
            Dispatcher.UIThread.Post(SyncConfig, DispatcherPriority.Normal);
        }
    }

    private void ApplySnapshot(UpdateStateSnapshot snapshot)
    {
        _snapshot = snapshot;
        if (snapshot.Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.Verifying
            or UpdateStatus.ReadyToInstall)
        {
            _installErrorMessage = string.Empty;
        }

        RefreshDerivedProperties();
    }

    private void RefreshDerivedProperties()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CurrentVersionText));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsVerifying));
        OnPropertyChanged(nameof(IsDownloadOrVerifyActive));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(HasUpdateAvailable));
        OnPropertyChanged(nameof(IsReadyToInstall));
        OnPropertyChanged(nameof(ShowHeaderUpdateBadge));
        OnPropertyChanged(nameof(HeaderUpdateBadgeText));
        OnPropertyChanged(nameof(HeaderUpdateBadgeToolTip));
        OnPropertyChanged(nameof(AvailableVersionText));
        OnPropertyChanged(nameof(VersionTransitionText));
        OnPropertyChanged(nameof(PackageSizeText));
        OnPropertyChanged(nameof(HasPackageSize));
        OnPropertyChanged(nameof(ReleaseNotesText));
        OnPropertyChanged(nameof(ReleasePageUri));
        OnPropertyChanged(nameof(HasReleasePageUri));
        OnPropertyChanged(nameof(DownloadProgressValue));
        OnPropertyChanged(nameof(IsDownloadProgressIndeterminate));
        OnPropertyChanged(nameof(DownloadProgressText));
        OnPropertyChanged(nameof(StatusSummaryText));
        OnPropertyChanged(nameof(InstallActionLabel));
        OnPropertyChanged(nameof(ManualInstallCommand));
        OnPropertyChanged(nameof(HasManualInstallCommand));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ShowDownloadButton));
        OnPropertyChanged(nameof(ShowCancelDownloadButton));
        OnPropertyChanged(nameof(ShowInstallButton));
        OnPropertyChanged(nameof(ShowRetryButton));
        OnPropertyChanged(nameof(ShowSkipVersionButton));

        CheckForUpdatesCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged();
        CancelDownloadCommand.NotifyCanExecuteChanged();
        InstallUpdateCommand.NotifyCanExecuteChanged();
        SkipVersionCommand.NotifyCanExecuteChanged();
        OpenUpdateDialogCommand.NotifyCanExecuteChanged();
        ApplyMirrorPrefixCommand.NotifyCanExecuteChanged();
        ClearMirrorPrefixCommand.NotifyCanExecuteChanged();
    }

    private static string FormatByteSize(long bytes)
    {
        const double kilobyte = 1024.0;
        const double megabyte = kilobyte * 1024.0;
        const double gigabyte = megabyte * 1024.0;

        if (bytes >= gigabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / gigabyte:0.00} GB");
        }

        if (bytes >= megabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / megabyte:0.0} MB");
        }

        if (bytes >= kilobyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / kilobyte:0.0} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var cts = Interlocked.Exchange(ref _downloadCts, null);
        cts?.Cancel();
        cts?.Dispose();

        _updateManager.StateChanged  -= OnUpdateManagerStateChanged;
        _localization.CultureChanged -= OnLocalizationChanged;
        _configuration.Changed       -= OnConfigurationChanged;
    }
}
