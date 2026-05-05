using System.Collections.Concurrent;

namespace Solution;

public sealed record OutboxMessage(Guid Id, string Type, string Payload, int RetryCount = 0)
{
    public OutboxMessage WithRetry() => this with { RetryCount = RetryCount + 1 };
}

// "Database" — represents your transactional store.
// In production this is your SQL DB; outbox rows live in the same transaction
// as the business write so they can't get out of sync.
public class FakeDb
{
    public List<string> Orders { get; } = new();
    public List<OutboxMessage> Outbox { get; } = new();

    public void SaveOrderAndEnqueue(string order, OutboxMessage msg)
    {
        // Both happen in the same transaction — atomicity guarantee.
        Orders.Add(order);
        Outbox.Add(msg);
    }

    public List<OutboxMessage> ReadPending(int limit) =>
        Outbox.Where(m => !Processed.Contains(m.Id)).Take(limit).ToList();

    public HashSet<Guid> Processed { get; } = new();
}

// External target the outbox publishes to (queue, webhook, downstream service).
public interface IExternalPublisher
{
    Task PublishAsync(OutboxMessage msg, CancellationToken ct);
}

public class FlakyPublisher : IExternalPublisher
{
    public ConcurrentBag<OutboxMessage> Delivered { get; } = new();
    public int FailUntilAttempt { get; set; } = 0;
    private int _attempts;

    public Task PublishAsync(OutboxMessage msg, CancellationToken ct)
    {
        Interlocked.Increment(ref _attempts);
        if (_attempts <= FailUntilAttempt)
            throw new HttpRequestException($"transient failure (attempt {_attempts})");
        Delivered.Add(msg);
        return Task.CompletedTask;
    }
}

public class OutboxRelay
{
    private readonly FakeDb _db;
    private readonly IExternalPublisher _publisher;
    private readonly int _maxRetries;
    public List<OutboxMessage> DeadLetter { get; } = new();

    public OutboxRelay(FakeDb db, IExternalPublisher publisher, int maxRetries = 3)
    {
        _db = db;
        _publisher = publisher;
        _maxRetries = maxRetries;
    }

    public async Task<int> ProcessOnceAsync(CancellationToken ct)
    {
        var batch = _db.ReadPending(limit: 100);
        int processed = 0;

        foreach (var msg in batch)
        {
            try
            {
                await _publisher.PublishAsync(msg, ct);
                _db.Processed.Add(msg.Id);
                processed++;
            }
            catch (Exception)
            {
                if (msg.RetryCount + 1 >= _maxRetries)
                {
                    DeadLetter.Add(msg);
                    _db.Processed.Add(msg.Id);   // remove from queue; sits in DLQ
                }
                else
                {
                    // Replace with retry-incremented copy. Real implementations
                    // increment a column with backoff timestamps.
                    var idx = _db.Outbox.FindIndex(m => m.Id == msg.Id);
                    _db.Outbox[idx] = msg.WithRetry();
                }
            }
        }
        return processed;
    }
}
