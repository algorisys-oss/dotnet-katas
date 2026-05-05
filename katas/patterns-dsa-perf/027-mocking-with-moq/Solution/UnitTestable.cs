namespace Solution;

public sealed record Order(int Id, string Customer, decimal Total, bool Shipped);

public interface IOrderRepository
{
    Task<Order?> GetAsync(int id, CancellationToken ct);
    Task<int> AddAsync(Order order, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

public interface IShippingApi
{
    Task<bool> ShipAsync(int orderId, CancellationToken ct);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

// The class under test — depends on three external collaborators.
// All collaborators are interfaces, which makes them mockable.
public class OrderShipper
{
    private readonly IOrderRepository _repo;
    private readonly IShippingApi _shipping;
    private readonly IClock _clock;

    public OrderShipper(IOrderRepository repo, IShippingApi shipping, IClock clock)
    {
        _repo = repo;
        _shipping = shipping;
        _clock = clock;
    }

    public async Task<ShipResult> ShipOrderAsync(int orderId, CancellationToken ct)
    {
        var order = await _repo.GetAsync(orderId, ct);
        if (order is null) return new ShipResult(false, $"Order {orderId} not found");
        if (order.Shipped) return new ShipResult(false, "Already shipped");
        if (order.Total < 100m) return new ShipResult(false, "Order below minimum value");

        var success = await _shipping.ShipAsync(orderId, ct);
        if (!success) return new ShipResult(false, "Carrier rejected the shipment");

        var updated = order with { Shipped = true };
        await _repo.AddAsync(updated, ct);
        await _repo.SaveAsync(ct);
        return new ShipResult(true, $"Shipped at {_clock.UtcNow:O}");
    }
}

public sealed record ShipResult(bool Success, string Message);
