namespace Xmcp;

/// <summary>Quá hạn trước khi nhận việc. Không có thay đổi nào được thực hiện.</summary>
public sealed class NotStartedException() : TimeoutException("AutoCAD bận, việc chưa được bắt đầu");

internal sealed class PureDispatch<T>(Func<T> work)
{
    private const int Pending = 0, Running = 1, Cancelled = 2;
    private int state;
    private readonly TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<T> Result => completion.Task;

    public void Expire()
    {
        // Chỉ trả 503 nếu đã giành được việc trước Idle.
        int previous = Interlocked.CompareExchange(ref state, Cancelled, Pending);
        completion.TrySetException(previous == Running
            ? new TimeoutException("AutoCAD không xử lý kịp")
            : new NotStartedException());
    }

    public void Execute()
    {
        if (Interlocked.CompareExchange(ref state, Running, Pending) != Pending) return;
        try
        {
            completion.TrySetResult(work());
        }
        catch (Exception ex)
        {
            completion.TrySetException(ex);
        }
    }
}
