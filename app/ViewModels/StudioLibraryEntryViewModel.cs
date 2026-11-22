using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed class StudioLibraryEntryViewModel : ViewModelBase, IDisposable
{
    private readonly TemplatePreviewRegistry?    _previews;
    private readonly UserTemplateThumbnailStore? _thumbnails;
    private readonly ILocalizationService        _localization;
    private          Bitmap?                     _thumbnail;
    private          bool                        _thumbnailRequested;
    private          bool                        _disposed;

    public StudioLibraryEntryViewModel(TemplateLibraryDocument document,
        TemplatePreviewRegistry? previews = null, ILocalizationService? localization = null,
        UserTemplateThumbnailStore? thumbnails = null)
    {
        Document    = document;
        _previews   = previews;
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
                // A user template shows its own rendering; others (and a missing file) use the registered preview.
                _thumbnail = (IsUserTemplate ? _thumbnails?.TryLoad(Document.TemplateId) : null)
                             ?? _previews?.TryLoadFixedPreview(Document.ThumbnailId);
            }

            return _thumbnail;
        }
    }

    public DateTimeOffset UpdatedAt => Document.UpdatedAt;

    private void OnThumbnailChanged(string templateId)
    {
        if (_disposed || templateId != Document.TemplateId)
        {
            return;
        }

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

        _disposed                    =  true;
        _localization.CultureChanged -= OnCultureChanged;
        if (_thumbnails is not null)
        {
            _thumbnails.Changed -= OnThumbnailChanged;
        }

        _thumbnail?.Dispose();
        _thumbnail = null;
    }
}
