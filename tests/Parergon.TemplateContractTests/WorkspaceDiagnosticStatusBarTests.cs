using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Diagnostics;
using Parergon.App.Services.Rendering;
using Parergon.App.Views.Shell;
using Parergon.App.Views.Studio;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class WorkspaceDiagnosticStatusBarTests
{
    [Fact]
    public void DiagnosticSeverity_levels_align_with_native_zero_to_five_contract_and_reporter_filters_trace_validations()
    {
        Assert.Equal(0u, (uint)DiagnosticSeverity.Trace);
        Assert.Equal(1u, (uint)DiagnosticSeverity.Debug);
        Assert.Equal(2u, (uint)DiagnosticSeverity.Info);
        Assert.Equal(3u, (uint)DiagnosticSeverity.Warning);
        Assert.Equal(4u, (uint)DiagnosticSeverity.Error);
        Assert.Equal(5u, (uint)DiagnosticSeverity.Critical);

        var reporter = new AppDiagnosticReporter(DiagnosticSeverity.Info, maxBufferedEntries: 4);
        var reported = new List<DiagnosticEntry>();
        reporter.EntryReported += reported.Add;

        var validation = reporter.ReportInputValidation(
            "Studio.Input",
            "Enter a finite nonnegative gap.",
            controlName: "StudioStackGapInput");
        Assert.Equal(DiagnosticSeverity.Trace, validation.Severity);
        Assert.Equal(DiagnosticCategory.InputValidation, validation.Category);
        Assert.Empty(reported);
        Assert.Empty(reporter.RecentEntries);

        var warning = reporter.ReportWarning("Studio.Persistence", "Template changed on disk.");
        var error   = reporter.ReportError("Studio.Preview", "Preview failed.", CreateThrownException("$.definition.canvas: invalid"));
        Assert.Equal(2, reported.Count);
        Assert.Equal([warning, error], reporter.RecentEntries);
    }

    [Fact]
    public void Execution_diagnostics_extract_contract_paths_and_include_compact_stack_traces_when_copied()
    {
        var thrown = CreateThrownWithInner(
            "$.definition.infoBars[classic-info].background: A blurred-photo surface is not supported by the current container paint layer.",
            "Underlying layer constraint rejected blurredPhoto.");

        var reporter = new AppDiagnosticReporter();
        var entry = reporter.ReportError(
            "Studio.Preview",
            "预览失败：" + thrown.Message,
            exception: thrown,
            contextSummary: "经典相机 副本 · 1536 × 1024 px");

        Assert.Equal("$.definition.infoBars[classic-info].background", entry.TargetPath);
        Assert.True(entry.HasTargetPath);
        Assert.True(entry.HasTechnicalReport);
        Assert.NotNull(entry.CompactStackTrace);
        Assert.Contains(nameof(ThrowSampleInnerFailure), entry.CompactStackTrace);

        var copied = entry.ToClipboardText();
        Assert.Contains("[Error] Studio.Preview", copied);
        Assert.Contains("Path: $.definition.infoBars[classic-info].background", copied);
        Assert.Contains("Context: 经典相机 副本 · 1536 × 1024 px", copied);
        Assert.Contains("Exception: System.InvalidOperationException:", copied);
        Assert.Contains("---> System.ArgumentException: Underlying layer constraint rejected blurredPhoto.", copied);
        Assert.Contains("StackTrace:", copied);
        Assert.Contains(nameof(CreateThrownWithInner), copied);

        var inputValidation = reporter.ReportInputValidation(
            "Studio.Input",
            "请输入有限且非负的间距。",
            controlName: "StudioStackGapInput");
        var copiedValidation = inputValidation.ToClipboardText();
        Assert.Contains("请输入有限且非负的间距。", copiedValidation);
        Assert.Contains("Field: StudioStackGapInput", copiedValidation);
        Assert.DoesNotContain("StackTrace:", copiedValidation);
    }

    [Fact]
    public Task Studio_unified_status_bar_highlights_invalid_control_and_copies_validation_and_render_diagnostics() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            string?   copied  = null;
            fixture.Window.ClipboardWriterOverride = text =>
            {
                copied = text;
                return Task.CompletedTask;
            };

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            fixture.Workspace.OpenSelectedTemplateInStudioCommand.Execute(null);
            Assert.True(fixture.Workspace.IsStudioActive);
            await fixture.Workspace.Studio.InitializeAsync(TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            var statusBar  = fixture.Window.FindControl<Border>("WorkspaceStatusBar")!;
            var studioView = fixture.Window.FindControl<StudioView>("StudioWorkspaceView")!;
            var studio     = fixture.Workspace.Studio;
            var initialStudioHeight = studioView.Bounds.Height;
            Assert.Equal(27d, statusBar.Bounds.Height, 1);

            // 1. 触发字段输入校验错误：无第二层底栏高度跳动，目标控件挂上红框，状态栏提供定位与复制按钮。
            studio.SelectCanvasCommand.Execute(null);
            studio.LayoutPanel!.PhotoRadius = "-8";
            Assert.False(studio.TryApplyInputs());
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            Assert.Equal(initialStudioHeight, studioView.Bounds.Height, 1);
            Assert.True(studio.HasStatusBarDiagnostic);
            Assert.True(studio.CanLocateError);
            Assert.Equal("StudioPhotoRadiusInput", studio.ErrorControlName);

            var radiusControl = studioView.FindStudioControl<Control>("StudioPhotoRadiusInput")!;
            Assert.Contains("studio-invalid", radiusControl.Classes);

            var triggerButton = fixture.Window.FindControl<Button>("StudioStatusBarDiagnosticTrigger")!;
            var locateButton  = fixture.Window.FindControl<Button>("StudioLocateErrorButton")!;
            var copyButton    = fixture.Window.FindControl<Button>("StudioCopyDiagnosticButton")!;
            Assert.True(triggerButton.IsEffectivelyVisible);
            Assert.True(locateButton.IsEffectivelyVisible);
            Assert.True(copyButton.IsEffectivelyVisible);
            GalleryWorkspaceLayoutTests.AssertInside(triggerButton, statusBar);
            GalleryWorkspaceLayoutTests.AssertInside(locateButton, statusBar);
            GalleryWorkspaceLayoutTests.AssertInside(copyButton, statusBar);

            copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(copied);
            Assert.Contains(studio.ErrorMessage, copied);
            Assert.Contains("Field: StudioPhotoRadiusInput", copied);
            Assert.Contains("copied", copyButton.Classes);

            // 修复输入后，红框与错误状态自动清除。
            studio.LayoutPanel.PhotoRadius = "12";
            Assert.True(studio.TryApplyInputs(), studio.ErrorMessage);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();
            Assert.DoesNotContain("studio-invalid", radiusControl.Classes);
            Assert.False(studio.HasError);

            // 2. 触发携带精确契约路径与堆栈的真实异常：验证详情浮层与带堆栈的一键复制。
            copied = null;
            var renderException = CreateThrownException(
                "$.definition.infoBars[classic-info].background: A blurred-photo surface is not supported by the current container paint layer.");
            studio.ReportGalleryApplyFailure("预览失败：" + renderException.Message, renderException);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            Assert.True(studio.HasStatusBarDiagnostic);
            Assert.False(studio.CanLocateError);
            Assert.False(locateButton.IsEffectivelyVisible);
            Assert.True(copyButton.IsEffectivelyVisible);

            var flyout = Assert.IsType<Flyout>(triggerButton.Flyout);
            flyout.ShowAt(triggerButton);
            Dispatcher.UIThread.RunJobs();
            var card = Assert.IsType<DiagnosticDetailCardView>(flyout.Content);
            Assert.Equal(
                "$.definition.infoBars[classic-info].background",
                card.FindControl<SelectableTextBlock>("DiagnosticFlyoutPath")!.Text);
            Assert.Contains(
                nameof(CreateThrownException),
                card.FindControl<SelectableTextBlock>("DiagnosticFlyoutTechnical")!.Text);
            flyout.Hide();

            copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(copied);
            Assert.Contains("Path: $.definition.infoBars[classic-info].background", copied);
            Assert.Contains("Exception: System.InvalidOperationException:", copied);
            Assert.Contains("StackTrace:", copied);
            Assert.Contains(nameof(CreateThrownException), copied);
        });

    [Fact]
    public Task Gallery_unified_status_bar_surfaces_diagnostics_with_copy_and_recovers_cleanly() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 800);
            string?   copied  = null;
            fixture.Window.ClipboardWriterOverride = text =>
            {
                copied = text;
                return Task.CompletedTask;
            };

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            var gallery       = fixture.Workspace.Gallery;
            var statusBar     = fixture.Window.FindControl<Border>("WorkspaceStatusBar")!;
            var normalMessage = fixture.Window.FindControl<TextBlock>("GalleryStatusBarMessage")!;
            var triggerButton = fixture.Window.FindControl<Button>("GalleryStatusBarDiagnosticTrigger")!;
            var copyButton    = fixture.Window.FindControl<Button>("GalleryCopyDiagnosticButton")!;

            Assert.True(normalMessage.IsEffectivelyVisible);
            Assert.False(triggerButton.IsEffectivelyVisible);

            var ioException = CreateIoFailure("Corrupted JPEG marker segment at offset 0x1A4.");
            gallery.Session.ReportSourceImageLoadFailure(ioException.Message, ioException);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            Assert.Equal(27d, statusBar.Bounds.Height, 1);
            Assert.True(gallery.HasStatusBarDiagnostic);
            Assert.False(normalMessage.IsEffectivelyVisible);
            Assert.True(triggerButton.IsEffectivelyVisible);
            Assert.True(copyButton.IsEffectivelyVisible);
            GalleryWorkspaceLayoutTests.AssertInside(triggerButton, statusBar);
            GalleryWorkspaceLayoutTests.AssertInside(copyButton, statusBar);

            copyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(copied);
            Assert.Contains("[Error] Gallery.PhotoLoad", copied);
            Assert.Contains("System.IO.IOException: Corrupted JPEG marker segment", copied);
            Assert.Contains("StackTrace:", copied);
            Assert.Contains(nameof(CreateIoFailure), copied);

            // 重新刷新预览恢复正常状态后，状态栏自动回到常规状态文本。
            gallery.RefreshPreviewCommand.Execute(null);
            await gallery.PreviewWork.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
            fixture.Arrange();

            Assert.False(gallery.HasStatusBarDiagnostic);
            Assert.True(normalMessage.IsEffectivelyVisible);
            Assert.False(triggerButton.IsEffectivelyVisible);
        });

    private static InvalidOperationException CreateThrownException(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    private static InvalidOperationException CreateThrownWithInner(string outerMessage, string innerMessage)
    {
        try
        {
            try
            {
                ThrowSampleInnerFailure(innerMessage);
            }
            catch (Exception inner)
            {
                throw new InvalidOperationException(outerMessage, inner);
            }

            throw new InvalidOperationException(outerMessage);
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    private static void ThrowSampleInnerFailure(string message) =>
        throw new ArgumentException(message);

    private static IOException CreateIoFailure(string message)
    {
        try
        {
            throw new IOException(message);
        }
        catch (IOException exception)
        {
            return exception;
        }
    }
}
