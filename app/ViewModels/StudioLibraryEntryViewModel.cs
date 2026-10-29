using Avalonia.Media.Imaging;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed class StudioLibraryEntryViewModel : ViewModelBase, IDisposable {
    private readonly TemplatePreviewRegistry? _previews;
    private readonly ILocalizationService _localization;
    private Bitmap? _thumbnail;
    private bool _thumbnailRequested;
    private bool _disposed;
    public StudioLibraryEntryViewModel(TemplateLibraryDocument document,
        TemplatePreviewRegistry? previews = null, ILocalizationService? localization = null) {
        Document = document;
        _previews = previews;
        _localization = localization ?? LocalizationService.English;
        _localization.CultureChanged += OnCultureChanged;
    }

    public TemplateLibraryDocument Document { get; }
    public string Name => Document.Name;
    public string Description => Document.Description;
    public string TagsText => string.Join(" · ", Document.Tags);
    public string TemplateId => Document.TemplateId;
    public string VersionLabel => $"r{Document.CurrentRevision.ContentRevision} · v{Document.EntryVersion}";
    public bool IsUserTemplate => Document.Source == TemplateSourceKind.User;
    public string SourceLabel => _localization.Get(
        IsUserTemplate ? "Library_User" : "Library_BuiltIn", IsUserTemplate ? "User" : "Built-in");
    public TemplateCategory Category => TemplateCategoryClassifier.Classify(Document.CurrentRevision.Snapshot.Definition);
    public string CategoryPath => Category is TemplateCategory.Horizontal or TemplateCategory.Vertical ? $"Frame / {Category}" : Category.ToString();
    public string DetailLabel => $"{SourceLabel} · {CategoryPath}";
    public Bitmap? Thumbnail {
        get {
            if (!_thumbnailRequested && !_disposed) {
                _thumbnailRequested = true;
                _thumbnail = _previews?.TryLoadFixedPreview(Document.ThumbnailId);
            }
            return _thumbnail;
        }
    }

    private void OnCultureChanged(object? sender, EventArgs e) {
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(DetailLabel));
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
        _localization.CultureChanged -= OnCultureChanged;
        _thumbnail?.Dispose();
        _thumbnail = null;
    }
}
