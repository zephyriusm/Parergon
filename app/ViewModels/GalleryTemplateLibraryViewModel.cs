using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels;

/// <summary>Groups the existing library browser without owning templates or photo instances.</summary>
public sealed class GalleryTemplateLibraryViewModel : ViewModelBase, IDisposable {
    private readonly TemplateLibraryBrowserViewModel _browser;
    private readonly ILocalizationService _localization;
    private readonly Action<StudioLibraryEntryViewModel> _selectTemplate;
    private Dictionary<TemplateCategory, bool>? _expansionBeforeSearch;
    private ICommand? _editInStudioCommand;
    private GalleryTemplateFilterViewModel _selectedFilter;

    public GalleryTemplateLibraryViewModel(TemplateLibraryBrowserViewModel browser,
        ILocalizationService localization, Action<StudioLibraryEntryViewModel> selectTemplate, ICommand? editInStudioCommand = null) {
        _browser = browser;
        _localization = localization;
        _selectTemplate = selectTemplate;
        _editInStudioCommand = editInStudioCommand;
        Groups = [
            new(TemplateCategory.Horizontal, "Horizontal", "Top and bottom information bars", localization, true),
            new(TemplateCategory.Vertical, "Vertical", "Left and right information bars", localization),
            new(TemplateCategory.Overlay, "Overlay", "Information over the photo", localization),
            new(TemplateCategory.Composite, "Composite", "Combined layouts", localization),
            new(TemplateCategory.Frame, "Frame", "Photo borders", localization),
        ];
        Filters = [new(null, localization, SelectFilter), .. Groups.Select(group => new GalleryTemplateFilterViewModel(group.Category, localization, SelectFilter))];
        _selectedFilter = Filters[0];
        _selectedFilter.IsSelected = true;
        _browser.VisibleEntries.CollectionChanged += OnVisibleEntriesChanged;
        _browser.PropertyChanged += OnBrowserChanged;
        _browser.SelectionChanged += OnSelectionChanged;
        _localization.CultureChanged += OnCultureChanged;
        UpdateSearchExpansion();
        RefreshEntries();
    }

    public IReadOnlyList<GalleryTemplateGroupViewModel> Groups { get; }
    /// <summary>Category chips for the style strip; the first entry shows every category.</summary>
    public IReadOnlyList<GalleryTemplateFilterViewModel> Filters { get; }
    /// <summary>The style strip's flat card list, reusing the grouped card objects.</summary>
    public ObservableCollection<GalleryTemplateCardViewModel> Cards { get; } = [];
    public GalleryTemplateFilterViewModel SelectedFilter => _selectedFilter;
    public StudioLibraryEntryViewModel? SelectedEntry => _browser.SelectedEntry;
    public bool HasSelection => SelectedEntry is not null;
    public bool IsEmpty => _browser.IsEmpty;

    public string SearchText {
        get => _browser.SearchText;
        set => _browser.SearchText = value;
    }

    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName == nameof(TemplateLibraryBrowserViewModel.SearchText)) {
            UpdateSearchExpansion();
            OnPropertyChanged(nameof(SearchText));
        }
        if (e.PropertyName == nameof(TemplateLibraryBrowserViewModel.IsEmpty)) OnPropertyChanged(nameof(IsEmpty));
    }

    private void UpdateSearchExpansion() {
        if (!string.IsNullOrWhiteSpace(SearchText)) {
            _expansionBeforeSearch ??= Groups.ToDictionary(group => group.Category, group => group.IsExpanded);
            foreach (var group in Groups) group.IsExpanded = group.Entries.Count > 0;
        } else if (_expansionBeforeSearch is { } previous) {
            foreach (var group in Groups) group.IsExpanded = previous[group.Category];
            _expansionBeforeSearch = null;
        }
    }

    private void OnVisibleEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshEntries();

    private void RefreshEntries() {
        foreach (var group in Groups) {
            group.SetEntries(_browser.VisibleEntries.Where(entry => entry.Category == group.Category)
                .Select(entry => new GalleryTemplateCardViewModel(entry, SelectTemplate, ReferenceEquals(entry, SelectedEntry), _editInStudioCommand)));
        }
        if (_expansionBeforeSearch is not null) {
            foreach (var group in Groups) group.IsExpanded = group.Entries.Count > 0;
        }
        RefreshCards();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void SelectFilter(GalleryTemplateFilterViewModel filter) {
        if (ReferenceEquals(filter, _selectedFilter)) return;
        _selectedFilter.IsSelected = false;
        _selectedFilter = filter;
        filter.IsSelected = true;
        OnPropertyChanged(nameof(SelectedFilter));
        RefreshCards();
    }

    private void RefreshCards() {
        Cards.Clear();
        foreach (var group in Groups) {
            if (_selectedFilter.Category is { } category && group.Category != category) continue;
            foreach (var card in group.Entries) Cards.Add(card);
        }
    }

    private void SelectTemplate(StudioLibraryEntryViewModel entry) {
        if (_browser.VisibleEntries.Contains(entry)) _selectTemplate(entry);
    }

    internal void SetEditInStudioCommand(ICommand? command) {
        _editInStudioCommand = command;
        foreach (var card in Groups.SelectMany(group => group.Entries)) card.EditInStudioCommand = command;
    }

    private void OnSelectionChanged(StudioLibraryEntryViewModel? entry) {
        foreach (var card in Groups.SelectMany(group => group.Entries)) card.IsSelected = ReferenceEquals(card.Entry, entry);
        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(HasSelection));
    }

    private void OnCultureChanged(object? sender, EventArgs e) {
        foreach (var group in Groups) group.RefreshSummary();
        foreach (var filter in Filters) filter.RefreshLabel();
    }

    public void Dispose() {
        _browser.VisibleEntries.CollectionChanged -= OnVisibleEntriesChanged;
        _browser.PropertyChanged -= OnBrowserChanged;
        _browser.SelectionChanged -= OnSelectionChanged;
        _localization.CultureChanged -= OnCultureChanged;
    }
}

public sealed class GalleryTemplateGroupViewModel : ViewModelBase {
    private readonly string _description;
    private readonly ILocalizationService _localization;
    private bool _isExpanded;

    internal GalleryTemplateGroupViewModel(TemplateCategory category, string name, string description,
        ILocalizationService localization, bool isExpanded = false) {
        Category = category;
        Name = name;
        _description = description;
        _localization = localization;
        _isExpanded = isExpanded;
        Icon = Geometry.Parse(category switch {
            TemplateCategory.Horizontal => "F0 M2,4 H22 V20 H2 Z M3.5,5.5 V15.5 H20.5 V5.5 Z",
            TemplateCategory.Vertical => "F0 M5,2 H19 V22 H5 Z M9,3.5 V20.5 H17.5 V3.5 Z",
            TemplateCategory.Overlay => "F0 M2,4 H22 V20 H2 Z M3.5,5.5 V18.5 H20.5 V5.5 Z M6,12 H18 V16 H6 Z",
            TemplateCategory.Composite => "F0 M2,2 H10 V10 H2 Z M14,2 H22 V10 H14 Z M2,14 H10 V22 H2 Z M14,14 H22 V22 H14 Z M3.5,3.5 V8.5 H8.5 V3.5 Z M15.5,3.5 V8.5 H20.5 V3.5 Z M3.5,15.5 V20.5 H8.5 V15.5 Z",
            _ => "F0 M2,2 H22 V22 H2 Z M5,5 V19 H19 V5 Z",
        });
    }

    public TemplateCategory Category { get; }
    public string Name { get; }
    public Geometry Icon { get; }
    public ObservableCollection<GalleryTemplateCardViewModel> Entries { get; } = [];
    public bool HasEntries => Entries.Count > 0;
    public string Summary => _localization.Get("Gallery_Category" + Category, _description) + " · "
        + string.Format(_localization.Culture, _localization.Get("Gallery_TemplateCount", "{0} templates"), Entries.Count);
    public bool IsExpanded {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    internal void SetEntries(IEnumerable<GalleryTemplateCardViewModel> entries) {
        Entries.Clear();
        foreach (var entry in entries) Entries.Add(entry);
        OnPropertyChanged(nameof(HasEntries));
        RefreshSummary();
    }

    internal void RefreshSummary() => OnPropertyChanged(nameof(Summary));
}

public sealed class GalleryTemplateFilterViewModel : ViewModelBase {
    private readonly ILocalizationService _localization;
    private bool _isSelected;

    internal GalleryTemplateFilterViewModel(TemplateCategory? category, ILocalizationService localization,
        Action<GalleryTemplateFilterViewModel> select) {
        Category = category;
        _localization = localization;
        SelectCommand = new RelayCommand(() => select(this));
    }

    /// <summary>The filtered category, or null for every category.</summary>
    public TemplateCategory? Category { get; }
    public RelayCommand SelectCommand { get; }
    public string Label => Category is { } category
        ? _localization.Get("Gallery_Filter" + category, category.ToString())
        : _localization.Get("Library_All", "All");
    public bool IsSelected {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    internal void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

public sealed class GalleryTemplateCardViewModel : ViewModelBase {
    private bool _isSelected;
    private ICommand? _editInStudioCommand;

    internal GalleryTemplateCardViewModel(StudioLibraryEntryViewModel entry,
        Action<StudioLibraryEntryViewModel> selectTemplate, bool isSelected, ICommand? editInStudioCommand) {
        Entry = entry;
        _isSelected = isSelected;
        _editInStudioCommand = editInStudioCommand;
        SelectCommand = new RelayCommand(() => selectTemplate(Entry));
    }

    public StudioLibraryEntryViewModel Entry { get; }
    public RelayCommand SelectCommand { get; }
    public ICommand? EditInStudioCommand {
        get => _editInStudioCommand;
        internal set => SetProperty(ref _editInStudioCommand, value);
    }
    public bool IsSelected {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}
