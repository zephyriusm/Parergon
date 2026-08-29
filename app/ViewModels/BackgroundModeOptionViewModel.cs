using CommunityToolkit.Mvvm.Input;
using Watermark.App.Models.Templates;
using Watermark.App.Services.Localization;

namespace Watermark.App.ViewModels;

public sealed class BackgroundModeOptionViewModel : ViewModelBase {
    private readonly Action<BackgroundMode> _submit;
    private readonly ILocalizationService _localizationService;
    private bool _isSelected;

    public BackgroundModeOptionViewModel(
        BackgroundMode value,
        bool isSelected,
        bool isEnabled,
        Action<BackgroundMode> submit,
        ILocalizationService? localizationService = null) {
        Value = value;
        _isSelected = isSelected;
        IsEnabled = isEnabled;
        _submit = submit ?? throw new ArgumentNullException(nameof(submit));
        _localizationService = localizationService ?? LocalizationService.English;
        SelectCommand = new RelayCommand(Submit);
    }

    public BackgroundMode Value { get; }

    public string Label => LocalizedDisplayNames.BackgroundMode(_localizationService, Value);

    public bool IsSelected {
        get => _isSelected;
        private set => SetProperty(ref _isSelected, value);
    }

    public bool IsEnabled { get; }

    public RelayCommand SelectCommand { get; }

    public void SetSelected(bool isSelected) {
        IsSelected = isSelected;
    }

    public void RefreshLocalization() {
        OnPropertyChanged(nameof(Label));
    }

    private void Submit() {
        if (IsEnabled) {
            _submit(Value);
        }
    }
}
