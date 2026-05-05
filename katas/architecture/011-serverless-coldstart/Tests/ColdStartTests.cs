using Solution;
using Xunit;

namespace Tests;

public class ColdStartTests
{
    [Fact]
    public void First_invocation_is_a_cold_start()
    {
        StatelessFunction.ResetForTests();
        var ctx = StatelessFunction.EnsureInitialised(() => TimeSpan.FromMilliseconds(50));
        Assert.True(ctx.IsColdStart);
        Assert.Equal(1, StatelessFunction.ColdStartCount);
    }

    [Fact]
    public void Subsequent_invocations_are_warm()
    {
        StatelessFunction.ResetForTests();
        StatelessFunction.EnsureInitialised();

        var warm1 = StatelessFunction.EnsureInitialised();
        var warm2 = StatelessFunction.EnsureInitialised();

        Assert.False(warm1.IsColdStart);
        Assert.False(warm2.IsColdStart);
        Assert.Equal(1, StatelessFunction.ColdStartCount);
    }

    [Fact]
    public void Init_runs_at_most_once_under_concurrency()
    {
        StatelessFunction.ResetForTests();

        var threads = Enumerable.Range(0, 50).Select(_ => new Thread(() =>
            StatelessFunction.EnsureInitialised())).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        Assert.Equal(1, StatelessFunction.ColdStartCount);
    }

    [Fact]
    public void Function_handler_runs_per_invocation()
    {
        StatelessFunction.ResetForTests();
        StatelessFunction.EnsureInitialised();

        var func = new StatelessFunction();
        Assert.Equal("processed:hello", func.Invoke("hello"));
        Assert.Equal("processed:world", func.Invoke("world"));
        Assert.Equal(2, func.InvocationCount);
    }

    [Fact]
    public void ColdStart_count_grows_only_on_actual_cold_starts()
    {
        StatelessFunction.ResetForTests();

        // 10 invocations across the same process — only one cold start.
        for (int i = 0; i < 10; i++) StatelessFunction.EnsureInitialised();

        Assert.Equal(1, StatelessFunction.ColdStartCount);

        // Simulate process recycle.
        StatelessFunction.ResetForTests();
        StatelessFunction.EnsureInitialised();
        Assert.Equal(1, StatelessFunction.ColdStartCount);  // counts again from fresh process
    }
}
