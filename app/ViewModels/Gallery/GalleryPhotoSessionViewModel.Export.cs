using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Services.Configuration;
using Parergon.App.Services.Images;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Rendering;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryPhotoSessionViewModel
{
    internal async Task RunExportAsync(IReadOnlyList<GalleryPhotoRenderInput> inputs,
        IGalleryTemplateRenderService renderer)
    {
        if (_isDisposed || IsExporting)
        {
            return;
        }

        var folder  = OutputEditor.DestinationFolder;
        var format  = OutputEditor.FormatMode;
        var quality = OutputEditor.JpegQuality;
        var suffix  = OutputEditor.EffectiveFileNameSuffix;
        _lastExportFolder = folder;
        OnPropertyChanged(nameof(LastExportFolder));
        OnPropertyChanged(nameof(CanOpenExportFolder));
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        ClearExportResult();
        IsCancellingExport    = false;
        ExportProgressValue   = 0;
        ExportProgressMaximum = inputs.Count;
        ExportProgressText    = $"0 / {inputs.Count}";
        IsExporting           = true;
        var progress = new Progress<ExportProgress>(value =>
        {
            if (_isDisposed || !ReferenceEquals(_exportCancellation, cancellation))
            {
                return;
            }

            ExportProgressValue = value.Completed;
            ExportProgressText  = $"{value.Completed} / {value.Total}";
        });
        try
        {
            var result =
                await renderer.ExportAsync(inputs, folder, format, quality, suffix, progress, cancellation.Token);
            if (_isDisposed)
            {
                return;
            }

            if (result.Cancelled)
            {
                SetExportResult("Status_ExportCancelledSummary", "Cancelled · {0} of {1} processed",
                    "Status_ExportCancelled", "Export cancelled after {0} of {1} image(s).",
                    result.Succeeded + result.Failed, result.Total);
                _diagnostics.ReportInfo(
                    "Gallery.Export",
                    $"Export cancelled ({result.Succeeded + result.Failed}/{result.Total} processed, Format={format}).",
                    contextSummary: folder);
            }
            else if (result.Failed == 0)
            {
                SetExportResult("Status_ExportCompletedSummary", "Exported {0} image(s)",
                    "Status_ExportCompleted", "Exported {0} image(s) to {1}.", result.Succeeded, folder);
                _diagnostics.ReportInfo(
                    "Gallery.Export",
                    $"Export completed ({result.Succeeded} image(s), Format={format}, Quality={quality}).",
                    contextSummary: folder);
            }
            else
            {
                SetExportResult("Status_ExportFailuresSummary", "Exported {0} · {1} failed",
                    "Status_ExportCompletedWithFailures", "Exported {0} image(s); {1} failed. First error: {2}",
                    result.Succeeded, result.Failed, result.Failures[0].Message);
                var failureDetails = result.Failures
                    .Select(failure => $"{Path.GetFileName(failure.SourcePath)}: {failure.Message}")
                    .ToArray();
                SetSessionDiagnostic(_diagnostics.ReportError(
                    "Gallery.Export",
                    StatusMessage,
                    exception: result.Failures.FirstOrDefault(failure => failure.Exception is not null)?.Exception,
                    contextSummary: folder,
                    details: failureDetails));
            }
        }
        catch (Exception exception)
        {
            if (_isDisposed)
            {
                return;
            }

            SetExportResult("Status_ExportFailedSummary", "Export failed", "Status_ExportFailed",
                "Unable to export images: {0}", exception.GetBaseException().Message);
            SetSessionDiagnostic(_diagnostics.ReportError(
                "Gallery.Export",
                StatusMessage,
                exception: exception,
                contextSummary: folder));
        }
        finally
        {
            if (ReferenceEquals(_exportCancellation, cancellation))
            {
                _exportCancellation = null;
            }

            if (!_isDisposed)
            {
                IsCancellingExport = false;
                IsExporting        = false;
            }
        }
    }
}
