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

    // The "source" runs on the threadpool (like a real HTTP call). Its completion
    // posts back to whoever awaits it — that's the await where ConfigureAwait(false)
    // decides whether we return to the captured sync context.
    private static Func<Task<string>> ThreadPoolSource(string result) =>
        () => Task.Run(() => result);

    [Fact]
    public void Library_with_ConfigureAwait_false_does_not_deadlock_under_single_thread_ctx()
    {
        using var ctx = new SingleThreadSyncContext();

        ctx.RunOnThread(() =>
        {
            var result = HttpLib.GetAndTrimAsync(ThreadPoolSource("  ok  ")).GetAwaiter().GetResult();
            Assert.Equal("ok", result);
        }, timeoutMs: 2000);
    }

    [Fact]
    public void Library_without_ConfigureAwait_deadlocks_under_single_thread_ctx()
    {
        using var ctx = new SingleThreadSyncContext();

        Assert.Throws<TimeoutException>(() => ctx.RunOnThread(() =>
        {
            _ = HttpLib.GetAndTrim_Broken(ThreadPoolSource("  ok  ")).GetAwaiter().GetResult();
        }, timeoutMs: 500));
    }
}
