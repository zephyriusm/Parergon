using Avalonia;
using Avalonia.Controls;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.Views.Shell;

/// <summary>
/// 底部状态栏中间画幅比例对比视图（Gallery 与 Studio 复用）。
/// </summary>
public partial class AspectRatioStatusBarView : UserControl
{
    public static readonly StyledProperty<AspectRatioStatusPresentation?> StatusProperty =
        AvaloniaProperty.Register<AspectRatioStatusBarView, AspectRatioStatusPresentation?>(nameof(Status));

    public AspectRatioStatusBarView()
    {
        InitializeComponent();
    }

    public AspectRatioStatusPresentation? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>供自动化测试检查点击触发与弹层状态。</summary>
    internal Button TriggerButton => AspectTriggerButton;

    /// <summary>供自动化测试断言响应式降级层级与单侧保留逻辑。</summary>
    internal AspectRatioResponsivePanel ResponsivePanel => AspectResponsivePanel;
}
