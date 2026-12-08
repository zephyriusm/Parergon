using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Parergon.App.Views.Controls;

/// <summary>
/// 通用“显露自动滚入视口”附加行为：当挂载控件在同一上下文（默认 <see cref="StyledElement.DataContext"/>，
/// 可通过 <see cref="ScopeProperty"/> 覆写）内从隐藏变为可见时，自动将其滚入最近祖先 <see cref="ScrollViewer"/>
/// 的可视区域，避免底部动态弹出的设置项被视口裁切；切换上下文导致的初始可见不会误触发滚动。
/// </summary>
public sealed class RevealIntoViewBehavior : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<RevealIntoViewBehavior, Control, bool>("IsEnabled");

    /// <summary>滚入视口时在目标控件底部额外保留的呼吸留白（DIP）。</summary>
    public static readonly AttachedProperty<double> BottomPaddingProperty =
        AvaloniaProperty.RegisterAttached<RevealIntoViewBehavior, Control, double>("BottomPadding", 14);

    /// <summary>可选上下文作用域；设置后优先于 <see cref="StyledElement.DataContext"/> 判定是否发生上下文切换。</summary>
    public static readonly AttachedProperty<object?> ScopeProperty =
        AvaloniaProperty.RegisterAttached<RevealIntoViewBehavior, Control, object?>("Scope");

    private static readonly ConditionalWeakTable<Control, RevealState> States = new();

    static RevealIntoViewBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>(OnIsEnabledChanged);
        ScopeProperty.Changed.AddClassHandler<Control>(OnScopeChanged);
    }

    public static bool GetIsEnabled(Control control) => control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control control, bool value) => control.SetValue(IsEnabledProperty, value);

    public static double GetBottomPadding(Control control) => control.GetValue(BottomPaddingProperty);

    public static void SetBottomPadding(Control control, double value) => control.SetValue(BottomPaddingProperty, value);

    public static object? GetScope(Control control) => control.GetValue(ScopeProperty);

    public static void SetScope(Control control, object? value) => control.SetValue(ScopeProperty, value);

    private static void OnIsEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            Attach(control);
        }
        else
        {
            Detach(control);
        }
    }

    private static void OnScopeChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        if (GetIsEnabled(control) && States.TryGetValue(control, out var state))
        {
            ResetContext(control, state);
        }
    }

    private static void Attach(Control control)
    {
        var state = States.GetOrCreateValue(control);
        if (state.Attached)
        {
            return;
        }

        state.Attached                    = true;
        control.AttachedToVisualTree     += OnAttachedToVisualTree;
        control.DetachedFromVisualTree   += OnDetachedFromVisualTree;
        control.DataContextChanged       += OnDataContextChanged;
        control.PropertyChanged          += OnControlPropertyChanged;
        if (control.IsAttachedToVisualTree())
        {
            ResetContext(control, state);
        }
    }

    private static void Detach(Control control)
    {
        if (!States.TryGetValue(control, out var state) || !state.Attached)
        {
            return;
        }

        state.Attached                    = false;
        state.Armed                       = false;
        state.WasHiddenInCurrentScope     = false;
        state.ContextVersion++;
        state.RevealVersion++;
        control.AttachedToVisualTree     -= OnAttachedToVisualTree;
        control.DetachedFromVisualTree   -= OnDetachedFromVisualTree;
        control.DataContextChanged       -= OnDataContextChanged;
        control.PropertyChanged          -= OnControlPropertyChanged;
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control && States.TryGetValue(control, out var state))
        {
            ResetContext(control, state);
        }
    }

    private static void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control && States.TryGetValue(control, out var state))
        {
            state.Armed                   = false;
            state.WasHiddenInCurrentScope = false;
            state.ContextVersion++;
            state.RevealVersion++;
        }
    }

    private static void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is Control control && States.TryGetValue(control, out var state)
            && !control.IsSet(ScopeProperty))
        {
            ResetContext(control, state);
        }
    }

    private static void OnControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Visual.IsVisibleProperty
            || sender is not Control control
            || !States.TryGetValue(control, out var state)
            || !state.Attached
            || !control.IsAttachedToVisualTree())
        {
            return;
        }

        var isVisible = control.IsVisible;
        if (!state.Armed)
        {
            return;
        }

        if (!isVisible)
        {
            state.WasHiddenInCurrentScope = true;
            state.RevealVersion++;
            return;
        }

        if (!state.WasHiddenInCurrentScope)
        {
            return;
        }

        state.WasHiddenInCurrentScope = false;
        ScheduleReveal(control, state);
    }

    private static void ResetContext(Control control, RevealState state)
    {
        state.Armed                   = false;
        state.WasHiddenInCurrentScope = false;
        state.RevealVersion++;
        var version = ++state.ContextVersion;
        // 等待本帧 DataContext 驱动的可见性绑定落定后再武装，避免切换对象时误触发滚动。
        Dispatcher.UIThread.Post(() =>
        {
            if (!state.Attached || state.ContextVersion != version || !control.IsAttachedToVisualTree())
            {
                return;
            }

            state.Armed                   = true;
            state.WasHiddenInCurrentScope = !control.IsVisible;
        }, DispatcherPriority.Loaded);
    }

    private static void ScheduleReveal(Control control, RevealState state)
    {
        var revealVersion  = ++state.RevealVersion;
        var contextVersion = state.ContextVersion;
        // 延后到 Loaded 优先级，确保新显露控件完成 Measure/Arrange 且 ScrollViewer.Extent 已更新。
        Dispatcher.UIThread.Post(() =>
        {
            if (!state.Attached
                || state.RevealVersion != revealVersion
                || state.ContextVersion != contextVersion
                || !control.IsAttachedToVisualTree()
                || !control.IsEffectivelyVisible)
            {
                return;
            }

            ScrollIntoAncestorViewport(control, Math.Max(0, GetBottomPadding(control)));
        }, DispatcherPriority.Loaded);
    }

    private static void ScrollIntoAncestorViewport(Control control, double bottomPadding)
    {
        if (control.FindAncestorOfType<ScrollViewer>() is not { } scrollViewer)
        {
            control.BringIntoView();
            return;
        }

        if (control.Bounds.Height <= 0 || scrollViewer.Viewport.Height <= 0)
        {
            return;
        }

        var topPoint    = control.TranslatePoint(new Point(0, 0), scrollViewer);
        var bottomPoint = control.TranslatePoint(new Point(0, control.Bounds.Height + bottomPadding), scrollViewer);
        if (topPoint is null || bottomPoint is null)
        {
            control.BringIntoView();
            return;
        }

        var currentY = scrollViewer.Offset.Y;
        var maxY     = scrollViewer.ScrollBarMaximum.Y;
        if (maxY <= 0)
        {
            return;
        }

        var targetY = currentY;
        if (bottomPoint.Value.Y > scrollViewer.Viewport.Height)
        {
            targetY = currentY + (bottomPoint.Value.Y - scrollViewer.Viewport.Height);
        }
        else if (topPoint.Value.Y < 0)
        {
            targetY = currentY + topPoint.Value.Y;
        }

        targetY = Math.Clamp(targetY, 0, maxY);
        if (Math.Abs(targetY - currentY) > 0.5)
        {
            scrollViewer.Offset = new Vector(scrollViewer.Offset.X, targetY);
        }
    }

    private sealed class RevealState
    {
        public bool Attached;
        public bool Armed;
        public bool WasHiddenInCurrentScope;
        public int  ContextVersion;
        public int  RevealVersion;
    }
}
