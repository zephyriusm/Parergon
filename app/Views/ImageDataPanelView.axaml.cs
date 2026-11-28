using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Parergon.App.Models.Images;
using Parergon.App.ViewModels;

namespace Parergon.App.Views;

/// <summary>可复用的照片信息查看、单张/批量 EXIF 编辑与恢复原图面板。</summary>
public partial class ImageDataPanelView : UserControl
{
    private static readonly TimeSpan ImageDataCopyStatusDuration = TimeSpan.FromMilliseconds(1500);

    private readonly DispatcherTimer _copyStatusTimer;

    public ImageDataPanelView()
    {
        InitializeComponent();
        _copyStatusTimer      =  new DispatcherTimer { Interval = ImageDataCopyStatusDuration };
        _copyStatusTimer.Tick += OnCopyStatusTimerTick;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _copyStatusTimer.Stop();
        ImageDataCopyStatus.IsVisible = false;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible && _copyStatusTimer is not null)
        {
            _copyStatusTimer.Stop();
            ImageDataCopyStatus.IsVisible = false;
        }
    }

    private async void OnImageDataCopyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ImageDataViewModel { CanCopy: true } viewModel)
        {
            await TryCopyImageDataAsync(viewModel.ClipboardText);
        }

        e.Handled = true;
    }

    private async void OnImageDataValueDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: ImageDataField field })
        {
            return;
        }

        if (await TryCopyImageDataAsync(field.Value))
        {
            e.Handled = true;
        }
    }

    private async Task<bool> TryCopyImageDataAsync(string text)
    {
        if (string.IsNullOrEmpty(text) || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return false;
        }

        try
        {
            await clipboard.SetValueAsync(DataFormat.Text, text);
            ShowCopiedStatus();
            return true;
        }
        catch (Exception exception)
        {
            Trace.WriteLine($"Image Data clipboard copy failed: {exception}");
            return false;
        }
    }

    private void ShowCopiedStatus()
    {
        _copyStatusTimer.Stop();
        ImageDataCopyStatus.IsVisible = true;
        _copyStatusTimer.Start();
    }

    private void OnCopyStatusTimerTick(object? sender, EventArgs e)
    {
        _copyStatusTimer.Stop();
        ImageDataCopyStatus.IsVisible = false;
    }
}
