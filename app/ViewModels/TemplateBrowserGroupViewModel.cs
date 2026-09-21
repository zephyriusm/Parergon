using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

public sealed class TemplateBrowserGroupViewModel : ObservableObject {
    private readonly ILocalizationService _localization;
    private readonly string _fallbackName;
    private bool _isExpanded;
    private string _name = string.Empty;

    internal TemplateBrowserGroupViewModel(
        string presetId,
        string fallbackName,
        TemplateBrowserEntryViewModel? preset,
        ILocalizationService localization) {
        PresetId = presetId;
        Preset = preset;
        _fallbackName = fallbackName;
        _localization = localization;
        ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded, () => HasChildren);
        Children.CollectionChanged += (_, _) => RefreshState();
        RefreshLocalization();
    }

    public string PresetId { get; }
    public TemplateBrowserEntryViewModel? Preset { get; }
    public bool HasPreset => Preset is not null;
    public string Name { get => _name; private set => SetProperty(ref _name, value); }
    public ObservableCollection<TemplateBrowserEntryViewModel> Children { get; } = [];
    public bool HasChildren => Children.Count != 0;
    public int ChildrenCount => Children.Count;
    public bool HasSelectedChild => Children.Any(child => child.IsSelected);
    public bool IsExpanded {
        get => _isExpanded;
        set {
            if (SetProperty(ref _isExpanded, value)) {
                OnPropertyChanged(nameof(ExpandGlyph));
            }
        }
    }
    public string ExpandGlyph => IsExpanded ? "▾" : "▸";
    public RelayCommand ToggleExpandedCommand { get; }

    internal void RefreshState() {
        OnPropertyChanged(nameof(HasChildren));
        OnPropertyChanged(nameof(ChildrenCount));
        OnPropertyChanged(nameof(HasSelectedChild));
        ToggleExpandedCommand.NotifyCanExecuteChanged();
    }

    internal void RefreshLocalization() {
        Preset?.RefreshLocalization();
        Name = Preset?.Name ?? LocalizedDisplayNames.Template(_localization, PresetId, _fallbackName);
        foreach (var child in Children) {
            child.RefreshLocalization();
        }
    }
}
