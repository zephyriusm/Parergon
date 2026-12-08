using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Diagnostics;
using Parergon.App.ViewModels.Shell;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class WorkspacePageViewModelBaseTests
{
    [Fact]
    public void ActiveDiagnostic_follows_Primary_then_Preview_then_Fallback_and_clears_cleanly()
    {
        var       reporter = new AppDiagnosticReporter();
        using var vm       = new ProbeWorkspacePageViewModel(reporter);
        var       fallback = reporter.ReportWarning("Probe.Fallback", "Fallback warning");

        // 1. 仅存在 FallbackDiagnostic 时直接呈现在状态栏。
        vm.SetFallbackDiagnostic(fallback);
        Assert.Same(fallback, vm.ActiveDiagnostic);
        Assert.True(vm.HasStatusBarDiagnostic);
        Assert.Equal(fallback.SingleLineSummary, vm.StatusBarDiagnosticText);
        Assert.False(vm.IsStatusBarError);
        Assert.True(vm.IsStatusBarWarning);

        // 2. PreviewDiagnostic 优先于 FallbackDiagnostic。
        vm.TriggerPreviewError("Preview broken");
        Assert.True(vm.HasPreviewError);
        Assert.Equal("Preview broken", vm.PreviewError);
        Assert.NotNull(vm.PreviewDiagnostic);
        Assert.Same(vm.PreviewDiagnostic, vm.ActiveDiagnostic);
        Assert.True(vm.IsStatusBarError);
        Assert.False(vm.IsStatusBarWarning);
        Assert.Equal(vm.PreviewDiagnostic!.SingleLineSummary, vm.StatusBarDiagnosticText);

        // 3. PrimaryDiagnostic 优先于 PreviewDiagnostic。
        vm.TriggerExecutionError("Probe.Exec", "Execution failed");
        Assert.True(vm.HasError);
        Assert.Equal("Execution failed", vm.ErrorText);
        Assert.NotNull(vm.PrimaryDiagnosticEntry);
        Assert.Same(vm.PrimaryDiagnosticEntry, vm.ActiveDiagnostic);
        Assert.True(vm.IsStatusBarError);
        Assert.Equal(vm.PrimaryDiagnosticEntry!.SingleLineSummary, vm.StatusBarDiagnosticText);

        // 4. 清空主错误后自动回落到 PreviewDiagnostic。
        vm.TriggerError("");
        Assert.False(vm.HasError);
        Assert.Null(vm.PrimaryDiagnosticEntry);
        Assert.Same(vm.PreviewDiagnostic, vm.ActiveDiagnostic);

        // 5. 清空预览错误后自动回落到 FallbackDiagnostic。
        vm.TriggerPreviewError("   ");
        Assert.False(vm.HasPreviewError);
        Assert.Null(vm.PreviewDiagnostic);
        Assert.Same(fallback, vm.ActiveDiagnostic);

        // 6. 清空 Fallback 后状态栏恢复空白。
        vm.SetFallbackDiagnostic(null);
        Assert.Null(vm.ActiveDiagnostic);
        Assert.False(vm.HasStatusBarDiagnostic);
        Assert.Equal(string.Empty, vm.StatusBarDiagnosticText);
        Assert.False(vm.IsStatusBarError);
        Assert.False(vm.IsStatusBarWarning);
    }

    [Fact]
    public void Applying_primary_and_preview_diagnostics_invokes_hooks_and_notifications_in_exact_order()
    {
        var       reporter = new AppDiagnosticReporter();
        using var vm       = new ProbeWorkspacePageViewModel(reporter);
        var       events   = new List<string>();
        vm.HookEvent += events.Add;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is { } name)
            {
                events.Add("prop:" + name);
            }
        };

        vm.TriggerValidationError("Probe.Input", "Invalid field", controlName: "FieldInput");

        Assert.Equal(
            [
                "hook:before-primary",
                "prop:ProbeError",
                "prop:HasError",
                "prop:ProbeDiagnostic",
                "prop:ActiveDiagnostic",
                "prop:HasStatusBarDiagnostic",
                "prop:StatusBarDiagnosticText",
                "prop:IsStatusBarError",
                "prop:IsStatusBarWarning",
                "hook:statusbar",
                "hook:after-primary",
            ],
            events);

        events.Clear();
        vm.TriggerPreviewError("Preview exploded");

        Assert.Equal(
            [
                "prop:PreviewError",
                "prop:HasPreviewError",
                "prop:PreviewDiagnostic",
                "prop:ActiveDiagnostic",
                "prop:HasStatusBarDiagnostic",
                "prop:StatusBarDiagnosticText",
                "prop:IsStatusBarError",
                "prop:IsStatusBarWarning",
                "hook:statusbar",
                "hook:preview",
            ],
            events);
    }

    [Fact]
    public void Blank_errors_clear_state_without_reporting_new_diagnostics()
    {
        var reporter = new AppDiagnosticReporter();
        var reported = new List<DiagnosticEntry>();
        reporter.EntryReported += reported.Add;

        using var vm = new ProbeWorkspacePageViewModel(reporter);
        vm.TriggerExecutionError("Probe.Exec", "Boom");
        vm.TriggerPreviewError("Preview boom");
        Assert.Equal(2, reported.Count);

        vm.TriggerError("");
        vm.TriggerValidationError("Probe.Input", "   ");
        vm.TriggerWarningError("Probe.Warn", "\t");
        vm.TriggerExecutionError("Probe.Exec", "");
        vm.TriggerPreviewError(" ");

        Assert.Equal(2, reported.Count);
        Assert.False(vm.HasError);
        Assert.False(vm.HasPreviewError);
        Assert.Null(vm.ActiveDiagnostic);
    }

    [Fact]
    public void Lifetime_cancellation_and_Dispose_are_idempotent_without_ObjectDisposedException()
    {
        var vm    = new ProbeWorkspacePageViewModel();
        var token = vm.CurrentLifetimeToken;

        Assert.False(token.IsCancellationRequested);

        vm.TriggerCancelLifetime();
        vm.TriggerCancelLifetime();
        Assert.True(token.IsCancellationRequested);

        vm.Dispose();
        vm.Dispose();
        vm.TriggerCancelLifetime();
        vm.TriggerDisposeLifetime();

        Assert.True(token.IsCancellationRequested);
        Assert.True(vm.CurrentIsDisposed);
    }

    private sealed class ProbeWorkspacePageViewModel : WorkspacePageViewModelBase
    {
        private DiagnosticEntry? _fallback;

        public ProbeWorkspacePageViewModel(IDiagnosticReporter? diagnostics = null)
            : base(diagnostics)
        {
        }

        public event Action<string>? HookEvent;

        public string            ErrorText              => PrimaryErrorText;
        public DiagnosticEntry?  PrimaryDiagnosticEntry => PrimaryDiagnostic;
        public CancellationToken CurrentLifetimeToken   => LifetimeToken;
        public bool              CurrentIsDisposed      => IsDisposed;

        protected override string           OperationDiagnosticSource     => "Probe.Operation";
        protected override string           PreviewDiagnosticSource       => "Probe.Preview";
        protected override string           PrimaryErrorPropertyName      => "ProbeError";
        protected override string           PrimaryDiagnosticPropertyName => "ProbeDiagnostic";
        protected override DiagnosticEntry? FallbackDiagnostic            => _fallback;

        protected override string? BuildDiagnosticContext() => "ProbeContext";

        protected override void OnBeforePrimaryDiagnosticApplied() => HookEvent?.Invoke("hook:before-primary");
        protected override void OnAfterPrimaryDiagnosticApplied() => HookEvent?.Invoke("hook:after-primary");
        protected override void OnPreviewDiagnosticApplied() => HookEvent?.Invoke("hook:preview");
        protected override void OnStatusBarDiagnosticChanged() => HookEvent?.Invoke("hook:statusbar");

        public void SetFallbackDiagnostic(DiagnosticEntry? entry)
        {
            _fallback = entry;
            NotifyStatusBarDiagnosticChanged();
        }

        public void TriggerError(string message) => SetError(message);

        public void TriggerValidationError(string source, string message, string? controlName = null) =>
            SetValidationError(source, message, controlName: controlName);

        public void TriggerWarningError(string source, string message) => SetWarningError(source, message);

        public void TriggerExecutionError(string source, string message) => SetExecutionError(source, message);

        public void TriggerPreviewError(string message) => SetPreviewError(message);

        public void TriggerCancelLifetime() => CancelLifetime();
        public void TriggerDisposeLifetime() => DisposeLifetime();
    }
}
