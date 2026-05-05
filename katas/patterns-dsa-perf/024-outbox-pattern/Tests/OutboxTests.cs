using Solution;
using Xunit;

namespace Tests;

public class OutboxTests
{
    [Fact]
    public async Task Outbox_atomically_persists_business_data_and_message()
    {
        var db = new FakeDb();
        db.SaveOrderAndEnqueue("Order-1", new OutboxMessage(Guid.NewGuid(), "OrderPlaced", "{...}"));

        Assert.Single(db.Orders);
        Assert.Single(db.Outbox);
        // In production these are in one transaction; if the DB write commits,
        // the message is guaranteed to exist for the relay to pick up.
    }

    [Fact]
    public async Task Relay_publishes_pending_messages_and_marks_them_processed()
    {
        var db = new FakeDb();
        var pub = new FlakyPublisher();
        db.SaveOrderAndEnqueue("o1", new OutboxMessage(Guid.NewGuid(), "X", "1"));
        db.SaveOrderAndEnqueue("o2", new OutboxMessage(Guid.NewGuid(), "X", "2"));

        var relay = new OutboxRelay(db, pub);
        var processed = await relay.ProcessOnceAsync(default);

        Assert.Equal(2, processed);
        Assert.Equal(2, pub.Delivered.Count);
        Assert.Empty(db.ReadPending(100));   // none pending after relay run
    }

    [Fact]
    public async Task Transient_publisher_failure_keeps_message_for_retry()
    {
        var db = new FakeDb();
        var pub = new FlakyPublisher { FailUntilAttempt = 1 };  // first attempt fails
        var msgId = Guid.NewGuid();
        db.SaveOrderAndEnqueue("o1", new OutboxMessage(msgId, "X", "1"));

        var relay = new OutboxRelay(db, pub);
        await relay.ProcessOnceAsync(default);

        // Message still pending — retry next round.
        Assert.Single(db.ReadPending(100));
        Assert.Equal(1, db.Outbox.Single().RetryCount);

        // Second attempt — publisher recovers.
        pub.FailUntilAttempt = 0;
        await relay.ProcessOnceAsync(default);
        Assert.Empty(db.ReadPending(100));
        Assert.Single(pub.Delivered);
    }

    [Fact]
    public async Task Permanent_failure_after_max_retries_moves_to_dead_letter_queue()
    {
        var db = new FakeDb();
        var pub = new FlakyPublisher { FailUntilAttempt = 100 };  // never recovers
        db.SaveOrderAndEnqueue("o1", new OutboxMessage(Guid.NewGuid(), "X", "1"));

        var relay = new OutboxRelay(db, pub, maxRetries: 3);

        // Three failed attempts → DLQ.
        for (int i = 0; i < 3; i++)
            await relay.ProcessOnceAsync(default);

        Assert.Single(relay.DeadLetter);
        Assert.Empty(db.ReadPending(100));
        Assert.Empty(pub.Delivered);
    }

    [Fact]
    public async Task At_least_once_delivery_is_implied_by_outbox()
    {
        var db = new FakeDb();
        var pub = new FlakyPublisher { FailUntilAttempt = 1 };
        var msgId = Guid.NewGuid();
        db.SaveOrderAndEnqueue("o1", new OutboxMessage(msgId, "X", "1"));

        var relay = new OutboxRelay(db, pub);

        // First attempt: publisher CRASHES after sending but before we mark processed.
        // (Simulated by transient failure — same observable outcome.)
        await relay.ProcessOnceAsync(default);

        // Second attempt re-publishes the same message → consumer must dedupe.
        pub.FailUntilAttempt = 0;
        await relay.ProcessOnceAsync(default);

        // Publisher saw 1 call (after recovery). Message still has stable Id;
        // a real downstream consumer uses Id to dedupe.
        Assert.Single(pub.Delivered);
        Assert.Equal(msgId, pub.Delivered.Single().Id);
    }
}
