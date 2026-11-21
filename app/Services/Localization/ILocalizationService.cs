using System.ComponentModel;
using System.Globalization;

namespace Parergon.App.Services.Localization;

public interface ILocalizationService : INotifyPropertyChanged
{
    event EventHandler? CultureChanged;

    CultureInfo Culture
    {
        get;
    }

    bool IsChinese
    {
        get;
    }

    bool IsEnglish
    {
        get;
    }

    string Get(string key);

    string Get(string key, string fallback);

    string Format(string key, params object?[] arguments);

    void Initialize();

    void SetCulture(string cultureName);
}
