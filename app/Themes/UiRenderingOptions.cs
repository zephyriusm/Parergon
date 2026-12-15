using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;

namespace Parergon.App.Themes;

/// <summary>为顶层窗口、弹层及界面文本控件提供统一的字体渲染与自适应抗锯齿策略。</summary>
public sealed class UiRenderingOptions : AvaloniaObject
{
    private const double ClearTypeMaxScaling = 1.25d;

    private static readonly FontFeatureCollection TabularNumbersFeatures = FontFeatureCollection.Parse("tnum");

    private static readonly ConditionalWeakTable<TopLevel, TopLevelRenderingSubscription> TopLevelSubscriptions = new();

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("IsEnabled");

    public static readonly AttachedProperty<bool> UseNaturalTextProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("UseNaturalText");

    public static readonly AttachedProperty<bool> UseDisplaySerifRenderingProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Visual, bool>("UseDisplaySerifRendering");

    public static readonly AttachedProperty<bool> UseTabularNumbersProperty =
        AvaloniaProperty.RegisterAttached<UiRenderingOptions, Control, bool>("UseTabularNumbers");

    static UiRenderingOptions()
    {
        IsEnabledProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseNaturalTextProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseDisplaySerifRenderingProperty.Changed.AddClassHandler<Visual>((visual, _) => Apply(visual));
        UseTabularNumbersProperty.Changed.AddClassHandler<Control>((control, _) => ApplyTabularNumbers(control));
    }

    public static bool GetIsEnabled(Visual visual) => visual.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Visual visual, bool isEnabled) =>
        visual.SetValue(IsEnabledProperty, isEnabled);

    public static bool GetUseNaturalText(Visual visual) => visual.GetValue(UseNaturalTextProperty);

    public static void SetUseNaturalText(Visual visual, bool useNaturalText) =>
        visual.SetValue(UseNaturalTextProperty, useNaturalText);

    public static bool GetUseDisplaySerifRendering(Visual visual) => visual.GetValue(UseDisplaySerifRenderingProperty);

    public static void SetUseDisplaySerifRendering(Visual visual, bool useDisplaySerifRendering) =>
        visual.SetValue(UseDisplaySerifRenderingProperty, useDisplaySerifRendering);

    public static bool GetUseTabularNumbers(Control control) => control.GetValue(UseTabularNumbersProperty);

    public static void SetUseTabularNumbers(Control control, bool useTabularNumbers) =>
        control.SetValue(UseTabularNumbersProperty, useTabularNumbers);

    internal static TextRenderingMode ResolveTopLevelTextRenderingMode(
        bool isWindows,
        ThemeVariant? themeVariant,
        double renderScaling)
    {
        return isWindows
               && themeVariant == ThemeVariant.Light
               && renderScaling <= ClearTypeMaxScaling
            ? TextRenderingMode.SubpixelAntialias
            : TextRenderingMode.Antialias;
    }

    private static void ApplyTabularNumbers(Control control)
    {
        TextElement.SetFontFeatures(control, GetUseTabularNumbers(control) ? TabularNumbersFeatures : null);
    }

    private static void Apply(Visual visual)
    {
        if (visual is TopLevel topLevel)
        {
            ApplyTopLevel(topLevel);
            return;
        }

        ApplyChildVisual(visual);
    }

    private static void ApplyTopLevel(TopLevel topLevel)
    {
        var isEnabled               = GetIsEnabled(topLevel);
        var useDisplaySerif         = GetUseDisplaySerifRendering(topLevel);
        var useNaturalText          = GetUseNaturalText(topLevel);
        var shouldManageAdaptiveAnt = isEnabled && !useDisplaySerif;

        if (shouldManageAdaptiveAnt)
        {
            EnsureTopLevelSubscribed(topLevel);
        }
        else
        {
            DetachTopLevelSubscription(topLevel);
        }

        if (useDisplaySerif)
        {
            TextOptions.SetTextRenderingMode(topLevel, TextRenderingMode.Antialias);
            TextOptions.SetTextHintingMode(topLevel, TextHintingMode.Light);
            TextOptions.SetBaselinePixelAlignment(topLevel, BaselinePixelAlignment.Aligned);
            RenderOptions.SetEdgeMode(topLevel, EdgeMode.Antialias);
            return;
        }

        if (isEnabled)
        {
            var renderingMode = ResolveTopLevelTextRenderingMode(
                OperatingSystem.IsWindows(),
                topLevel.ActualThemeVariant,
                topLevel.RenderScaling);
            TextOptions.SetTextRenderingMode(topLevel, renderingMode);
            TextOptions.SetTextHintingMode(topLevel, TextHintingMode.Light);
            TextOptions.SetBaselinePixelAlignment(topLevel, BaselinePixelAlignment.Aligned);
            RenderOptions.SetEdgeMode(topLevel, EdgeMode.Antialias);
            return;
        }

        TextOptions.SetTextRenderingMode(topLevel, TextRenderingMode.Unspecified);
        TextOptions.SetTextHintingMode(topLevel, useNaturalText ? TextHintingMode.Light : TextHintingMode.Unspecified);
        TextOptions.SetBaselinePixelAlignment(topLevel, BaselinePixelAlignment.Unspecified);
        RenderOptions.SetEdgeMode(topLevel, EdgeMode.Unspecified);
    }

    private static void ApplyChildVisual(Visual visual)
    {
        var isEnabled       = GetIsEnabled(visual);
        var useDisplaySerif = GetUseDisplaySerifRendering(visual);
        var useNaturalText  = GetUseNaturalText(visual);

        if (useDisplaySerif)
        {
            // 展示衬线元素强制锁定灰度抗锯齿与轻微微调，阻断从 TopLevel 继承 SubpixelAntialias 产生彩边。
            TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Antialias);
            TextOptions.SetTextHintingMode(visual, TextHintingMode.Light);
            TextOptions.SetBaselinePixelAlignment(visual, BaselinePixelAlignment.Aligned);
            RenderOptions.SetEdgeMode(visual, EdgeMode.Antialias);
            return;
        }

        // 普通子控件保持 TextRenderingMode.Unspecified，避免遮蔽父级 TopLevel 下发的自适应渲染模式。
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Unspecified);
        TextOptions.SetTextHintingMode(
            visual,
            isEnabled || useNaturalText ? TextHintingMode.Light : TextHintingMode.Unspecified);
        TextOptions.SetBaselinePixelAlignment(
            visual,
            isEnabled ? BaselinePixelAlignment.Aligned : BaselinePixelAlignment.Unspecified);
        RenderOptions.SetEdgeMode(
            visual,
            isEnabled ? EdgeMode.Antialias : EdgeMode.Unspecified);
    }

    private static void EnsureTopLevelSubscribed(TopLevel topLevel)
    {
        if (TopLevelSubscriptions.TryGetValue(topLevel, out var existing))
        {
            existing.AttachLiveListeners();
            return;
        }

        var subscription = new TopLevelRenderingSubscription(topLevel);
        TopLevelSubscriptions.Add(topLevel, subscription);
        subscription.Subscribe();
    }

    private static void DetachTopLevelSubscription(TopLevel topLevel)
    {
        if (TopLevelSubscriptions.TryGetValue(topLevel, out var existing))
        {
            existing.Dispose();
            TopLevelSubscriptions.Remove(topLevel);
        }
    }

    private sealed class TopLevelRenderingSubscription : IDisposable
    {
        private readonly TopLevel _topLevel;
        private bool _isDisposed;
        private bool _liveListenersAttached;

        public TopLevelRenderingSubscription(TopLevel topLevel)
        {
            _topLevel = topLevel;
        }

        public void Subscribe()
        {
            if (_isDisposed)
            {
                return;
            }

            AttachLiveListeners();
            _topLevel.AttachedToVisualTree   += OnAttachedToVisualTree;
            _topLevel.DetachedFromVisualTree += OnDetachedFromVisualTree;

            if (_topLevel is Window window)
            {
                window.Closed += OnWindowClosed;
            }
        }

        public void AttachLiveListeners()
        {
            if (_isDisposed || _liveListenersAttached)
            {
                return;
            }

            _topLevel.ScalingChanged            += OnEnvironmentChanged;
            _topLevel.ActualThemeVariantChanged += OnEnvironmentChanged;
            _liveListenersAttached              =  true;
        }

        private void DetachLiveListeners()
        {
            if (!_liveListenersAttached)
            {
                return;
            }

            _topLevel.ScalingChanged            -= OnEnvironmentChanged;
            _topLevel.ActualThemeVariantChanged -= OnEnvironmentChanged;
            _liveListenersAttached              =  false;
        }

        private void OnEnvironmentChanged(object? sender, EventArgs e)
        {
            if (!_isDisposed && GetIsEnabled(_topLevel) && !GetUseDisplaySerifRendering(_topLevel))
            {
                var renderingMode = ResolveTopLevelTextRenderingMode(
                    OperatingSystem.IsWindows(),
                    _topLevel.ActualThemeVariant,
                    _topLevel.RenderScaling);
                TextOptions.SetTextRenderingMode(_topLevel, renderingMode);
            }
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (_isDisposed || !GetIsEnabled(_topLevel) || GetUseDisplaySerifRendering(_topLevel))
            {
                return;
            }

            AttachLiveListeners();
            var renderingMode = ResolveTopLevelTextRenderingMode(
                OperatingSystem.IsWindows(),
                _topLevel.ActualThemeVariant,
                _topLevel.RenderScaling);
            TextOptions.SetTextRenderingMode(_topLevel, renderingMode);
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            DetachLiveListeners();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            DetachTopLevelSubscription(_topLevel);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            DetachLiveListeners();
            _topLevel.AttachedToVisualTree   -= OnAttachedToVisualTree;
            _topLevel.DetachedFromVisualTree -= OnDetachedFromVisualTree;

            if (_topLevel is Window window)
            {
                window.Closed -= OnWindowClosed;
            }
        }
    }
}
