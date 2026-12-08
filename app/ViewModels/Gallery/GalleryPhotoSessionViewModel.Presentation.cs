using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Diagnostics;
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
    private void ChangeLanguage(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            _localizationService.SetCulture(cultureName);
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        RefreshLocalizedState();
    }

    private void OnApplicationConfigurationChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshApplicationConfiguration();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshApplicationConfiguration);
        }
    }

    private void RefreshApplicationConfiguration()
    {
        if (_isDisposed)
        {
            return;
        }

        OutputEditor.SyncFromConfiguration();
        if (!SetProperty(ref _cameraModelSymbolsEnabled,
                _applicationConfiguration.Configuration.Global.CameraModelSymbols,
                nameof(CameraModelSymbolsEnabled)))
        {
            return;
        }

        RequestPreview();
    }

    private void RefreshLocalizedState()
    {
        ApplicationTitle = _localizationService.Get("App_Title", "Parergon");
        RefreshStatusMessage();
        OnPropertyChanged(nameof(SelectAllButtonLabel));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(ExportSelectedLabel));
        OnPropertyChanged(nameof(IsChineseLanguage));
        OnPropertyChanged(nameof(IsEnglishLanguage));
        OutputEditor.RefreshLocalization();
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(ExportDisabledReason));
        if (IsExporting)
        {
            ExportProgressText = string.Format(
                _localizationService.Culture,
                _localizationService.Get("Status_ExportingProgress", "Exporting {0} of {1}…"),
                ExportProgressValue,
                ExportProgressMaximum);
        }

        if (_loadedImage is not null && SelectedImage is not null)
        {
            ImageData.SetPresentation(
                _imageDataFormatter.Format(SelectedImage.DisplayName, _loadedImage));
        }

        ImageData.RefreshLocalization();
        if (_importErrorDialog is not null)
        {
            OnPropertyChanged(nameof(ImportErrorDialogTitle));
            OnPropertyChanged(nameof(ImportErrorDialogMessage));
            OnPropertyChanged(nameof(ImportErrorDialogItems));
        }
    }

    private void SetExportResult(
        string summaryResourceKey,
        string summaryFallback,
        string detailResourceKey,
        string detailFallback,
        params object?[] arguments)
    {
        _exportResult = new ExportResultPresentation(
            summaryResourceKey, summaryFallback, detailResourceKey, detailFallback, arguments);
        SetStatus(detailResourceKey, detailFallback, arguments);
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(HasExportResult));
        OnPropertyChanged(nameof(HasExportStatusCard));
        OnPropertyChanged(nameof(CanOpenExportFolder));
    }

    private string FormatExportResult(bool detail)
    {
        if (_exportResult is not { } result)
        {
            return string.Empty;
        }

        var format = detail
            ? _localizationService.Get(result.DetailResourceKey, result.DetailFallback)
            : _localizationService.Get(result.SummaryResourceKey, result.SummaryFallback);
        return string.Format(_localizationService.Culture, format, result.Arguments);
    }

    private void ClearExportResult()
    {
        if (_exportResult is null)
        {
            return;
        }

        _exportResult = null;
        OnPropertyChanged(nameof(ExportSummary));
        OnPropertyChanged(nameof(ExportSummaryToolTip));
        OnPropertyChanged(nameof(HasExportResult));
        OnPropertyChanged(nameof(HasExportStatusCard));
        OnPropertyChanged(nameof(CanOpenExportFolder));
    }

    private void SetSessionDiagnostic(DiagnosticEntry? diagnostic) =>
        SetProperty(ref _sessionDiagnostic, diagnostic, nameof(SessionDiagnostic));

    private void SetStatus(
        string resourceKey,
        string fallback,
        params object?[] arguments)
    {
        SetStatus(resourceKey, fallback, () => arguments);
    }

    private void SetStatus(
        string resourceKey,
        string fallback,
        Func<object?[]> argumentsFactory)
    {
        _statusResourceKey      = resourceKey;
        _statusFallback         = fallback;
        _statusArgumentsFactory = argumentsFactory;
        SetSessionDiagnostic(null);
        RefreshStatusMessage();
    }

    private void RefreshStatusMessage()
    {
        var format    = _localizationService.Get(_statusResourceKey, _statusFallback);
        var arguments = _statusArgumentsFactory();
        StatusMessage = arguments.Length == 0
            ? format
            : string.Format(_localizationService.Culture, format, arguments);
    }
}
