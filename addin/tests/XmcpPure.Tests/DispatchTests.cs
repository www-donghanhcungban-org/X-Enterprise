namespace Xmcp;

public class DispatchTests
{
    [Fact]
    public async Task TimeoutBeforeIdlePreventsLateWrite()
    {
        int writes = 0;
        var job = new PureDispatch<int>(() => ++writes);
        job.Expire();
        job.Execute();
        await Assert.ThrowsAsync<NotStartedException>(() => job.Result);
        Assert.Equal(0, writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimeoutDuringWriteStaysUnknown(bool fail)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        int writes = 0;
        var job = new PureDispatch<int>(() =>
        {
            Interlocked.Increment(ref writes);
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)) || fail) throw new InvalidOperationException();
            return 42;
        });
        var idle = Task.Run(job.Execute);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            job.Expire();
            await Assert.ThrowsAsync<TimeoutException>(() => job.Result);
        }
        finally
        {
            release.Set();
            await idle;
        }
        job.Execute();
        Assert.Equal(1, writes);
        await Assert.ThrowsAsync<TimeoutException>(() => job.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateTimerDoesNotReplaceOutcome(bool fail)
    {
        var job = new PureDispatch<int>(() => fail ? throw new InvalidOperationException() : 42);
        job.Execute();
        job.Expire();
        if (fail) await Assert.ThrowsAsync<InvalidOperationException>(() => job.Result);
        else Assert.Equal(42, await job.Result);
    }
}
