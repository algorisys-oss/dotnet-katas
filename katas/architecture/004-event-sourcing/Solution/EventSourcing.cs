namespace Solution;

// Domain events — the immutable record of what happened.
public abstract record DomainEvent(Guid AggregateId, DateTimeOffset OccurredAt);
public sealed record AccountOpened(Guid AggregateId, DateTimeOffset OccurredAt, string Owner) : DomainEvent(AggregateId, OccurredAt);
public sealed record MoneyDeposited(Guid AggregateId, DateTimeOffset OccurredAt, decimal Amount) : DomainEvent(AggregateId, OccurredAt);
public sealed record MoneyWithdrawn(Guid AggregateId, DateTimeOffset OccurredAt, decimal Amount) : DomainEvent(AggregateId, OccurredAt);
public sealed record AccountClosed(Guid AggregateId, DateTimeOffset OccurredAt, string Reason) : DomainEvent(AggregateId, OccurredAt);

// The aggregate — derives current state from events.
public class BankAccount
{
    public Guid Id { get; private set; }
    public string Owner { get; private set; } = "";
    public decimal Balance { get; private set; }
    public bool IsClosed { get; private set; }

    private readonly List<DomainEvent> _uncommitted = new();
    public IReadOnlyList<DomainEvent> UncommittedEvents => _uncommitted;

    private BankAccount() { }

    // Constructor: create new aggregate, emit OpenedEvent.
    public static BankAccount Open(string owner)
    {
        var acc = new BankAccount();
        acc.Apply(new AccountOpened(Guid.NewGuid(), DateTimeOffset.UtcNow, owner));
        return acc;
    }

    // Replay constructor — reconstruct from event history.
    public static BankAccount FromHistory(IEnumerable<DomainEvent> events)
    {
        var acc = new BankAccount();
        foreach (var e in events) acc.ReplayEvent(e);
        return acc;
    }

    public void Deposit(decimal amount)
    {
        if (IsClosed) throw new InvalidOperationException("Account is closed");
        if (amount <= 0) throw new ArgumentException("Amount must be positive");
        Apply(new MoneyDeposited(Id, DateTimeOffset.UtcNow, amount));
    }

    public void Withdraw(decimal amount)
    {
        if (IsClosed) throw new InvalidOperationException("Account is closed");
        if (amount <= 0) throw new ArgumentException("Amount must be positive");
        if (amount > Balance) throw new InvalidOperationException("Insufficient funds");
        Apply(new MoneyWithdrawn(Id, DateTimeOffset.UtcNow, amount));
    }

    public void Close(string reason)
    {
        if (IsClosed) throw new InvalidOperationException("Already closed");
        Apply(new AccountClosed(Id, DateTimeOffset.UtcNow, reason));
    }

    public void MarkCommitted() => _uncommitted.Clear();

    private void Apply(DomainEvent e)
    {
        ReplayEvent(e);
        _uncommitted.Add(e);
    }

    private void ReplayEvent(DomainEvent e)
    {
        switch (e)
        {
            case AccountOpened opened:
                Id = opened.AggregateId;
                Owner = opened.Owner;
                Balance = 0;
                IsClosed = false;
                break;
            case MoneyDeposited deposited:
                Balance += deposited.Amount;
                break;
            case MoneyWithdrawn withdrawn:
                Balance -= withdrawn.Amount;
                break;
            case AccountClosed _:
                IsClosed = true;
                break;
        }
    }
}

// Event store — append-only log per aggregate.
public class InMemoryEventStore
{
    private readonly Dictionary<Guid, List<DomainEvent>> _streams = new();

    public Task AppendAsync(Guid aggregateId, IEnumerable<DomainEvent> events, CancellationToken ct)
    {
        if (!_streams.TryGetValue(aggregateId, out var list))
            _streams[aggregateId] = list = new List<DomainEvent>();
        list.AddRange(events);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DomainEvent>> ReadAsync(Guid aggregateId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DomainEvent>>(
            _streams.TryGetValue(aggregateId, out var list)
                ? list.AsReadOnly()
                : new List<DomainEvent>().AsReadOnly());

    public IEnumerable<DomainEvent> AllEvents() =>
        _streams.Values.SelectMany(s => s);
}
