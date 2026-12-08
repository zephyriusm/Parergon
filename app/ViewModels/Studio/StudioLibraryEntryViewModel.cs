using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

public sealed class StudioLibraryEntryViewModel : ViewModelBase, IDisposable
{
    private readonly LibraryThumbnailService?  _thumbnails;
    private readonly ILocalizationService      _localization;
    private          CancellationTokenSource?  _fallbackCancellation;
    private          Bitmap?                   _thumbnail;
    private          bool                      _thumbnailRequested;
    private          bool                      _disposed;

    public StudioLibraryEntryViewModel(TemplateLibraryDocument document,
        LibraryThumbnailService? thumbnails = null, ILocalizationService? localization = null)
    {
        Document    = document;
        _thumbnails = thumbnails;
        if (_thumbnails is not null && IsUserTemplate)
        {
            _thumbnails.Changed += OnThumbnailChanged;
        }

        _localization                =  localization ?? LocalizationService.English;
        _localization.CultureChanged += OnCultureChanged;
    }

    public TemplateLibraryDocument Document
    {
        get;
    }

    public string Name           => Document.Name;
    public string Description    => Document.Description;
    public string TagsText       => string.Join(" · ", Document.Tags);
    public string TemplateId     => Document.TemplateId;
    public string VersionLabel   => $"r{Document.CurrentRevision.ContentRevision} · v{Document.EntryVersion}";
    public bool   IsUserTemplate => Document.Source == TemplateSourceKind.User;

    public string SourceLabel => _localization.Get(
        IsUserTemplate ? "Library_User" : "Library_BuiltIn", IsUserTemplate ? "User" : "Built-in");

    public TemplateCategory Category =>
        TemplateCategoryClassifier.Classify(Document.CurrentRevision.Snapshot.Definition);

    public string CategoryPath => Category is TemplateCategory.Horizontal or TemplateCategory.Vertical
        ? $"Frame / {Category}"
        : Category.ToString();

    public string DetailLabel => $"{SourceLabel} · {CategoryPath}";

    public Bitmap? Thumbnail
    {
        get
        {
            if (!_thumbnailRequested && !_disposed)
            {
                _thumbnailRequested = true;
                _thumbnail          = _thumbnails?.TryLoad(Document);
                if (_thumbnail is null && _thumbnails is { CanRenderFallback: true })
                {
                    StartFallbackRender();
                }
            }

            return _thumbnail;
        }
    }

    public DateTimeOffset UpdatedAt => Document.UpdatedAt;

    private void StartFallbackRender()
    {
        _fallbackCancellation?.Cancel();
        _fallbackCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _fallbackCancellation = cancellation;
        _ = RenderFallbackAsync(cancellation);
    }

    private async Task RenderFallbackAsync(CancellationTokenSource cancellation)
    {
        if (_thumbnails is null)
        {
            return;
        }

        var bitmap = await _thumbnails.TryRenderFallbackAsync(Document, cancellationToken: cancellation.Token)
            .ConfigureAwait(false);
        if (bitmap is null)
        {
            return;
        }

        void ApplyBitmap()
        {
            if (_disposed || cancellation.IsCancellationRequested)
            {
                bitmap.Dispose();
                return;
            }

            var previous = _thumbnail;
            _thumbnail = bitmap;
            OnPropertyChanged(nameof(Thumbnail));
            previous?.Dispose();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyBitmap();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(ApplyBitmap);
        }
    }

    private void OnThumbnailChanged(string templateId)
    {
        if (_disposed || templateId != Document.TemplateId)
        {
            return;
        }

        _fallbackCancellation?.Cancel();
        var previous = _thumbnail;
        _thumbnail          = null;
        _thumbnailRequested = false;
        OnPropertyChanged(nameof(Thumbnail));
        previous?.Dispose();
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(DetailLabel));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fallbackCancellation?.Cancel();
        _fallbackCancellation?.Dispose();
        _fallbackCancellation        =  null;
        _localization.CultureChanged -= OnCultureChanged;
        if (_thumbnails is not null)
        {
            _thumbnails.Changed -= OnThumbnailChanged;
        }

        _thumbnail?.Dispose();
        _thumbnail = null;
    }
}
