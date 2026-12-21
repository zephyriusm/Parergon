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
    private void SetPreviewBitmap(WriteableBitmap? previewBitmap)
    {
        if (ReferenceEquals(_previewBitmap, previewBitmap))
        {
            return;
        }

        Dispatcher.UIThread.VerifyAccess();
        var previousBitmap = _previewBitmap;
        _previewBitmap         = previewBitmap;
        PreviewCanvasPixelSize = previewBitmap is null ? default : _fullCanvasPixelSize;
        OnPropertyChanged(nameof(PreviewCanvasPixelSize));
        OnPropertyChanged(nameof(PreviewBitmap));
        OnPropertyChanged(nameof(HasPreviewBitmap));
        IsPreviewEmpty = previewBitmap is null;
        previousBitmap?.Dispose();
    }

    private void RequestPreview()
    {
        if (!IsDisposed)
        {
            PreviewRequested?.Invoke(_loadedImage);
        }
    }

    internal int CaptureDisplayLongEdge(LoadedImage source)
    {
        if (_previewViewportInput is not { } viewport || _fullCanvasPixelSize.Width <= 0 ||
            _fullCanvasPixelSize.Height <= 0)
        {
            return 1280;
        }

        var requirement = _previewResolutionEvaluator.Evaluate(new PreviewViewportState
            {
                Mode       = viewport.Mode,
                CustomZoom = viewport.CustomZoom,
                OffsetX    = viewport.OffsetX,
                OffsetY    = viewport.OffsetY,
            }, viewport.LogicalSize, _fullCanvasPixelSize, PreviewImageGeometry.GetOrientedPixelSize(source),
            viewport.RenderScaling);
        if (!requirement.IsValid)
        {
            return 1280;
        }

        var required = Math.Min(Math.Max(requirement.RequiredCanvasWidth, requirement.RequiredCanvasHeight),
            Math.Max(_fullCanvasPixelSize.Width, _fullCanvasPixelSize.Height));
        return Math.Clamp((int)Math.Ceiling(required / 512d) * 512, 1280, 8192);
    }

    internal void CommitPreview(TemplatePreviewResult result, string templateName = "")
    {
        if (IsDisposed)
        {
            result.Bitmap.Dispose();
            return;
        }

        _fullCanvasPixelSize = new PixelSize(result.Plan.Layout.CanvasPixelSize.Width,
            result.Plan.Layout.CanvasPixelSize.Height);
        SetPreviewBitmap(result.Bitmap);
        SetStatus("Status_PreviewRendered", "Rendered {0}: {1} × {2} px.", templateName, result.Bitmap.PixelSize.Width,
            result.Bitmap.PixelSize.Height);
    }

    internal void CommitRawPreview(WriteableBitmap bitmap, PixelSize orientedPixelSize)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (IsDisposed)
        {
            bitmap.Dispose();
            return;
        }

        _fullCanvasPixelSize = orientedPixelSize;
        SetPreviewBitmap(bitmap);
    }

    internal void ReportPreviewRequiresTemplate()
    {
        if (IsDisposed)
        {
            return;
        }

        SetStatus("Status_ImageLoadedChooseTemplate", "Choose a template to generate a preview.");
    }

    internal void ReportPreviewPreparing()
    {
        if (IsDisposed)
        {
            return;
        }

        SetStatus("Status_PreparingPreview", "Generating preview…");
    }

    internal void ReportPreviewRenderFailure(string templateName, string message)
    {
        if (IsDisposed)
        {
            return;
        }

        SetStatus("Status_PreviewRenderFailed", "Unable to render {0} preview: {1}", templateName, message);
    }

    internal void ClearPreview()
    {
        _fullCanvasPixelSize = default;
        SetPreviewBitmap(null);
    }

    internal void RefreshExportCommands()
    {
        OnPropertyChanged(nameof(ExportDisabledReason));
        ExportSelectedCommand.NotifyCanExecuteChanged();
    }
}
