using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed class StudioLibraryEntryViewModel(TemplateLibraryDocument document) {
    public TemplateLibraryDocument Document { get; } = document;
    public string Name => Document.Name;
    public string TemplateId => Document.TemplateId;
    public string VersionLabel => $"r{Document.CurrentRevision.ContentRevision} · v{Document.EntryVersion}";
}
