namespace Solution;

public static class HttpLib
{
    // Library method: correctly uses ConfigureAwait(false) so it works when
    // callers (WinForms/WPF/classic ASP.NET) have a single-threaded sync context.
    public static async Task<string> GetAndTrimAsync(Func<Task<string>> get)
    {
        var s = await get().ConfigureAwait(false);
        return s.Trim();
    }

    public static async Task<string> GetAndTrim_Broken(Func<Task<string>> get)
    {
        var s = await get();
        return s.Trim();
    }
}

// A deterministic single-threaded synchronisation context that replays
// a WinForms-style deadlock: Post queues work onto this thread; if this
// thread blocks, queued work never runs.
public sealed class SingleThreadSyncContext : SynchronizationContext, IDisposable
{
    private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> _queue = new();
    private readonly Thread _thread;
    private volatile bool _done;

    public SingleThreadSyncContext()
    {
        _thread = new Thread(Pump) { IsBackground = true, Name = "single-thread-sc" };
        _thread.Start();
    }

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));
    public override void Send(SendOrPostCallback d, object? state) => Post(d, state);

    public void RunOnThread(Action action, int timeoutMs = 2000)
    {
        using var done = new ManualResetEventSlim();
        Exception? err = null;
        Post(_ =>
        {
            try { action(); }
            catch (Exception ex) { err = ex; }
            finally { done.Set(); }
        }, null);
        if (!done.Wait(timeoutMs))
            throw new TimeoutException("Task did not complete — sync-context deadlock suspected.");
        if (err is not null) throw err;
    }

    private void Pump()
    {
        SetSynchronizationContext(this);
        foreach (var (cb, state) in _queue.GetConsumingEnumerable())
        {
            if (_done) break;
            try { cb(state); } catch { /* swallow for test harness */ }
        }
    }

    public void Dispose()
    {
        _done = true;
        _queue.CompleteAdding();
        _thread.Join(500);
        _queue.Dispose();
    }
}
