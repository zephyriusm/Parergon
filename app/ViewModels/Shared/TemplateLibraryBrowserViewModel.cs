using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.ViewModels.Shared;

public sealed class TemplateLibraryFilterOption(string key, string label) : ViewModelBase
{
    private string _label = label;

    public string Key
    {
        get;
    } = key;

    public string Label => _label;
    internal void SetLabel(string value) => SetProperty(ref _label, value, nameof(Label));
    public override string ToString() => Label;
}

/// <summary>Shared collection browsing for Gallery and Studio; published identities remain independent.</summary>
public sealed class TemplateLibraryBrowserViewModel : DisposableViewModelBase
{
    private readonly ObservableCollection<StudioLibraryEntryViewModel> _entries;
    private readonly ILocalizationService                              _localization;
    private          StudioLibraryEntryViewModel[]                     _tracked    = [];
    private          string                                            _searchText = "";
    private          TemplateLibraryFilterOption                       _selectedCategory;
    private          TemplateLibraryFilterOption                       _selectedFrameCategory;
    private          TemplateLibraryFilterOption                       _selectedSource;
    private          StudioLibraryEntryViewModel?                      _selectedEntry;

    public TemplateLibraryBrowserViewModel(ObservableCollection<StudioLibraryEntryViewModel> entries,
        ILocalizationService localization)
    {
        _entries      = entries;
        _localization = localization;
        CategoryOptions =
        [
            new("all", Text("Library_All", "All")), new("frame", "Frame"), new("overlay", "Overlay"),
            new("composite", "Composite")
        ];
        FrameCategoryOptions =
        [
            new("all", Text("Library_AllFrames", "All Frame templates")),
            new("frame", Text("Library_BorderOnly", "Border only")), new("horizontal", "Horizontal"),
            new("vertical", "Vertical")
        ];
        SourceOptions =
        [
            new("all", Text("Library_All", "All")), new("builtin", Text("Library_BuiltIn", "Built-in")),
            new("user", Text("Library_User", "User"))
        ];
        _selectedCategory            =  CategoryOptions[0];
        _selectedFrameCategory       =  FrameCategoryOptions[0];
        _selectedSource              =  SourceOptions[0];
        _entries.CollectionChanged   += OnEntriesChanged;
        _localization.CultureChanged += OnCultureChanged;
        Refresh();
    }

    public IReadOnlyList<TemplateLibraryFilterOption> CategoryOptions
    {
        get;
    }

    public IReadOnlyList<TemplateLibraryFilterOption> FrameCategoryOptions
    {
        get;
    }

    public IReadOnlyList<TemplateLibraryFilterOption> SourceOptions
    {
        get;
    }

    public ObservableCollection<StudioLibraryEntryViewModel> VisibleEntries
    {
        get;
    } = [];

    public bool ShowFrameCategories => SelectedCategory.Key == "frame";
    public bool IsEmpty             => VisibleEntries.Count == 0;

    public string CountLabel => string.Format(_localization.Culture,
        Text("Library_ResultCount", "{0} of {1} templates"), VisibleEntries.Count, _entries.Count);

    public event Action<StudioLibraryEntryViewModel?>? SelectionChanged;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
            {
                Refresh();
            }
        }
    }

    public TemplateLibraryFilterOption SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (value is null || !SetProperty(ref _selectedCategory, value))
            {
                return;
            }

            OnPropertyChanged(nameof(ShowFrameCategories));
            Refresh();
        }
    }

    public TemplateLibraryFilterOption SelectedFrameCategory
    {
        get => _selectedFrameCategory;
        set
        {
            if (value is not null && SetProperty(ref _selectedFrameCategory, value))
            {
                Refresh();
            }
        }
    }

    public TemplateLibraryFilterOption SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value is not null && SetProperty(ref _selectedSource, value))
            {
                Refresh();
            }
        }
    }

    public StudioLibraryEntryViewModel? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (value is not null && !VisibleEntries.Contains(value))
            {
                return;
            }

            if (SetProperty(ref _selectedEntry, value))
            {
                SelectionChanged?.Invoke(value);
            }
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        foreach (var removed in _tracked.Where(entry => !_entries.Contains(entry)))
        {
            removed.Dispose();
        }

        _tracked = _entries.ToArray();
        var selectedId = SelectedEntry?.TemplateId;
        var terms = SearchText.Split((char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var visible = _entries.Where(entry => MatchesCategory(entry.Category)
                                              && (SelectedSource.Key == "all" ||
                                                  entry.IsUserTemplate == (SelectedSource.Key == "user"))
                                              && terms.All(term =>
                                                  entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                                                  || entry.Description.Contains(term,
                                                      StringComparison.OrdinalIgnoreCase)
                                                  || entry.Document.Tags.Any(tag =>
                                                      tag.Contains(term, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(entry => entry.IsUserTemplate).ThenBy(entry => entry.Name,
                StringComparer.Create(_localization.Culture, ignoreCase: true))
            .ThenBy(entry => entry.TemplateId, StringComparer.Ordinal).ToArray();
        VisibleEntries.Clear();
        foreach (var entry in visible)
        {
            VisibleEntries.Add(entry);
        }

        SelectedEntry = visible.FirstOrDefault(entry => entry.TemplateId == selectedId) ?? visible.FirstOrDefault();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountLabel));
    }

    private bool MatchesCategory(TemplateCategory category) => SelectedCategory.Key switch
    {
        "frame" => SelectedFrameCategory.Key switch
        {
            "horizontal" => category == TemplateCategory.Horizontal,
            "vertical" => category == TemplateCategory.Vertical,
            "frame" => category == TemplateCategory.Frame,
            _ => TemplateCategoryClassifier.IsFrame(category),
        },
        "overlay" => category == TemplateCategory.Overlay,
        "composite" => category == TemplateCategory.Composite,
        _ => true,
    };

    private string Text(string key, string fallback) => _localization.Get(key, fallback);

    private void OnCultureChanged(object? sender, EventArgs e)
    {
        // Retain option identities so a two-way ComboBox selection cannot be cleared during localization.
        CategoryOptions[0].SetLabel(Text("Library_All", "All"));
        FrameCategoryOptions[0].SetLabel(Text("Library_AllFrames", "All Frame templates"));
        FrameCategoryOptions[1].SetLabel(Text("Library_BorderOnly", "Border only"));
        SourceOptions[0].SetLabel(Text("Library_All", "All"));
        SourceOptions[1].SetLabel(Text("Library_BuiltIn", "Built-in"));
        SourceOptions[2].SetLabel(Text("Library_User", "User"));
        Refresh();
    }

    protected override void OnDisposing()
    {
        _entries.CollectionChanged   -= OnEntriesChanged;
        _localization.CultureChanged -= OnCultureChanged;
        foreach (var entry in _tracked)
        {
            entry.Dispose();
        }

        _tracked = [];
    }
}
