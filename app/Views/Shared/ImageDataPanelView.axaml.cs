using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Images;
using Parergon.App.ViewModels.Shared;

namespace Parergon.App.Views.Shared;

/// <summary>可复用的照片信息查看、单张/批量 EXIF 编辑与恢复原图面板。</summary>
public partial class ImageDataPanelView : UserControl
{
    private static readonly TimeSpan ImageDataCopyStatusDuration = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan LensMakeCollapseDelay       = TimeSpan.FromMilliseconds(150);

    private readonly DispatcherTimer _copyStatusTimer;
    private readonly DispatcherTimer _lensMakeCollapseTimer;

    public ImageDataPanelView()
    {
        InitializeComponent();
        _copyStatusTimer      =  new DispatcherTimer { Interval = ImageDataCopyStatusDuration };
        _copyStatusTimer.Tick += OnCopyStatusTimerTick;

        _lensMakeCollapseTimer      =  new DispatcherTimer { Interval = LensMakeCollapseDelay };
        _lensMakeCollapseTimer.Tick += OnLensMakeCollapseTimerTick;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _copyStatusTimer.Stop();
        _lensMakeCollapseTimer.Stop();
        ImageDataCopyStatus.IsVisible = false;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible)
        {
            _copyStatusTimer?.Stop();
            _lensMakeCollapseTimer?.Stop();
            if (ImageDataCopyStatus is not null)
            {
                ImageDataCopyStatus.IsVisible = false;
            }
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

    private void OnAddLensMakeClick(object? sender, RoutedEventArgs e)
    {
        _lensMakeCollapseTimer.Stop();
        if (DataContext is ImageDataViewModel { Draft: { } draft })
        {
            draft.ExpandLensMakeCommand.Execute(null);
            Dispatcher.UIThread.Post(() => ImageDataLensMakeInput.Focus(), DispatcherPriority.Input);
        }

        e.Handled = true;
    }

    private void OnLensMakeRowGotFocus(object? sender, FocusChangedEventArgs e)
    {
        _lensMakeCollapseTimer.Stop();
    }

    private void OnLensMakeRowLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (DataContext is ImageDataViewModel { Draft: { IsLensMakeCleared: false } draft }
            && string.IsNullOrWhiteSpace(draft.LensMakeText))
        {
            _lensMakeCollapseTimer.Stop();
            _lensMakeCollapseTimer.Start();
        }
    }

    private void OnLensMakeCollapseTimerTick(object? sender, EventArgs e)
    {
        _lensMakeCollapseTimer.Stop();
        if (!ImageDataLensMakeRow.IsKeyboardFocusWithin && DataContext is ImageDataViewModel { Draft: { } draft })
        {
            draft.TryAutoCollapseLensMake();
        }
    }

    private void OnLensModelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }

    private void OnInputShellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || sender is not Control container)
        {
            return;
        }

        if (e.Source is Control source && (source is Button or TextBox
                                           || source.GetVisualAncestors().Any(v => v is Button or TextBox)))
        {
            return;
        }

        var textBox = container.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(tb => tb.IsVisible && tb.IsEnabled);
        if (textBox is not null && !textBox.IsFocused)
        {
            textBox.Focus();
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
