using Solution;
using Xunit;

namespace Tests;

public class LibTests
{
    [Fact]
    public async Task ConfigureAwait_false_returns_trimmed()
    {
        Func<Task<string>> src = async () => { await Task.Yield(); return "  hi  "; };
        var s = await HttpLib.GetAndTrimAsync(src);
        Assert.Equal("hi", s);
    }

    [Fact]
    public void Library_with_ConfigureAwait_false_does_not_deadlock_under_single_thread_ctx()
    {
        using var ctx = new SingleThreadSyncContext();

        ctx.RunOnThread(() =>
        {
            Func<Task<string>> src = async () => { await Task.Yield(); return "  ok  "; };
            var result = HttpLib.GetAndTrimAsync(src).GetAwaiter().GetResult();
            Assert.Equal("ok", result);
        }, timeoutMs: 2000);
    }

    [Fact]
    public void Library_without_ConfigureAwait_deadlocks_under_single_thread_ctx()
    {
        using var ctx = new SingleThreadSyncContext();

        Assert.Throws<TimeoutException>(() => ctx.RunOnThread(() =>
        {
            Func<Task<string>> src = async () => { await Task.Yield(); return "  ok  "; };
            _ = HttpLib.GetAndTrim_Broken(src).GetAwaiter().GetResult();
        }, timeoutMs: 500));
    }
}
