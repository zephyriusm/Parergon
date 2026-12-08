using Avalonia.Controls;
using Avalonia.Interactivity;
using Parergon.App.Models.Diagnostics;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 状态栏诊断详情弹层卡片：支持全文自由选中与一键复制完整排障报告。
/// </summary>
public partial class DiagnosticDetailCardView : UserControl
{
    public DiagnosticDetailCardView()
    {
        InitializeComponent();
    }

    public event EventHandler<DiagnosticEntry>? CopyRequested;

    public Button CopyButton => DiagnosticFlyoutCopyButton;

    private void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DiagnosticEntry entry)
        {
            CopyRequested?.Invoke(this, entry);
        }
    }
}
