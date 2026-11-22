using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Studio;

namespace Parergon.App.ViewModels;

/// <summary>One rectangle of a starting layout's small picture, on a 64 × 44 tile: the photo, a bar or border, or an overlay.</summary>
public sealed record StudioStarterShape(double X, double Y, double Width, double Height, string Kind)
{
    public bool IsPhoto   => Kind == "photo";
    public bool IsOverlay => Kind == "overlay";
}

/// <summary>A starting layout offered for a new template, named like the template category it belongs to.</summary>
public sealed record StudioStarterOption(
    string Key,
    string Label,
    string Description,
    IReadOnlyList<StudioStarterShape> Shapes,
    RelayCommand Command);

/// <summary>
/// A new template starts from one of five layouts: a bar under the photo, a bar beside it, text over it, a plain
/// border, or a combination. Adding an object asks for its name straight away.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private IReadOnlyList<StudioStarterOption>? _starterOptions;

    /// <summary>Raised after an object is added, so its name can be typed straight away.</summary>
    public event Action? NameFocusRequested;

    public IReadOnlyList<StudioStarterOption> StarterOptions => _starterOptions ??=
    [
        .. StudioStarterLayouts.All.Select(starter =>
            new StudioStarterOption(starter.Key, Text("Gallery_Filter" + starter.Category, starter.Category.ToString()),
                Text("Studio_Starter_" + starter.Category, ""), Shapes(starter.Category),
                new RelayCommand(() => BeginNew(starter.Key), () => CanChangeDraft)))
    ];

    private static IReadOnlyList<StudioStarterShape> Shapes(TemplateCategory category) => category switch
    {
        TemplateCategory.Horizontal => [new(6, 4, 52, 27, "photo"), new(6, 31, 52, 9, "bar")],
        TemplateCategory.Vertical => [new(4, 6, 40, 32, "photo"), new(44, 6, 16, 32, "bar")],
        TemplateCategory.Overlay => [new(4, 4, 56, 36, "photo"), new(40, 30, 15, 5, "overlay")],
        TemplateCategory.Frame => [new(4, 4, 56, 36, "bar"), new(10, 10, 44, 24, "photo")],
        _ => [new(4, 2, 56, 40, "bar"), new(9, 6, 46, 24, "photo"), new(38, 24, 13, 3, "overlay")],
    };

    private void RequestNameFocus() => NameFocusRequested?.Invoke();
}
