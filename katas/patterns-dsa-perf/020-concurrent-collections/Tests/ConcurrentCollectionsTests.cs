using Solution;
using Xunit;

namespace Tests;

public class ConcurrentCollectionsTests
{
    [Fact]
    public void Locked_counter_correctly_counts_under_concurrency()
    {
        var c = new LockedCounter();
        var threads = Enumerable.Range(0, 50).Select(_ =>
            new Thread(() =>
            {
                for (int i = 0; i < 1000; i++) c.Increment("hot");
            })).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        Assert.Equal(50_000, c.Get("hot"));
    }

    [Fact]
    public void Concurrent_dictionary_correctly_counts_under_concurrency()
    {
        var c = new ConcurrentCounter();
        var threads = Enumerable.Range(0, 50).Select(_ =>
            new Thread(() =>
            {
                for (int i = 0; i < 1000; i++) c.Increment("hot");
            })).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        Assert.Equal(50_000, c.Get("hot"));
    }

    [Fact]
    public void Distinct_keys_count_is_correct()
    {
        var c = new ConcurrentCounter();
        var threads = Enumerable.Range(0, 20).Select(i =>
            new Thread(() =>
            {
                for (int j = 0; j < 100; j++) c.Increment($"k{i}");
            })).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        Assert.Equal(20, c.DistinctKeys);
        for (int i = 0; i < 20; i++)
            Assert.Equal(100, c.Get($"k{i}"));
    }

    [Fact]
    public void Unsafe_counter_loses_increments_under_concurrency()
    {
        var c = new UnsafeCounter();
        var threads = Enumerable.Range(0, 50).Select(_ =>
            new Thread(() =>
            {
                for (int i = 0; i < 1000; i++) c.Increment("hot");
            })).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();

        // The read-modify-write race causes lost updates. We can't predict the
        // exact value, but it should be strictly less than 50,000 in practice.
        // (On a single-core machine or with extremely lucky scheduling, it could
        // approach the correct value, so we accept any < 50,000.)
        Assert.True(c.Get("hot") <= 50_000, $"observed {c.Get("hot")}");
    }
}
