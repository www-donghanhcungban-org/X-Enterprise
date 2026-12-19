using System.Collections.Concurrent;
using Autodesk.AutoCAD.ApplicationServices;

namespace Xmcp;

/// <summary>
/// Chạy việc trên luồng chính của AutoCAD (API của AutoCAD không an toàn đa luồng). Việc xếp hàng và được xử lý
/// khi AutoCAD rảnh (sự kiện Idle), nên không chen vào lệnh đang chạy. Hết hạn mà chưa chạy thì HUỶ, không chạy muộn.
/// </summary>
public sealed class MainThread : IDisposable
{
    private const int MaxPerIdle = 8;
    private readonly ConcurrentQueue<Action> _queue = new();

    public MainThread() => Application.Idle += OnIdle;

    public void Dispose() => Application.Idle -= OnIdle;

    public Task<T> Run<T>(Func<T> work, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = new CancellationTokenSource(timeout);
        timer.Token.Register(() => tcs.TrySetException(new TimeoutException("AutoCAD không xử lý kịp")));
        _queue.Enqueue(() =>
        {
            if (tcs.Task.IsCompleted)
            {
                return; // đã quá hạn trước khi tới lượt: không chạy
            }

            try
            {
                tcs.TrySetResult(work());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                timer.Dispose();
            }
        });
        return tcs.Task;
    }

    private void OnIdle(object? sender, EventArgs e)
    {
        for (var i = 0; i < MaxPerIdle && _queue.TryDequeue(out var action); i++)
        {
            action();
        }
    }
}
