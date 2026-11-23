using Avalonia.Controls;

namespace Parergon.App.Views;

public partial class StudioOutlinePaneView : UserControl
{
    public StudioOutlinePaneView()
    {
        InitializeComponent();
    }

    internal TreeView StructureTree => StudioStructureTree;
}
