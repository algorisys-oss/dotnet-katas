using Microsoft.Extensions.Logging;

namespace Solution;

public sealed record OrderPlaced(int OrderId, string Customer, decimal Amount);

public partial class OrderService
{
    private readonly ILogger<OrderService> _log;

    public OrderService(ILogger<OrderService> log) => _log = log;

    // BAD — string interpolation. Loses the structure; the logger sees one opaque string.
    public void PlaceOrderBadLogging(OrderPlaced order)
    {
        _log.LogInformation($"Order placed: id={order.OrderId} customer={order.Customer} amount={order.Amount}");
    }

    // GOOD — message template with named parameters. Sinks (Serilog, Seq, ELK) can index
    // each value by name; ops can query "OrderId = 42" instead of grepping a string.
    public void PlaceOrder(OrderPlaced order)
    {
        _log.LogInformation(
            "Order placed: id={OrderId} customer={Customer} amount={Amount}",
            order.OrderId, order.Customer, order.Amount);
    }

    // BETTER — high-perf source-generated logger. No allocations, compiled at build time.
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Order placed: id={OrderId} customer={Customer} amount={Amount}")]
    public partial void LogOrderPlacedFast(int OrderId, string Customer, decimal Amount);

    public void PlaceOrderHighPerf(OrderPlaced order) =>
        LogOrderPlacedFast(order.OrderId, order.Customer, order.Amount);

    // Scope — every log inside the using block carries the scope's properties.
    public void ProcessBatch(IEnumerable<OrderPlaced> batch, string traceId)
    {
        using (_log.BeginScope("BatchTrace={TraceId}", traceId))
        {
            foreach (var order in batch)
            {
                _log.LogInformation("Processing {OrderId}", order.OrderId);
            }
        }
    }
}

