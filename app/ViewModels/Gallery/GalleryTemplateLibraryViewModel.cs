using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shared;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Projects the existing library browser onto the style strip without owning templates or photo instances.</summary>
public sealed class GalleryTemplateLibraryViewModel : DisposableViewModelBase
{
    /// <summary>Style-strip order of the category chips and cards.</summary>
    private static readonly TemplateCategory[] CategoryOrder =
    [
        TemplateCategory.Horizontal, TemplateCategory.Vertical, TemplateCategory.Overlay, TemplateCategory.Composite,
        TemplateCategory.Frame,
    ];

    private readonly TemplateLibraryBrowserViewModel             _browser;
    private readonly ILocalizationService                        _localization;
    private readonly Action<StudioLibraryEntryViewModel>         _selectTemplate;
    private          ICommand?                                   _editInStudioCommand;
    private          GalleryTemplateFilterViewModel              _selectedFilter;
    private          IReadOnlyList<GalleryTemplateCardViewModel> _allCards = [];

    public GalleryTemplateLibraryViewModel(TemplateLibraryBrowserViewModel browser,
        ILocalizationService localization, Action<StudioLibraryEntryViewModel> selectTemplate,
        ICommand? editInStudioCommand = null)
    {
        _browser             = browser;
        _localization        = localization;
        _selectTemplate      = selectTemplate;
        _editInStudioCommand = editInStudioCommand;
        Filters =
        [
            new(null, localization, SelectFilter), new(null, localization, SelectFilter, mine: true),
            .. CategoryOrder.Select(category =>
                new GalleryTemplateFilterViewModel(category, localization, SelectFilter))
        ];
        _selectedFilter                           =  Filters[0];
        _selectedFilter.IsSelected                =  true;
        _browser.VisibleEntries.CollectionChanged += OnVisibleEntriesChanged;
        _browser.PropertyChanged                  += OnBrowserChanged;
        _browser.SelectionChanged                 += OnSelectionChanged;
        _localization.CultureChanged              += OnCultureChanged;
        RefreshEntries();
    }

    /// <summary>Category chips for the style strip: every template, the user's own, then each category.</summary>
    public IReadOnlyList<GalleryTemplateFilterViewModel> Filters
    {
        get;
    }

    /// <summary>The style strip's card list for the selected chip, in category order.</summary>
    public ObservableCollection<GalleryTemplateCardViewModel> Cards
    {
        get;
    } = [];

    public GalleryTemplateFilterViewModel SelectedFilter => _selectedFilter;
    public StudioLibraryEntryViewModel?   SelectedEntry  => _browser.SelectedEntry;
    public bool                           HasSelection   => SelectedEntry is not null;
    public bool                           IsEmpty        => _browser.IsEmpty;

    public string SearchText
    {
        get => _browser.SearchText;
        set => _browser.SearchText = value;
    }

    private void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TemplateLibraryBrowserViewModel.SearchText))
        {
            OnPropertyChanged(nameof(SearchText));
        }

        if (e.PropertyName == nameof(TemplateLibraryBrowserViewModel.IsEmpty))
        {
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private void OnVisibleEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshEntries();

    private void RefreshEntries()
    {
        _allCards = CategoryOrder
            .SelectMany(category => _browser.VisibleEntries.Where(entry => entry.Category == category))
            .Select(entry => new GalleryTemplateCardViewModel(entry, SelectTemplate,
                ReferenceEquals(entry, SelectedEntry), _editInStudioCommand))
            .ToArray();
        RefreshCards();
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void SelectFilter(GalleryTemplateFilterViewModel filter)
    {
        if (ReferenceEquals(filter, _selectedFilter))
        {
            return;
        }

        _selectedFilter.IsSelected = false;
        _selectedFilter            = filter;
        filter.IsSelected          = true;
        OnPropertyChanged(nameof(SelectedFilter));
        RefreshCards();
    }

    private void RefreshCards()
    {
        Cards.Clear();
        foreach (var card in _allCards)
        {
            if (_selectedFilter.IsMine
                    ? card.Entry.IsUserTemplate
                    : _selectedFilter.Category is not { } category || card.Entry.Category == category)
            {
                Cards.Add(card);
            }
        }
    }

    private void SelectTemplate(StudioLibraryEntryViewModel entry)
    {
        if (_browser.VisibleEntries.Contains(entry))
        {
            _selectTemplate(entry);
        }
    }

    internal void SetEditInStudioCommand(ICommand? command)
    {
        _editInStudioCommand = command;
        foreach (var card in _allCards)
        {
            card.EditInStudioCommand = command;
        }
    }

    private void OnSelectionChanged(StudioLibraryEntryViewModel? entry)
    {
        foreach (var card in _allCards)
        {
            card.IsSelected = ReferenceEquals(card.Entry, entry);
        }

        OnPropertyChanged(nameof(SelectedEntry));
        OnPropertyChanged(nameof(HasSelection));
    }

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        foreach (var filter in Filters)
        {
            filter.RefreshLabel();
        }
    }

    protected override void OnDisposing()
    {
        _browser.VisibleEntries.CollectionChanged -= OnVisibleEntriesChanged;
        _browser.PropertyChanged                  -= OnBrowserChanged;
        _browser.SelectionChanged                 -= OnSelectionChanged;
        _localization.CultureChanged              -= OnCultureChanged;
    }
}

public sealed class GalleryTemplateFilterViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;
    private          bool                 _isSelected;

    internal GalleryTemplateFilterViewModel(TemplateCategory? category, ILocalizationService localization,
        Action<GalleryTemplateFilterViewModel> select, bool mine = false)
    {
        Category      = category;
        IsMine        = mine;
        _localization = localization;
        SelectCommand = new RelayCommand(() => select(this));
    }

    /// <summary>The filtered category, or null for every category.</summary>
    public TemplateCategory? Category
    {
        get;
    }

    /// <summary>Shows only the user's own templates (everything not built in, copies included).</summary>
    public bool IsMine
    {
        get;
    }

    public RelayCommand SelectCommand
    {
        get;
    }

    public string Label => IsMine
        ? _localization.Get("Gallery_FilterMine", "Mine")
        : Category is { } category
            ? _localization.Get("Gallery_Filter" + category, category.ToString())
            : _localization.Get("Library_All", "All");

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }

    internal void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

public sealed class GalleryTemplateCardViewModel : ViewModelBase
{
    private bool      _isSelected;
    private ICommand? _editInStudioCommand;

    internal GalleryTemplateCardViewModel(StudioLibraryEntryViewModel entry,
        Action<StudioLibraryEntryViewModel> selectTemplate, bool isSelected, ICommand? editInStudioCommand)
    {
        Entry                = entry;
        _isSelected          = isSelected;
        _editInStudioCommand = editInStudioCommand;
        SelectCommand        = new RelayCommand(() => selectTemplate(Entry));
    }

    public StudioLibraryEntryViewModel Entry
    {
        get;
    }

    public RelayCommand SelectCommand
    {
        get;
    }

    public ICommand? EditInStudioCommand
    {
        get => _editInStudioCommand;
        internal set => SetProperty(ref _editInStudioCommand, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}
