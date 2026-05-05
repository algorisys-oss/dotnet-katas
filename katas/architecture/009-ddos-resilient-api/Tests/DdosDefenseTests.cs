using Solution;
using Xunit;

namespace Tests;

public class DdosDefenseTests
{
    [Fact]
    public void Token_bucket_allows_burst_up_to_capacity()
    {
        var limiter = new TokenBucketRateLimiter(capacity: 5, refillPerSecond: 1);
        var now = DateTimeOffset.UtcNow;

        // Consume the full burst capacity.
        for (int i = 0; i < 5; i++) Assert.True(limiter.TryConsume("client-A", now));

        // 6th immediate request → no tokens left.
        Assert.False(limiter.TryConsume("client-A", now));
    }

    [Fact]
    public void Token_bucket_refills_over_time()
    {
        var limiter = new TokenBucketRateLimiter(capacity: 5, refillPerSecond: 1);
        var t0 = DateTimeOffset.UtcNow;

        // Drain bucket.
        for (int i = 0; i < 5; i++) Assert.True(limiter.TryConsume("client-A", t0));
        Assert.False(limiter.TryConsume("client-A", t0));

        // Wait 3 seconds (simulated) → 3 tokens refilled.
        var t1 = t0.AddSeconds(3);
        Assert.True(limiter.TryConsume("client-A", t1));
        Assert.True(limiter.TryConsume("client-A", t1));
        Assert.True(limiter.TryConsume("client-A", t1));
        Assert.False(limiter.TryConsume("client-A", t1));   // 4th → drained again
    }

    [Fact]
    public void Different_clients_have_independent_buckets()
    {
        var limiter = new TokenBucketRateLimiter(capacity: 2, refillPerSecond: 1);
        var now = DateTimeOffset.UtcNow;

        Assert.True(limiter.TryConsume("client-A", now));
        Assert.True(limiter.TryConsume("client-A", now));
        Assert.False(limiter.TryConsume("client-A", now));      // A drained

        // B is independent.
        Assert.True(limiter.TryConsume("client-B", now));
        Assert.True(limiter.TryConsume("client-B", now));
    }

    [Fact]
    public void Penalty_escalates_with_repeat_violations()
    {
        var penalty = new PenaltyTracker();
        var now = DateTimeOffset.UtcNow;

        var ban1 = penalty.RegisterViolation("offender", now);
        var ban2 = penalty.RegisterViolation("offender", now);
        var ban3 = penalty.RegisterViolation("offender", now);
        var ban4 = penalty.RegisterViolation("offender", now);

        Assert.True(ban1 < ban2);
        Assert.True(ban2 < ban3);
        Assert.True(ban3 < ban4);
        Assert.Equal(4, penalty.GetStrikes("offender"));
    }

    [Fact]
    public void Banned_client_is_rejected_until_ban_expires()
    {
        var penalty = new PenaltyTracker();
        var t0 = DateTimeOffset.UtcNow;

        var ban = penalty.RegisterViolation("offender", t0);
        Assert.True(penalty.IsBanned("offender", t0));
        Assert.True(penalty.IsBanned("offender", t0 + ban - TimeSpan.FromMilliseconds(1)));
        Assert.False(penalty.IsBanned("offender", t0 + ban + TimeSpan.FromMilliseconds(1)));
    }

    [Fact]
    public void DdosGate_combines_rate_limit_and_penalty()
    {
        var gate = new DdosGate(rps: 1, burst: 3);
        var t0 = DateTimeOffset.UtcNow;

        // First 3 in burst — accepted.
        for (int i = 0; i < 3; i++)
        {
            var decision = gate.Check("c1", t0);
            Assert.True(decision.Accepted);
        }

        // 4th — rate limited; first strike registered.
        var rejected = gate.Check("c1", t0);
        Assert.False(rejected.Accepted);
        Assert.Equal("rate-limited", rejected.Reason);
        Assert.NotNull(rejected.RetryAfter);
        Assert.Equal(1, gate.Strikes("c1"));

        // While the ban is in effect, even valid-looking requests are rejected as banned.
        var withinBan = gate.Check("c1", t0 + TimeSpan.FromMilliseconds(500));
        Assert.False(withinBan.Accepted);
        Assert.Equal("banned", withinBan.Reason);
    }

    [Fact]
    public void DdosGate_recovers_after_ban_expires()
    {
        var gate = new DdosGate(rps: 100, burst: 1);  // refill 100/s for fast recovery
        var t0 = DateTimeOffset.UtcNow;

        gate.Check("c1", t0);
        gate.Check("c1", t0);  // strike 1: 1s ban

        // After 1.1s, ban expired AND bucket refilled.
        var t1 = t0 + TimeSpan.FromSeconds(1.1);
        var recovered = gate.Check("c1", t1);
        Assert.True(recovered.Accepted);
    }
}
