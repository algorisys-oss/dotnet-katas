namespace Solution;

// A saga coordinates a distributed transaction by chaining LOCAL transactions
// per service. Each step has a COMPENSATING action that undoes it on failure.
//
// We model the orchestrator pattern: a central coordinator drives the steps.
// (Choreography uses events; this is the more explicit/testable variant.)

public sealed record OrderPaymentResult(bool Success, string? Reason = null);

public interface IOrderService
{
    Task<int> CreateOrderAsync(int customerId, decimal amount, CancellationToken ct);
    Task CancelOrderAsync(int orderId, CancellationToken ct);
}

public interface IPaymentService
{
    Task<string> ChargeAsync(int orderId, decimal amount, CancellationToken ct);
    Task RefundAsync(string paymentId, CancellationToken ct);
}

public interface IInventoryService
{
    Task<string> ReserveAsync(int orderId, IReadOnlyList<string> skus, CancellationToken ct);
    Task ReleaseAsync(string reservationId, CancellationToken ct);
}

public class PlaceOrderSaga
{
    private readonly IOrderService _orders;
    private readonly IPaymentService _payments;
    private readonly IInventoryService _inventory;

    public PlaceOrderSaga(IOrderService orders, IPaymentService payments, IInventoryService inventory)
    {
        _orders = orders;
        _payments = payments;
        _inventory = inventory;
    }

    public async Task<int> ExecuteAsync(int customerId, decimal amount, IReadOnlyList<string> skus, CancellationToken ct)
    {
        int? orderId = null;
        string? paymentId = null;
        string? reservationId = null;

        try
        {
            orderId = await _orders.CreateOrderAsync(customerId, amount, ct);

            try { paymentId = await _payments.ChargeAsync(orderId.Value, amount, ct); }
            catch
            {
                await _orders.CancelOrderAsync(orderId.Value, ct);
                throw;
            }

            try { reservationId = await _inventory.ReserveAsync(orderId.Value, skus, ct); }
            catch
            {
                await _payments.RefundAsync(paymentId, ct);
                await _orders.CancelOrderAsync(orderId.Value, ct);
                throw;
            }

            return orderId.Value;
        }
        catch
        {
            // Compensations already issued where applicable; rethrow for caller.
            throw;
        }
    }
}

// Test doubles.
public class FakeOrders : IOrderService
{
    public List<int> Created { get; } = new();
    public List<int> Cancelled { get; } = new();
    private int _next = 1;

    public Task<int> CreateOrderAsync(int customerId, decimal amount, CancellationToken ct)
    {
        var id = _next++;
        Created.Add(id);
        return Task.FromResult(id);
    }

    public Task CancelOrderAsync(int orderId, CancellationToken ct)
    {
        Cancelled.Add(orderId);
        return Task.CompletedTask;
    }
}

public class FakePayments : IPaymentService
{
    public List<(string Id, int OrderId)> Charged { get; } = new();
    public List<string> Refunded { get; } = new();
    public bool ShouldFail { get; set; }

    public Task<string> ChargeAsync(int orderId, decimal amount, CancellationToken ct)
    {
        if (ShouldFail) throw new InvalidOperationException("payment declined");
        var id = $"pay-{orderId}";
        Charged.Add((id, orderId));
        return Task.FromResult(id);
    }

    public Task RefundAsync(string paymentId, CancellationToken ct)
    {
        Refunded.Add(paymentId);
        return Task.CompletedTask;
    }
}

public class FakeInventory : IInventoryService
{
    public List<(string Id, int OrderId)> Reserved { get; } = new();
    public List<string> Released { get; } = new();
    public bool ShouldFail { get; set; }

    public Task<string> ReserveAsync(int orderId, IReadOnlyList<string> skus, CancellationToken ct)
    {
        if (ShouldFail) throw new InvalidOperationException("out of stock");
        var id = $"res-{orderId}";
        Reserved.Add((id, orderId));
        return Task.FromResult(id);
    }

    public Task ReleaseAsync(string reservationId, CancellationToken ct)
    {
        Released.Add(reservationId);
        return Task.CompletedTask;
    }
}
