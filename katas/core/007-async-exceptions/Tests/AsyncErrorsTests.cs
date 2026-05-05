using Solution;
using Xunit;

namespace Tests;

public class AsyncErrorsTests
{
    [Fact]
    public async Task Awaiting_an_async_method_unwraps_to_the_inner_exception()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AsyncErrors.ThrowAfterDelay(1));
        Assert.Equal("boom", ex.Message);
    }

    [Fact]
    public async Task Faulted_task_returns_synchronously_and_still_throws_on_await()
    {
        var task = AsyncErrors.StartedFaultedTask();
        Assert.True(task.IsFaulted);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await task);
    }

    [Fact]
    public async Task Try_catch_around_await_works_normally()
    {
        var s = await AsyncErrors.CatchesViaAwait();
        Assert.Equal("caught:boom", s);
    }

    [Fact]
    public async Task WhenAll_with_two_failures_surfaces_only_the_first_via_await()
    {
        var s = await AsyncErrors.WhenAllSurfacesFirstViaAwait();
        Assert.StartsWith("single:", s);
    }

    [Fact]
    public async Task WhenAll_aggregated_exception_has_all_inner_failures()
    {
        var n = await AsyncErrors.WhenAllAggregatedCount();
        Assert.Equal(2, n);
    }

    [Fact]
    public async Task Fire_and_forget_exception_must_be_observed_inside_the_task()
    {
        Exception? captured = null;
        await AsyncErrors.FireAndForget(ex => captured = ex);
        Assert.IsType<InvalidOperationException>(captured);
    }
}
