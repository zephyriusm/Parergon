namespace Parergon.App.ViewModels.Shell;

/// <summary>
/// 零外部依赖的可释放视图模型基类：提供线程安全的幂等 <see cref="Dispose"/> 守卫与 <see cref="IsDisposed"/> 状态。
/// </summary>
public abstract class DisposableViewModelBase : ViewModelBase, IDisposable
{
    private int _disposed;

    protected bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        OnDisposing();
        GC.SuppressFinalize(this);
    }

    protected abstract void OnDisposing();
}
