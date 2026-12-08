using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Diagnostics;

namespace Parergon.App.ViewModels.Shell;

/// <summary>
/// 工作区页面视图模型基类：统一状态栏诊断聚合、主/预览诊断上报链与生命周期取消令牌管理。
/// </summary>
public abstract class WorkspacePageViewModelBase : DisposableViewModelBase
{
    private readonly CancellationTokenSource _lifetime = new();
    private          int                     _lifetimeDisposed;
    private          DiagnosticEntry?        _primaryDiagnostic;
    private          DiagnosticEntry?        _previewDiagnostic;
    private          string                  _primaryErrorText = "";
    private          string                  _previewError     = "";

    protected WorkspacePageViewModelBase(IDiagnosticReporter? diagnostics = null)
    {
        Diagnostics = diagnostics ?? AppDiagnosticReporter.Shared;
    }

    protected IDiagnosticReporter Diagnostics
    {
        get;
    }

    protected CancellationToken LifetimeToken => _lifetime.Token;

    protected DiagnosticEntry? PrimaryDiagnostic => _primaryDiagnostic;
    protected string           PrimaryErrorText  => _primaryErrorText;

    public bool             HasError                => _primaryErrorText.Length != 0;
    public string           PreviewError            => _previewError;
    public bool             HasPreviewError         => _previewError.Length != 0;
    public DiagnosticEntry? PreviewDiagnostic       => _previewDiagnostic;
    public DiagnosticEntry? ActiveDiagnostic        => _primaryDiagnostic ?? _previewDiagnostic ?? FallbackDiagnostic;
    public bool             HasStatusBarDiagnostic  => ActiveDiagnostic is not null;
    public string           StatusBarDiagnosticText => ActiveDiagnostic?.SingleLineSummary ?? string.Empty;
    public bool             IsStatusBarError        => ActiveDiagnostic is { IsErrorTone: true };
    public bool             IsStatusBarWarning      => ActiveDiagnostic is { IsWarningTone: true };

    protected abstract string OperationDiagnosticSource
    {
        get;
    }

    protected abstract string PreviewDiagnosticSource
    {
        get;
    }

    protected abstract string PrimaryErrorPropertyName
    {
        get;
    }

    protected abstract string PrimaryDiagnosticPropertyName
    {
        get;
    }

    protected virtual DiagnosticEntry? FallbackDiagnostic => null;

    protected abstract string? BuildDiagnosticContext();

    protected virtual void OnBeforePrimaryDiagnosticApplied()
    {
    }

    protected virtual void OnAfterPrimaryDiagnosticApplied()
    {
    }

    protected virtual void OnPreviewDiagnosticApplied()
    {
    }

    protected virtual void OnStatusBarDiagnosticChanged()
    {
    }

    protected void CancelLifetime()
    {
        if (Volatile.Read(ref _lifetimeDisposed) != 0)
        {
            return;
        }

        try
        {
            _lifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    protected void DisposeLifetime()
    {
        if (Interlocked.Exchange(ref _lifetimeDisposed, 1) != 0)
        {
            return;
        }

        try
        {
            _lifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _lifetime.Dispose();
    }

    protected override void OnDisposing() => DisposeLifetime();

    protected void SetError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ApplyPrimaryDiagnostic(null, "");
            return;
        }

        var entry = Diagnostics.ReportWarning(
            OperationDiagnosticSource,
            value,
            contextSummary: BuildDiagnosticContext());
        ApplyPrimaryDiagnostic(entry, value);
    }

    protected void SetValidationError(
        string source,
        string message,
        string? controlName = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyPrimaryDiagnostic(null, "");
            return;
        }

        var entry = Diagnostics.ReportInputValidation(
            source,
            message,
            controlName: controlName,
            details: details,
            exception: exception);
        ApplyPrimaryDiagnostic(entry, message);
    }

    protected void SetWarningError(string source, string message, Exception? exception = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyPrimaryDiagnostic(null, "");
            return;
        }

        var entry = Diagnostics.ReportWarning(
            source,
            message,
            contextSummary: BuildDiagnosticContext(),
            exception: exception);
        ApplyPrimaryDiagnostic(entry, message);
    }

    protected void SetExecutionError(
        string source,
        string message,
        Exception? exception = null,
        IReadOnlyList<string>? details = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ApplyPrimaryDiagnostic(null, "");
            return;
        }

        var entry = Diagnostics.ReportError(
            source,
            message,
            exception: exception,
            contextSummary: BuildDiagnosticContext(),
            details: details);
        ApplyPrimaryDiagnostic(entry, message);
    }

    protected void ApplyPrimaryDiagnostic(DiagnosticEntry? diagnostic, string message)
    {
        OnBeforePrimaryDiagnosticApplied();
        _primaryDiagnostic = diagnostic;
        SetProperty(ref _primaryErrorText, message, PrimaryErrorPropertyName);
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(PrimaryDiagnosticPropertyName);
        NotifyStatusBarDiagnosticChanged();
        OnAfterPrimaryDiagnosticApplied();
    }

    protected void SetPreviewError(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ApplyPreviewDiagnostic(null, "");
            return;
        }

        var entry = Diagnostics.ReportError(
            PreviewDiagnosticSource,
            value,
            contextSummary: BuildDiagnosticContext());
        ApplyPreviewDiagnostic(entry, value);
    }

    protected void ApplyPreviewDiagnostic(DiagnosticEntry? diagnostic, string message)
    {
        _previewDiagnostic = diagnostic;
        SetProperty(ref _previewError, message, nameof(PreviewError));
        OnPropertyChanged(nameof(HasPreviewError));
        OnPropertyChanged(nameof(PreviewDiagnostic));
        NotifyStatusBarDiagnosticChanged();
        OnPreviewDiagnosticApplied();
    }

    protected void NotifyStatusBarDiagnosticChanged()
    {
        OnPropertyChanged(nameof(ActiveDiagnostic));
        OnPropertyChanged(nameof(HasStatusBarDiagnostic));
        OnPropertyChanged(nameof(StatusBarDiagnosticText));
        OnPropertyChanged(nameof(IsStatusBarError));
        OnPropertyChanged(nameof(IsStatusBarWarning));
        OnStatusBarDiagnosticChanged();
    }
}
