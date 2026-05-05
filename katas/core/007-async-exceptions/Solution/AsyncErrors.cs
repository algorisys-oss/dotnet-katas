namespace Solution;

public static class AsyncErrors
{
    public static async Task ThrowAfterDelay(int ms)
    {
        await Task.Delay(ms);
        throw new InvalidOperationException("boom");
    }

    public static Task<int> StartedFaultedTask()
    {
        var tcs = new TaskCompletionSource<int>();
        tcs.SetException(new InvalidOperationException("boom"));
        return tcs.Task;
    }

    public static async Task<string> CatchesViaAwait()
    {
        try
        {
            await ThrowAfterDelay(1);
            return "no-throw";
        }
        catch (InvalidOperationException ex)
        {
            return $"caught:{ex.Message}";
        }
    }

    public static async Task<string> WhenAllSurfacesFirstViaAwait()
    {
        var t1 = ThrowAfterDelay(1);
        var t2 = ThrowAfterDelay(1);
        try
        {
            await Task.WhenAll(t1, t2);
            return "no-throw";
        }
        catch (InvalidOperationException ex)
        {
            // await unwraps to the first inner exception, not AggregateException.
            return $"single:{ex.Message}";
        }
    }

    public static async Task<int> WhenAllAggregatedCount()
    {
        var t1 = ThrowAfterDelay(1);
        var t2 = ThrowAfterDelay(1);
        var both = Task.WhenAll(t1, t2);
        try { await both; }
        catch { /* swallow — we want the Task.Exception below */ }

        // The Task itself holds an AggregateException with all inner exceptions.
        return both.Exception!.InnerExceptions.Count;
    }

    public static Task FireAndForget(Action<Exception> onUnobserved)
    {
        var tcs = new TaskCompletionSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await ThrowAfterDelay(1);
                tcs.SetResult();
            }
            catch (Exception ex)
            {
                onUnobserved(ex);
                tcs.SetResult();
            }
        });
        return tcs.Task;
    }
}
