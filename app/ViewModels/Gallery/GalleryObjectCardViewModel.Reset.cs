using CommunityToolkit.Mvvm.Input;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryObjectCardViewModel
{
    private readonly Func<IReadOnlyList<GalleryFieldEditorViewModel>, Task>? _resetAppearance;
    private readonly Func<bool>?                                             _canResetAppearance;

    public AsyncRelayCommand ResetAppearanceCommand
    {
        get;
    }

    private IReadOnlyList<GalleryFieldEditorViewModel> AppearanceResetFields => Fields.Where(editor => editor.IsEditable
        && editor.Field.Rule.Property.StartsWith("text.", StringComparison.Ordinal) && !editor.IsTextContent).ToArray();

    private bool CanResetAppearance() => _resetAppearance is not null && AppearanceResetFields.Count != 0
                                                                      && (_canResetAppearance?.Invoke() ?? true);

    private Task ResetAppearanceAsync() =>
        !CanResetAppearance() ? Task.CompletedTask : _resetAppearance!(AppearanceResetFields);

    internal void RefreshAppearanceResetCommand()
    {
        ResetAppearanceCommand.NotifyCanExecuteChanged();
        ResetObjectCommand.NotifyCanExecuteChanged();
        foreach (var row in _rows)
        {
            row.RefreshAppearanceResetCommand();
        }
    }
}
