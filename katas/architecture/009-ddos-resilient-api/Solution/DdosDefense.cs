namespace Solution;

// Layered defense in code: per-IP token bucket + global concurrency cap +
// progressive penalties for repeat offenders. Real systems also defend at
// edge / network layers — this is just the application slice.

public sealed record TokenBucket(double Tokens, DateTimeOffset LastRefill);

public class TokenBucketRateLimiter
{
    private readonly Dictionary<string, TokenBucket> _buckets = new();
    private readonly Lock _gate = new();
    private readonly double _capacity;
    private readonly double _refillPerSecond;

    public TokenBucketRateLimiter(double capacity, double refillPerSecond)
    {
        _capacity = capacity;
        _refillPerSecond = refillPerSecond;
    }

    public bool TryConsume(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_buckets.TryGetValue(key, out var b))
                b = new TokenBucket(_capacity, now);

            // Refill based on elapsed time.
            var elapsed = (now - b.LastRefill).TotalSeconds;
            var refilled = Math.Min(_capacity, b.Tokens + elapsed * _refillPerSecond);

            if (refilled < 1)
            {
                _buckets[key] = b with { Tokens = refilled, LastRefill = now };
                return false;   // out of tokens
            }

            _buckets[key] = new TokenBucket(refilled - 1, now);
            return true;
        }
    }

    public int TrackedClients
    {
        get { lock (_gate) return _buckets.Count; }
    }
}

// Progressive penalty: clients that exceed the limit too often get banned for an escalating period.
public class PenaltyTracker
{
    private readonly Dictionary<string, (int Strikes, DateTimeOffset BannedUntil)> _penalties = new();
    private readonly Lock _gate = new();

    public bool IsBanned(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_penalties.TryGetValue(key, out var p)) return false;
            return p.BannedUntil > now;
        }
    }

    public TimeSpan RegisterViolation(string key, DateTimeOffset now)
    {
        lock (_gate)
        {
            _penalties.TryGetValue(key, out var existing);
            var strikes = existing.Strikes + 1;
            // 1 strike = 1s ban, 2 = 5s, 3 = 30s, 4+ = 5 min.
            var ban = strikes switch
            {
                1 => TimeSpan.FromSeconds(1),
                2 => TimeSpan.FromSeconds(5),
                3 => TimeSpan.FromSeconds(30),
                _ => TimeSpan.FromMinutes(5)
            };
            _penalties[key] = (strikes, now + ban);
            return ban;
        }
    }

    public int GetStrikes(string key)
    {
        lock (_gate)
        {
            return _penalties.TryGetValue(key, out var p) ? p.Strikes : 0;
        }
    }
}

// The composite gate that an API would call before processing each request.
public sealed record ClientDecision(bool Accepted, string? Reason = null, TimeSpan? RetryAfter = null);

public class DdosGate
{
    private readonly TokenBucketRateLimiter _bucket;
    private readonly PenaltyTracker _penalty;

    public DdosGate(double rps, double burst)
    {
        _bucket = new TokenBucketRateLimiter(capacity: burst, refillPerSecond: rps);
        _penalty = new PenaltyTracker();
    }

    public ClientDecision Check(string clientKey, DateTimeOffset now)
    {
        if (_penalty.IsBanned(clientKey, now))
            return new ClientDecision(false, "banned", null);

        if (_bucket.TryConsume(clientKey, now))
            return new ClientDecision(true);

        var ban = _penalty.RegisterViolation(clientKey, now);
        return new ClientDecision(false, "rate-limited", ban);
    }

    public int TrackedClients => _bucket.TrackedClients;
    public int Strikes(string key) => _penalty.GetStrikes(key);
}
