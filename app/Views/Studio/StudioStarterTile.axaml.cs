using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Parergon.App.ViewModels.Studio;

namespace Parergon.App.Views.Studio;

public partial class StudioStarterTile : UserControl
{
    public StudioStarterTile()
    {
        InitializeComponent();
    }

    /// <summary>Shows the small picture drawn for the starter's layout, keyed "Starter.&lt;key&gt;".</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Illustration.Template = DataContext is StudioStarterOption option
                                && this.TryFindResource("Starter." + option.Key, out var template)
            ? template as IControlTemplate
            : null;
    }
}
