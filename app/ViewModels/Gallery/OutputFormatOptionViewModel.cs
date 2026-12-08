using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Exporting;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

public sealed class OutputFormatOptionViewModel : ViewModelBase
{
    private readonly Action<OutputFormatMode> _select;
    private readonly ILocalizationService     _localizationService;
    private          bool                     _isSelected;

    public OutputFormatOptionViewModel(
        OutputFormatMode value,
        bool isSelected,
        Action<OutputFormatMode> select,
        ILocalizationService localizationService)
    {
        Value                = value;
        _isSelected          = isSelected;
        _select              = select ?? throw new ArgumentNullException(nameof(select));
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
        SelectCommand        = new RelayCommand(Select);
    }

    public bool IsSelected
    {
        get => _isSelected;
        private set => SetProperty(ref _isSelected, value);
    }

    public string Label => Value switch
    {
        OutputFormatMode.Auto => _localizationService.Get("Output_FormatAuto", "Auto"),
        OutputFormatMode.Jpeg => "JPEG",
        OutputFormatMode.Png => "PNG",
        _ => Value.ToString(),
    };

    public RelayCommand SelectCommand
    {
        get;
    }

    public OutputFormatMode Value
    {
        get;
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(Label));
    }

    public void SetSelected(bool isSelected)
    {
        IsSelected = isSelected;
    }

    private void Select()
    {
        _select(Value);
    }
}
