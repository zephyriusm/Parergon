using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// A starting layout offered for a new template, named like the template category it belongs to. Its small picture
/// is drawn by the view from <see cref="Key"/>.
/// </summary>
public sealed record StudioStarterOption(
    string Key,
    TemplateCategory Category,
    string Label,
    string Description,
    RelayCommand Command);

/// <summary>
/// A new template starts from one of five layouts: a bar under the photo, a bar beside it, text over it, a
/// combination, or a plain border. Adding an object asks for its name straight away.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private IReadOnlyList<StudioStarterOption>? _starterOptions;

    /// <summary>Raised after an object is added, so its name can be typed straight away.</summary>
    public event Action? NameFocusRequested;

    public IReadOnlyList<StudioStarterOption> StarterOptions => _starterOptions ??=
    [
        .. StudioStarterLayouts.All.Select(starter =>
            new StudioStarterOption(starter.Key, starter.Category,
                Text("Gallery_Filter" + starter.Category, starter.Category.ToString()),
                Text("Studio_Starter_" + starter.Category, ""),
                new RelayCommand(() => BeginNew(starter.Key), () => CanChangeDraft)))
    ];

    private void RefreshStarterOptionsLocalization()
    {
        if (_starterOptions is null)
        {
            return;
        }

        _starterOptions = null;
        OnPropertyChanged(nameof(StarterOptions));
    }

    private void RequestNameFocus() => NameFocusRequested?.Invoke();
}
