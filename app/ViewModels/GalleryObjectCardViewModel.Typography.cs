using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryObjectCardViewModel {
    private ContainerOutputContext? _fontSizeOutputContext;

    public bool CanEditFontSize => FontSizeField?.IsEditable == true && _fontSizeOutputContext?.OutputPpi is > 0;

    public string FontSizeText {
        get => FontSizeField is { } editor && _fontSizeOutputContext is { } context
            ? editor.GetFontSizePointsText(context, EffectiveObject("text.fontSize") as DesignFontSize) : "";
        set {
            if (!CanEditFontSize || _fontSizeOutputContext is not { } context || FontSizeField is not { } editor) return;
            editor.SetFontSizePointsText(value, context);
        }
    }

    internal void SetOutputContext(ContainerOutputContext? context) {
        _fontSizeOutputContext = context;
        OnPropertyChanged(nameof(CanEditFontSize));
        OnPropertyChanged(nameof(FontSizeText));
    }
}
