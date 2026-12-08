using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// The template grid: the start page while no draft is open, and the drawer over the outline while editing.
/// Built-in templates always open as an unsaved copy of the user's; the user's own templates open for editing.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private static readonly TemplateCategory[] TemplateCategoryOrder =
    [
        TemplateCategory.Horizontal, TemplateCategory.Vertical, TemplateCategory.Overlay, TemplateCategory.Composite,
        TemplateCategory.Frame,
    ];

    private string                                         _templateSearchText = "";
    private GalleryTemplateFilterViewModel?                _templateFilter;
    private IReadOnlyList<GalleryTemplateFilterViewModel>? _templateFilters;
    private bool                                           _templatesInitialized;

    private readonly Dictionary<StudioLibraryEntryViewModel, StudioTemplateCardViewModel> _templateCards = [];

    /// <summary>符合当前分类与搜索条件的起始布局。</summary>
    public ObservableCollection<StudioStarterOption> FilteredStarterOptions
    {
        get;
    } = [];

    /// <summary>The user's templates, most recently edited first.</summary>
    public ObservableCollection<StudioTemplateCardViewModel> MyTemplates
    {
        get;
    } = [];

    /// <summary>The bundled templates, in style-strip category order.</summary>
    public ObservableCollection<StudioTemplateCardViewModel> BuiltInTemplates
    {
        get;
    } = [];

    public bool HasFilteredStarterOptions => FilteredStarterOptions.Count != 0;
    public bool HasMyTemplates            => MyTemplates.Count != 0;
    public bool HasBuiltInTemplates       => BuiltInTemplates.Count != 0;
    public bool HasNoTemplateMatches      => !HasFilteredStarterOptions && !HasMyTemplates && !HasBuiltInTemplates;
    public bool ShowsStartPage            => !HasDraft;
    public bool ShowsTemplateDrawer       => HasDraft && IsLibraryExpanded;

    public IReadOnlyList<GalleryTemplateFilterViewModel> TemplateFilters
    {
        get
        {
            if (_templateFilters is null)
            {
                _templateFilters =
                [
                    new(null, _localization, SelectTemplateFilter),
                    .. TemplateCategoryOrder.Select(category =>
                        new GalleryTemplateFilterViewModel(category, _localization, SelectTemplateFilter))
                ];
                _templateFilter            = _templateFilters[0];
                _templateFilter.IsSelected = true;
            }

            return _templateFilters;
        }
    }

    public string TemplateSearchText
    {
        get => _templateSearchText;
        set
        {
            if (SetProperty(ref _templateSearchText, value ?? ""))
            {
                RefreshTemplateGrid();
            }
        }
    }

    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> OpenTemplateCommand => _openTemplateCommand ??=
        new AsyncRelayCommand<StudioLibraryEntryViewModel?>(entry => OpenEntryAsync(entry, copy: false),
            CanUseTemplate);

    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> DeriveTemplateCommand => _deriveTemplateCommand ??=
        new AsyncRelayCommand<StudioLibraryEntryViewModel?>(entry => OpenEntryAsync(entry, copy: true), CanUseTemplate);

    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> DuplicateTemplateCommand => _duplicateTemplateCommand ??=
        new AsyncRelayCommand<StudioLibraryEntryViewModel?>(DuplicateEntryAsync, CanUseTemplate);

    public RelayCommand<StudioLibraryEntryViewModel?> RenameTemplateCommand => _renameTemplateCommand ??=
        new RelayCommand<StudioLibraryEntryViewModel?>(entry => ManageEntry(entry, delete: false), CanManageTemplate);

    public RelayCommand<StudioLibraryEntryViewModel?> DeleteTemplateCommand => _deleteTemplateCommand ??=
        new RelayCommand<StudioLibraryEntryViewModel?>(entry => ManageEntry(entry, delete: true), CanManageTemplate);

    public RelayCommand ToggleTemplateDrawerCommand => _toggleTemplateDrawerCommand ??=
        new RelayCommand(() => IsLibraryExpanded = !IsLibraryExpanded, () => HasDraft);

    private IAsyncRelayCommand<StudioLibraryEntryViewModel?>? _openTemplateCommand;
    private IAsyncRelayCommand<StudioLibraryEntryViewModel?>? _deriveTemplateCommand;
    private IAsyncRelayCommand<StudioLibraryEntryViewModel?>? _duplicateTemplateCommand;
    private RelayCommand<StudioLibraryEntryViewModel?>?       _renameTemplateCommand;
    private RelayCommand<StudioLibraryEntryViewModel?>?       _deleteTemplateCommand;
    private RelayCommand?                                     _toggleTemplateDrawerCommand;

    /// <summary>
    /// The draft a library template opens as. Built-in templates (and any template when <paramref name="copy"/>)
    /// become an unsaved copy named “… copy”, based on the source; the user's own open for editing in place.
    /// </summary>
    public StudioDraft CreateLibraryDraft(TemplateLibraryDocument document, bool copy = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        return copy || document.Source == TemplateSourceKind.BuiltIn
            ? StudioDraft.CopyFromLibrary(document, CopyName(document.Name), _serializer)
            : StudioDraft.FromLibrary(document, _serializer);
    }

    /// <summary>“Based on Classic camera v6” for a design derived from another template, or empty.</summary>
    public string BasedOnText
    {
        get
        {
            if (!HasDraft)
            {
                return "";
            }

            var draft  = _activeDraft!;
            var origin = draft.Metadata.Origin ?? (draft.IsCopy ? draft.Source : null);
            if (origin?.TemplateId is not { } id || id == draft.SaveTarget?.TemplateId)
            {
                return "";
            }

            var name = origin.TemplateName ?? LibraryEntries.FirstOrDefault(entry => entry.TemplateId == id)?.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                return "";
            }

            var source = origin.ContentRevision is { } revision && !id.StartsWith("builtin.", StringComparison.Ordinal)
                ? name + " v" + revision.ToString(_localization.Culture)
                : name;
            return string.Format(_localization.Culture, Text("Studio_BasedOn", "Based on {0}"), source);
        }
    }

    public bool HasBasedOn => BasedOnText.Length != 0;

    private void InitializeTemplates()
    {
        if (_templatesInitialized)
        {
            return;
        }

        _templatesInitialized            =  true;
        LibraryEntries.CollectionChanged += OnTemplateEntriesChanged;
        RefreshTemplateGrid();
    }

    private void OnTemplateEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshTemplateGrid();

    private void SelectTemplateFilter(GalleryTemplateFilterViewModel filter)
    {
        if (ReferenceEquals(filter, _templateFilter))
        {
            return;
        }

        if (_templateFilter is not null)
        {
            _templateFilter.IsSelected = false;
        }

        _templateFilter   = filter;
        filter.IsSelected = true;
        RefreshTemplateGrid();
    }

    private void RefreshTemplateLocalization()
    {
        if (_templateFilters is not null)
        {
            foreach (var filter in _templateFilters)
            {
                filter.RefreshLabel();
            }
        }

        RefreshStarterOptionsLocalization();
        RefreshTemplateGrid();
    }

    private void RefreshTemplateGrid()
    {
        _ = TemplateFilters;
        var terms = TemplateSearchText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        bool MatchesStarter(StudioStarterOption option) =>
            (_templateFilter?.Category is not { } category || option.Category == category)
            && terms.All(term => option.Label.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                 || option.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase));

        bool Matches(StudioLibraryEntryViewModel entry) =>
            (_templateFilter?.Category is not { } category || entry.Category == category)
            && terms.All(term => entry.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                 || entry.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                                 || entry.Document.Tags.Any(tag =>
                                     tag.Contains(term, StringComparison.CurrentCultureIgnoreCase)));

        foreach (var stale in _templateCards.Keys.Where(entry => !LibraryEntries.Contains(entry)).ToArray())
        {
            _templateCards.Remove(stale);
        }

        ReplaceItems(FilteredStarterOptions, StarterOptions.Where(MatchesStarter));
        var visible = LibraryEntries.Where(Matches).ToArray();
        ReplaceItems(MyTemplates, visible.Where(entry => entry.IsUserTemplate)
            .OrderByDescending(entry => entry.UpdatedAt).ThenBy(entry => entry.Name, StringComparer.CurrentCulture)
            .Select(Card));
        ReplaceItems(BuiltInTemplates, TemplateCategoryOrder.SelectMany(category => visible
                .Where(entry => !entry.IsUserTemplate && entry.Category == category)
                .OrderBy(entry => entry.Name, StringComparer.CurrentCulture))
            .Concat(visible.Where(entry => !entry.IsUserTemplate && !TemplateCategoryOrder.Contains(entry.Category)))
            .Select(Card));
        OnPropertyChanged(nameof(HasFilteredStarterOptions));
        OnPropertyChanged(nameof(HasMyTemplates));
        OnPropertyChanged(nameof(HasBuiltInTemplates));
        OnPropertyChanged(nameof(HasNoTemplateMatches));
        OnPropertyChanged(nameof(BasedOnText));
        OnPropertyChanged(nameof(HasBasedOn));

        static void ReplaceItems<T>(ObservableCollection<T> target, IEnumerable<T> items)
        {
            var desired = items.ToArray();
            if (target.SequenceEqual(desired))
            {
                return;
            }

            target.Clear();
            foreach (var item in desired)
            {
                target.Add(item);
            }
        }
    }

    private StudioTemplateCardViewModel Card(StudioLibraryEntryViewModel entry)
    {
        if (!_templateCards.TryGetValue(entry, out var card))
        {
            _templateCards[entry] = card = new(entry, this, _localization);
        }

        return card;
    }

    private bool CanUseTemplate(StudioLibraryEntryViewModel? entry) => entry is not null && CanChangeDraft;

    private bool CanManageTemplate(StudioLibraryEntryViewModel? entry) =>
        entry is { IsUserTemplate: true } && CanChangeDraft;

    private async Task OpenEntryAsync(StudioLibraryEntryViewModel? entry, bool copy)
    {
        if (entry is null || !CanChangeDraft)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SetBusy(true);
        try
        {
            var document = await _repository.LoadAsync(entry.TemplateId, linked.Token);
            if (IsDisposed)
            {
                return;
            }

            SelectedLibraryEntry = LibraryEntries.FirstOrDefault(item => item.TemplateId == document.TemplateId) ??
                                   SelectedLibraryEntry;
            var draft = CreateLibraryDraft(document, copy);
            RequestDraftChange(() => ReplaceDraft(draft));
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            ReportFailure(exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>Writes a copy straight into “My templates”, based on the source; the open draft is untouched.</summary>
    private async Task DuplicateEntryAsync(StudioLibraryEntryViewModel? entry)
    {
        if (entry is null || !CanChangeDraft)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SetBusy(true);
        SetError("");
        SetNotification("");
        try
        {
            var document = await _repository.LoadAsync(entry.TemplateId, linked.Token);
            var metadata = TemplateEntryMetadata.FromDocument(document) with
            {
                Name = CopyName(document.Name),
                Origin = new TemplateOrigin
                {
                    TemplateId      = document.TemplateId,
                    TemplateName    = document.Name,
                    ContentRevision = document.CurrentRevision.ContentRevision,
                },
            };
            var written = await _repository.CreateAsync(metadata, document.CurrentRevision.Snapshot, linked.Token);
            if (IsDisposed)
            {
                return;
            }

            UpsertEntry(written);
            if (document.Source == TemplateSourceKind.User)
            {
                _thumbnails?.Copy(document.TemplateId, written.TemplateId);
            }
            else
            {
                QueueThumbnail(written);
            }

            SetNotification(string.Format(_localization.Culture,
                Text("Studio_Duplicated", "Copied to My templates as “{0}”."), written.Name));
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (IsUserOperationFailure(exception))
        {
            ReportFailure(exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ManageEntry(StudioLibraryEntryViewModel? entry, bool delete)
    {
        if (!CanManageTemplate(entry))
        {
            return;
        }

        SelectedLibraryEntry = entry;
        BeginLibraryOperation(delete);
    }

    private string CopyName(string name) =>
        string.Format(_localization.Culture, Text("Studio_CopyName", "{0} copy"), name);

    private void RefreshTemplateCommands()
    {
        foreach (var command in new IRelayCommand?[]
                 {
                     _openTemplateCommand, _deriveTemplateCommand, _duplicateTemplateCommand,
                     _renameTemplateCommand, _deleteTemplateCommand, _toggleTemplateDrawerCommand
                 })
        {
            command?.NotifyCanExecuteChanged();
        }

        OnPropertyChanged(nameof(ShowsStartPage));
        OnPropertyChanged(nameof(ShowsTemplateDrawer));
        OnPropertyChanged(nameof(BasedOnText));
        OnPropertyChanged(nameof(HasBasedOn));
    }
}

/// <summary>One template in the Studio grid; its menu acts on the entry through the workspace commands.</summary>
public sealed class StudioTemplateCardViewModel : ViewModelBase
{
    private readonly StudioWorkspaceViewModel                   _workspace;
    private readonly Services.Localization.ILocalizationService _localization;

    internal StudioTemplateCardViewModel(StudioLibraryEntryViewModel entry, StudioWorkspaceViewModel workspace,
        Services.Localization.ILocalizationService localization)
    {
        Entry         = entry;
        _workspace    = workspace;
        _localization = localization;
    }

    public StudioLibraryEntryViewModel Entry
    {
        get;
    }

    public bool   IsUserTemplate => Entry.IsUserTemplate;
    public string CategoryLabel  => _localization.Get("Gallery_Filter" + Entry.Category, Entry.Category.ToString());

    /// <summary>The template this one was made from, if any.</summary>
    public string BasedOnLabel => Entry.Document.Origin is { TemplateName: { Length: > 0 } name }
        ? string.Format(_localization.Culture, _localization.Get("Studio_BasedOn", "Based on {0}"), name)
        : "";

    public string DetailLabel => BasedOnLabel.Length != 0 ? CategoryLabel + " · " + BasedOnLabel : CategoryLabel;
    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> OpenCommand => _workspace.OpenTemplateCommand;
    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> DeriveCommand => _workspace.DeriveTemplateCommand;
    public IAsyncRelayCommand<StudioLibraryEntryViewModel?> DuplicateCommand => _workspace.DuplicateTemplateCommand;
    public RelayCommand<StudioLibraryEntryViewModel?> RenameCommand => _workspace.RenameTemplateCommand;
    public RelayCommand<StudioLibraryEntryViewModel?> DeleteCommand => _workspace.DeleteTemplateCommand;
}
