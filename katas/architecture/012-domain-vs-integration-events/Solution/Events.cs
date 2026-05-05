namespace Solution;

// DOMAIN EVENTS — fire side-effects WITHIN the same bounded context.
// Same process, same transaction, raised from aggregates. Subscribers run
// synchronously (or post-commit) but never leave the service.
public abstract record DomainEvent(DateTimeOffset OccurredAt);
public sealed record OrderPlaced(Guid OrderId, decimal Total, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);
public sealed record OrderCancelled(Guid OrderId, string Reason, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

// INTEGRATION EVENTS — propagate ACROSS bounded contexts / services.
// Travel via a queue / event bus. Subscribers are in OTHER services.
// Designed for stability across versions; consumed by code you don't own.
public abstract record IntegrationEvent(Guid Id, DateTimeOffset OccurredAt);
public sealed record OrderPlacedIntegration(Guid Id, Guid OrderId, decimal Total, string CustomerEmail, DateTimeOffset OccurredAt)
    : IntegrationEvent(Id, OccurredAt);

public class Order
{
    private readonly List<DomainEvent> _events = new();
    public Guid Id { get; }
    public string CustomerEmail { get; }
    public decimal Total { get; }
    public bool Cancelled { get; private set; }
    public IReadOnlyList<DomainEvent> Events => _events;

    public Order(Guid id, string customerEmail, decimal total)
    {
        Id = id;
        CustomerEmail = customerEmail;
        Total = total;
        _events.Add(new OrderPlaced(id, total, DateTimeOffset.UtcNow));
    }

    public void Cancel(string reason)
    {
        if (Cancelled) throw new InvalidOperationException("Already cancelled");
        Cancelled = true;
        _events.Add(new OrderCancelled(Id, reason, DateTimeOffset.UtcNow));
    }

    public void ClearEvents() => _events.Clear();
}

// In-process domain event dispatcher — runs subscribers within the same
// transaction / scope as the aggregate operation.
public interface IDomainHandler<in TEvent> where TEvent : DomainEvent
{
    Task HandleAsync(TEvent @event, CancellationToken ct);
}

public class DomainEventDispatcher
{
    private readonly Dictionary<Type, List<Func<DomainEvent, CancellationToken, Task>>> _handlers = new();

    public void Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler) where TEvent : DomainEvent
    {
        var type = typeof(TEvent);
        if (!_handlers.TryGetValue(type, out var list))
            _handlers[type] = list = new();
        list.Add((e, ct) => handler((TEvent)e, ct));
    }

    public async Task DispatchAsync(IEnumerable<DomainEvent> events, CancellationToken ct)
    {
        foreach (var e in events)
        {
            if (_handlers.TryGetValue(e.GetType(), out var list))
                foreach (var handler in list) await handler(e, ct);
        }
    }
}

// Integration event publisher — the cross-service handoff.
// In production this writes to an outbox table or queue; here we record for tests.
public interface IIntegrationEventPublisher
{
    Task PublishAsync(IntegrationEvent @event, CancellationToken ct);
}

public class FakeIntegrationPublisher : IIntegrationEventPublisher
{
    public List<IntegrationEvent> Published { get; } = new();
    public Task PublishAsync(IntegrationEvent @event, CancellationToken ct)
    {
        Published.Add(@event);
        return Task.CompletedTask;
    }
}

// A domain event handler that translates to an integration event.
// This is the bridge: domain events stay in the service; the bridge converts the
// ones that need to escape into stable cross-service contracts.
public class OrderPlacedToIntegrationBridge : IDomainHandler<OrderPlaced>
{
    private readonly IIntegrationEventPublisher _publisher;
    private readonly Func<Guid, Order?> _orderLookup;

    public OrderPlacedToIntegrationBridge(IIntegrationEventPublisher publisher, Func<Guid, Order?> orderLookup)
    {
        _publisher = publisher;
        _orderLookup = orderLookup;
    }

    public async Task HandleAsync(OrderPlaced @event, CancellationToken ct)
    {
        var order = _orderLookup(@event.OrderId);
        if (order is null) return;

        // Convert internal domain event → external-shaped integration event.
        // Notice: the integration event includes `CustomerEmail` (denormalised)
        // because downstream services shouldn't have to query our order DB.
        await _publisher.PublishAsync(new OrderPlacedIntegration(
            Id: Guid.NewGuid(),
            OrderId: order.Id,
            Total: order.Total,
            CustomerEmail: order.CustomerEmail,
            OccurredAt: @event.OccurredAt), ct);
    }
}
