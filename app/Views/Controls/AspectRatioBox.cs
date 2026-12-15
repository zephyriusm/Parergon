using Avalonia;
using Avalonia.Controls;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 固定宽高比布局容器：优先根据可用宽度按 <see cref="AspectRatio"/>（宽 / 高）推导高度，
/// 在宽度自适应的场景（如多列网格卡片）中保持子元素比例稳定。
/// </summary>
public sealed class AspectRatioBox : Decorator
{
    public static readonly StyledProperty<double> AspectRatioProperty =
        AvaloniaProperty.Register<AspectRatioBox, double>(nameof(AspectRatio), 1.5d);

    static AspectRatioBox() => AffectsMeasure<AspectRatioBox>(AspectRatioProperty);

    /// <summary>目标宽高比（宽 / 高），默认 1.5（3:2）。</summary>
    public double AspectRatio
    {
        get => GetValue(AspectRatioProperty);
        set => SetValue(AspectRatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var ratio = AspectRatio;
        if (!double.IsFinite(ratio) || ratio <= 0d)
        {
            return base.MeasureOverride(availableSize);
        }

        Size targetSize;
        if (double.IsFinite(availableSize.Width))
        {
            var width  = Math.Max(0d, availableSize.Width);
            var height = width / ratio;
            if (double.IsFinite(availableSize.Height) && height > availableSize.Height)
            {
                height = Math.Max(0d, availableSize.Height);
                width  = height * ratio;
            }

            targetSize = new Size(width, height);
        }
        else if (double.IsFinite(availableSize.Height))
        {
            var height = Math.Max(0d, availableSize.Height);
            targetSize = new Size(height * ratio, height);
        }
        else
        {
            var natural = base.MeasureOverride(availableSize);
            return natural;
        }

        Child?.Measure(targetSize);
        return targetSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
