using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;

namespace Parergon.App.ViewModels;

public sealed class TemplateBrowserEntryViewModel : ObservableObject, IDisposable {
    private readonly TemplateBrowserViewModel _browser;
    private readonly ILocalizationService _localization;
    private readonly TemplateThumbnailService? _thumbnailService;
    private readonly TemplateThumbnailRequestFactory? _thumbnailFactory;
    private TemplateThumbnailLease? _thumbnailLease;
    private CancellationTokenSource? _thumbnailCancellation;
    private string? _requestedKey;
    private int _thumbnailGeneration;
    private bool _thumbnailVisible;
    private bool _isThumbnailLoading;
    private bool _hasThumbnailError;
    private bool _disposed;
    private string _name = string.Empty;
    private bool _isSelected;
    private bool _isDirty;

    internal TemplateBrowserEntryViewModel(
        TemplateBrowserViewModel browser,
        ILocalizationService localization,
        TemplateLoadResult? preset,
        UserTemplateDocument? document,
        TemplateThumbnailService? thumbnailService = null,
        TemplateThumbnailRequestFactory? thumbnailFactory = null) {
        _browser = browser;
        _localization = localization;
        _thumbnailService = thumbnailService;
        _thumbnailFactory = thumbnailFactory;
        Preset = preset;
        UserDocument = document;
        Id = document?.Id ?? preset!.Template.Id;
        SelectCommand = new RelayCommand(() => browser.SelectEntry(this), () => browser.CanInteract);
        RenameCommand = new RelayCommand(() => browser.BeginRename(this), () => browser.CanInteract && browser.CanManageTemplateLibrary && IsUserTemplate);
        DeleteCommand = new RelayCommand(() => browser.BeginDelete(this), () => browser.CanInteract && browser.CanManageTemplateLibrary && IsUserTemplate);
        RetryThumbnailCommand = new RelayCommand(RefreshThumbnail,
            () => !_disposed && _thumbnailVisible && HasThumbnailError);
        RefreshLocalization();
    }

    public string Id { get; }
    public string PresetId => UserDocument?.PresetId ?? Id;
    public string Name { get => _name; private set => SetProperty(ref _name, value); }
    public bool IsUserTemplate => UserDocument is not null;
    public bool ShowLibraryActions => IsUserTemplate && _browser.CanManageTemplateLibrary;
    public bool IsSelected { get => _isSelected; internal set => SetProperty(ref _isSelected, value); }
    public bool IsDirty { get => _isDirty; internal set => SetProperty(ref _isDirty, value); }
    public UserTemplateDocument? UserDocument { get; private set; }
    internal TemplateLoadResult? Preset { get; }
    public RelayCommand SelectCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand RetryThumbnailCommand { get; }
    public Bitmap? Thumbnail => _thumbnailLease?.Bitmap;
    public bool HasThumbnail => _thumbnailLease is not null;
    public bool IsThumbnailLoading {
        get => _isThumbnailLoading;
        private set => SetProperty(ref _isThumbnailLoading, value);
    }
    public bool HasThumbnailError {
        get => _hasThumbnailError;
        private set {
            if (SetProperty(ref _hasThumbnailError, value)) {
                RetryThumbnailCommand.NotifyCanExecuteChanged();
            }
        }
    }
    internal Task ThumbnailWork { get; private set; } = Task.CompletedTask;

    internal void UpdateDocument(UserTemplateDocument document) {
        UserDocument = document;
        OnPropertyChanged(nameof(UserDocument));
        RefreshLocalization();
        RefreshThumbnail();
    }

    public void SetThumbnailVisible(bool visible) {
        if (_disposed || _thumbnailVisible == visible) {
            return;
        }
        _thumbnailVisible = visible;
        if (visible) {
            RefreshThumbnail();
        }
        else {
            CancelThumbnail();
            SetThumbnailLease(null);
        }
        RetryThumbnailCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshThumbnail() {
        if (_disposed || !_thumbnailVisible || _thumbnailService is null || _thumbnailFactory is null) {
            return;
        }
        TemplateThumbnailRequest request;
        try {
            request = UserDocument is { } document
                ? _thumbnailFactory.CreateForUser(document)
                : _thumbnailFactory.CreateForPreset(Preset!);
        }
        catch (Exception exception) {
            CancelThumbnail();
            SetThumbnailLease(null);
            HasThumbnailError = true;
            Trace.WriteLine($"Template thumbnail request failed: {exception}");
            return;
        }
        if (_requestedKey == request.Key && (IsThumbnailLoading || HasThumbnail)) {
            return;
        }
        CancelThumbnail();
        SetThumbnailLease(null);
        HasThumbnailError = false;
        IsThumbnailLoading = true;
        _requestedKey = request.Key;
        var cancellation = new CancellationTokenSource();
        _thumbnailCancellation = cancellation;
        ThumbnailWork = LoadThumbnailAsync(request, _thumbnailGeneration, cancellation);
    }

    private async Task LoadThumbnailAsync(TemplateThumbnailRequest request, int generation,
        CancellationTokenSource cancellation) {
        try {
            var lease = await _thumbnailService!.AcquireAsync(request, cancellation.Token);
            if (_disposed || !_thumbnailVisible || generation != _thumbnailGeneration) {
                lease.Dispose();
                return;
            }
            SetThumbnailLease(lease);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        }
        catch (Exception exception) {
            if (!_disposed && generation == _thumbnailGeneration) {
                HasThumbnailError = true;
                Trace.WriteLine($"Template thumbnail render failed: {exception}");
            }
        }
        finally {
            if (generation == _thumbnailGeneration) {
                IsThumbnailLoading = false;
                _thumbnailCancellation = null;
            }
            cancellation.Dispose();
        }
    }

    private void CancelThumbnail() {
        _thumbnailGeneration++;
        _thumbnailCancellation?.Cancel();
        _thumbnailCancellation = null;
        _requestedKey = null;
        IsThumbnailLoading = false;
    }

    private void SetThumbnailLease(TemplateThumbnailLease? lease) {
        var previous = _thumbnailLease;
        _thumbnailLease = lease;
        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
        previous?.Dispose();
    }

    public void Dispose() {
        if (_disposed) {
            return;
        }
        _disposed = true;
        _thumbnailVisible = false;
        CancelThumbnail();
        SetThumbnailLease(null);
        RetryThumbnailCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshLocalization() {
        Name = UserDocument?.Name ?? LocalizedDisplayNames.Template(
            _localization, Id, Preset!.Template.Name);
    }

    internal void RefreshCommands() {
        OnPropertyChanged(nameof(ShowLibraryActions));
        SelectCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }
}
