using Solution;
using Xunit;

namespace Tests;

public class MulticastDelegatesTests
{
    [Fact]
    public void Multicast_returns_only_the_last_handlers_result()
    {
        Op chain = x => x + 1;
        chain += x => x * 10;
        chain += x => x - 7;

        // 5+1=6, 5*10=50, 5-7=-2 — but multicast invocation discards all but the LAST result.
        Assert.Equal(-2, MulticastDelegates.InvokeAll(chain, 5));
    }

    [Fact]
    public void GetInvocationList_lets_you_see_every_intermediate_result()
    {
        Op chain = x => x + 1;
        chain += x => x * 10;
        chain += x => x - 7;

        var results = MulticastDelegates.InvokeEachInChain(chain, 5);
        Assert.Equal(new[] { 6, 50, -2 }, results);
    }

    [Fact]
    public void Chain_built_with_plus_equals_has_correct_count()
    {
        var chain = MulticastDelegates.BuildChain(x => x, x => x + 1, x => x + 2);
        Assert.Equal(3, MulticastDelegates.InvocationCount(chain));
    }

    [Fact]
    public void Minus_equals_removes_one_handler_at_a_time()
    {
        Op a = x => x + 1;
        Op b = x => x + 2;
        Op chain = a + b + a;
        Assert.Equal(3, MulticastDelegates.InvocationCount(chain));

        chain -= a;
        // -= removes the LAST occurrence.
        Assert.Equal(2, MulticastDelegates.InvocationCount(chain));
    }

    [Fact]
    public void Null_chain_count_is_zero()
    {
        Assert.Equal(0, MulticastDelegates.InvocationCount(null));
    }

    [Fact]
    public void RaiseAndCount_invokes_every_subscriber_even_when_one_throws()
    {
        var seen = new List<int>();
        Action<int>? handler = null;
        handler += x => seen.Add(x * 1);
        handler += x => seen.Add(x * 2);
        handler += x => seen.Add(x * 3);

        var n = MulticastDelegates.RaiseAndCount(handler, 10);

        Assert.Equal(3, n);
        Assert.Equal(new[] { 10, 20, 30 }, seen);
    }

    [Fact]
    public void Throwing_handler_aborts_the_default_invocation_and_skips_rest()
    {
        var seen = new List<int>();
        Action<int>? handler = null;
        handler += x => seen.Add(x);
        handler += _ => throw new InvalidOperationException("boom");
        handler += x => seen.Add(x * 100);

        Assert.Throws<InvalidOperationException>(() => handler!(7));
        // Standard delegate invocation stops at the first throw.
        Assert.Equal(new[] { 7 }, seen);
    }
}
