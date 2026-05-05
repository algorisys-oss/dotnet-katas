namespace Solution;

public static class Cancellation
{
    // Worker that respects cancellation. Two pickup styles:
    // 1. ct.ThrowIfCancellationRequested() — explicit polling between phases.
    // 2. Pass the token down to nested awaits — they throw OperationCanceledException.
    public static async Task<int> SlowSumAsync(int[] nums, CancellationToken ct)
    {
        int total = 0;
        foreach (var n in nums)
        {
            ct.ThrowIfCancellationRequested();   // explicit check at loop boundary
            await Task.Delay(20, ct);            // delay also throws if ct fires
            total += n;
        }
        return total;
    }

    // BAD — ignores the token. Kata test verifies this allows the work to complete.
    public static async Task<int> SlowSumAsyncIgnoringToken(int[] nums, CancellationToken ct)
    {
        int total = 0;
        foreach (var n in nums)
        {
            await Task.Delay(20);   // no token → can't be cancelled
            total += n;
        }
        return total;
    }

    // Linked token — combines a request-scoped ct with a timeout.
    // Whichever fires first cancels both.
    public static async Task<int> WithTimeout(int[] nums, CancellationToken ct, TimeSpan timeout)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        return await SlowSumAsync(nums, cts.Token);
    }

    // Pattern for "one fails, cancel the rest" parallel work.
    // Cancellation must fire on the first fault — not after WhenAll completes —
    // otherwise siblings have already finished by the time we'd notice. Attach a
    // synchronous OnlyOnFaulted continuation so cts.Cancel() fires immediately.
    public static async Task<int[]> ConcurrentMapWithMutualCancel(
        int[] inputs,
        Func<int, CancellationToken, Task<int>> workItem,
        CancellationToken outerCt)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        var tasks = inputs.Select(i => workItem(i, cts.Token)).ToArray();

        foreach (var t in tasks)
        {
            _ = t.ContinueWith(
                _ => { try { cts.Cancel(); } catch (ObjectDisposedException) { } },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        try { return await Task.WhenAll(tasks); }
        finally { cts.Dispose(); }
    }
}
