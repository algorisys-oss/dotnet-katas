namespace Solution;

// COMMAND — represents an intention to change state. Returns void or just an Id.
public sealed record PlaceOrderCommand(int CustomerId, IReadOnlyList<(string Sku, int Qty, decimal Price)> Items);

// QUERY — asks for data. Read-only. Never mutates.
public sealed record GetOrderSummaryQuery(int OrderId);

public sealed record OrderSummaryView(int OrderId, string CustomerName, decimal Total, int ItemCount);

public interface ICommandHandler<TCommand, TResult>
{
    Task<TResult> HandleAsync(TCommand command, CancellationToken ct);
}

public interface IQueryHandler<TQuery, TResult>
{
    Task<TResult?> HandleAsync(TQuery query, CancellationToken ct);
}

// Write side — runs the domain logic, emits an Id.
public class PlaceOrderHandler : ICommandHandler<PlaceOrderCommand, int>
{
    private readonly IOrderWriteStore _store;
    public PlaceOrderHandler(IOrderWriteStore store) => _store = store;

    public async Task<int> HandleAsync(PlaceOrderCommand cmd, CancellationToken ct)
    {
        if (cmd.Items.Count == 0) throw new InvalidOperationException("Order must have items");
        var total = cmd.Items.Sum(i => i.Price * i.Qty);
        return await _store.SaveOrderAsync(cmd.CustomerId, cmd.Items, total, ct);
    }
}

// Read side — different store, different shape, optimised for the view.
public class OrderSummaryHandler : IQueryHandler<GetOrderSummaryQuery, OrderSummaryView>
{
    private readonly IOrderReadStore _readStore;
    public OrderSummaryHandler(IOrderReadStore readStore) => _readStore = readStore;

    public Task<OrderSummaryView?> HandleAsync(GetOrderSummaryQuery q, CancellationToken ct) =>
        _readStore.LoadSummaryAsync(q.OrderId, ct);
}

// Storage abstractions — note the read and write sides have completely different shapes.
public interface IOrderWriteStore
{
    Task<int> SaveOrderAsync(int customerId, IReadOnlyList<(string Sku, int Qty, decimal Price)> items, decimal total, CancellationToken ct);
}

public interface IOrderReadStore
{
    Task<OrderSummaryView?> LoadSummaryAsync(int orderId, CancellationToken ct);
}

// In-memory test stores.
public class InMemoryWriteStore : IOrderWriteStore
{
    public List<(int Id, int CustomerId, IReadOnlyList<(string, int, decimal)> Items, decimal Total)> Saved { get; } = new();
    private int _nextId = 1;

    public Task<int> SaveOrderAsync(int customerId, IReadOnlyList<(string Sku, int Qty, decimal Price)> items, decimal total, CancellationToken ct)
    {
        var id = _nextId++;
        Saved.Add((id, customerId, items.Select(i => ((string, int, decimal))(i.Sku, i.Qty, i.Price)).ToList(), total));
        return Task.FromResult(id);
    }
}

public class InMemoryReadStore : IOrderReadStore
{
    public Dictionary<int, OrderSummaryView> Summaries { get; } = new();

    public Task<OrderSummaryView?> LoadSummaryAsync(int orderId, CancellationToken ct) =>
        Task.FromResult(Summaries.GetValueOrDefault(orderId));
}
