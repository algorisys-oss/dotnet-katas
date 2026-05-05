namespace Solution;

// Demonstrates the BCL primitives:
//   Mutex          — cross-process lock (named); kernel-level wait.
//   SemaphoreSlim  — in-process N-permit gate; supports async wait.
//   Semaphore      — kernel-level N-permit gate (cross-process when named).
//
// 99% of app code wants SemaphoreSlim (1 permit = mutex; N permits = throttle).

public class ConnectionPool
{
    private readonly SemaphoreSlim _gate;
    public int MaxConcurrency { get; }
    public int CurrentInUse { get; private set; }
    public int Peak { get; private set; }
    private readonly Lock _accountingLock = new();

    public ConnectionPool(int maxConcurrent)
    {
        MaxConcurrency = maxConcurrent;
        _gate = new SemaphoreSlim(initialCount: maxConcurrent, maxCount: maxConcurrent);
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        lock (_accountingLock)
        {
            CurrentInUse++;
            if (CurrentInUse > Peak) Peak = CurrentInUse;
        }
        try
        {
            return await work(ct);
        }
        finally
        {
            lock (_accountingLock) { CurrentInUse--; }
            _gate.Release();
        }
    }
}

// Mutex example — single-permit lock, supports cross-process via Name.
public static class MutexDemo
{
    public static bool TryAcquireNamedMutex(string name, TimeSpan wait, out Mutex? mutex)
    {
        mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            return mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // Previous owner died without releasing; the wait succeeded.
            return true;
        }
    }
}
