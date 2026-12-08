using Avalonia;
using Avalonia.Controls;

namespace Parergon.App.Views.Shared;

/// <summary>
/// 封装宿主控件对 <see cref="TopLevel.ScalingChanged"/> 与可选 <see cref="Window.Deactivated"/> 的幂等订阅与解绑。
/// </summary>
internal sealed class TopLevelScalingObserver
{
    private readonly Visual    _host;
    private readonly Action    _onScalingChanged;
    private readonly Action?   _onWindowDeactivated;
    private          TopLevel? _topLevel;

    public TopLevelScalingObserver(Visual host, Action onScalingChanged, Action? onWindowDeactivated = null)
    {
        _host                = host ?? throw new ArgumentNullException(nameof(host));
        _onScalingChanged    = onScalingChanged ?? throw new ArgumentNullException(nameof(onScalingChanged));
        _onWindowDeactivated = onWindowDeactivated;
    }

    public TopLevel? CurrentTopLevel => _topLevel;

    public double RenderScaling
    {
        get
        {
            var scaling = (_topLevel ?? TopLevel.GetTopLevel(_host))?.RenderScaling ?? 1d;
            return scaling > 0d ? scaling : 1d;
        }
    }

    public void Attach() => AttachTo(TopLevel.GetTopLevel(_host));

    internal void AttachTo(TopLevel? topLevel)
    {
        if (ReferenceEquals(_topLevel, topLevel))
        {
            return;
        }

        Detach();
        _topLevel = topLevel;
        if (_topLevel is null)
        {
            return;
        }

        _topLevel.ScalingChanged += HandleScalingChanged;
        if (_onWindowDeactivated is not null && _topLevel is Window window)
        {
            window.Deactivated += HandleWindowDeactivated;
        }
    }

    public void Detach()
    {
        if (_topLevel is null)
        {
            return;
        }

        _topLevel.ScalingChanged -= HandleScalingChanged;
        if (_onWindowDeactivated is not null && _topLevel is Window window)
        {
            window.Deactivated -= HandleWindowDeactivated;
        }

        _topLevel = null;
    }

    private void HandleScalingChanged(object? sender, EventArgs e) => _onScalingChanged();

    private void HandleWindowDeactivated(object? sender, EventArgs e) => _onWindowDeactivated?.Invoke();
}
