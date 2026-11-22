using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        DataContext =  new AboutViewModel();
        Opened      += (_, _) => CloseButton.Focus();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnTitlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
