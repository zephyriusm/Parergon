using System.ComponentModel;
using Avalonia.Controls;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 底部状态栏点击展开的画幅比例详情弹层卡片：支持 du / mix / px 三档单位实时切换与滑动条悬停查表（只读）。
/// </summary>
public partial class AspectRatioDetailCardView : UserControl
{
    private AspectRatioStatusPresentation? _subscribedPresentation;
    private AspectRatioHoverProbe?         _lastProbe;

    public AspectRatioDetailCardView()
    {
        InitializeComponent();
        DataContextChanged += OnDetailDataContextChanged;
    }

    internal AspectRatioRulerControl RulerControl => AspectFlyoutRuler;

    internal RadicalTextBlock HoverReadoutControl => AspectFlyoutHoverReadout;

    private void OnDetailDataContextChanged(object? sender, EventArgs e)
    {
        if (_subscribedPresentation is not null)
        {
            _subscribedPresentation.PropertyChanged -= OnPresentationPropertyChanged;
        }

        _subscribedPresentation = DataContext as AspectRatioStatusPresentation;
        if (_subscribedPresentation is not null)
        {
            _subscribedPresentation.PropertyChanged += OnPresentationPropertyChanged;
        }

        ApplyHoverReadout(null);
    }

    private void OnPresentationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AspectRatioStatusPresentation.DisplayMode) && _lastProbe is not null)
        {
            ApplyHoverReadout(_lastProbe);
        }
    }

    private void OnRulerHoverProbeChanged(object? sender, AspectRatioHoverProbe? probe) =>
        ApplyHoverReadout(probe);

    private void ApplyHoverReadout(AspectRatioHoverProbe? probe)
    {
        _lastProbe = probe;
        if (probe is not null && DataContext is AspectRatioStatusPresentation presentation)
        {
            AspectFlyoutHoverReadout.Text = presentation.FormatHoverReadout(
                probe.Ratio,
                probe.SnappedStandard,
                probe.WidthDeltaPixels,
                probe.HeightDeltaPixels);
            AspectFlyoutHoverReadout.IsVisible  = true;
            AspectFlyoutDirectionHint.IsVisible = false;
            return;
        }

        AspectFlyoutHoverReadout.Text      = "";
        AspectFlyoutHoverReadout.IsVisible = false;
        AspectFlyoutDirectionHint.IsVisible = DataContext is AspectRatioStatusPresentation current
                                              && current.HasRulerDirectionHint;
    }
}
