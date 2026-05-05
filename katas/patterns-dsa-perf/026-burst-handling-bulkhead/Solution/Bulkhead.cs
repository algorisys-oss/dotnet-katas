namespace Solution;

// Bulkhead — bounded concurrency for a downstream resource. Excess requests
// either queue (up to a cap), shed load, or fail fast.
//
// Design: two semaphores.
//   _execSlot   — counts available execution slots (= MaxConcurrency).
//   _totalSlot  — counts total in-flight + queued (= MaxConcurrency + MaxQueueDepth).
// A request first claims a totalSlot (immediate, non-blocking → shed if full).
// Then waits for an execSlot to free. Cancellation just releases the totalSlot.
public class Bulkhead
{
    private readonly SemaphoreSlim _execSlot;
    private readonly SemaphoreSlim _totalSlot;
    private int _active;
    private long _accepted;
    private long _shed;

    public int MaxConcurrency { get; }
    public int MaxQueueDepth { get; }
    public int Active => _active;
    public long Accepted => Interlocked.Read(ref _accepted);
    public long Shed => Interlocked.Read(ref _shed);

    public Bulkhead(int maxConcurrency, int maxQueueDepth)
    {
        MaxConcurrency = maxConcurrency;
        MaxQueueDepth = maxQueueDepth;
        _execSlot = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        _totalSlot = new SemaphoreSlim(maxConcurrency + maxQueueDepth,
                                       maxConcurrency + maxQueueDepth);
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        // Non-blocking claim of a total-slot. If unavailable → shed.
        if (!_totalSlot.Wait(0))
        {
            Interlocked.Increment(ref _shed);
            throw new InvalidOperationException("bulkhead overloaded");
        }

        try
        {
            // Wait for an execution slot. If cancelled here, the finally still releases _totalSlot.
            await _execSlot.WaitAsync(ct);
            try
            {
                Interlocked.Increment(ref _active);
                Interlocked.Increment(ref _accepted);
                return await work(ct);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                _execSlot.Release();
            }
        }
        finally
        {
            _totalSlot.Release();
        }
    }
}

public class BurstAwareOrderProcessor
{
    private readonly Bulkhead _bulkhead;

    public BurstAwareOrderProcessor(int maxConcurrency = 50, int maxQueueDepth = 200)
    {
        _bulkhead = new Bulkhead(maxConcurrency, maxQueueDepth);
    }

    public Task<T> ProcessAsync<T>(string orderId, Func<CancellationToken, Task<T>> work, CancellationToken ct) =>
        _bulkhead.ExecuteAsync(work, ct);

    public long Accepted => _bulkhead.Accepted;
    public long Shed => _bulkhead.Shed;
    public int Active => _bulkhead.Active;
}
