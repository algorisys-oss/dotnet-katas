using Solution;
using Xunit;

namespace Tests;

public class CqrsTests
{
    [Fact]
    public async Task Command_handler_persists_and_returns_id()
    {
        var writeStore = new InMemoryWriteStore();
        var handler = new PlaceOrderHandler(writeStore);

        var id = await handler.HandleAsync(new PlaceOrderCommand(
            CustomerId: 42,
            Items: new[] { ("SKU-A", 2, 100m), ("SKU-B", 1, 500m) }
        ), default);

        Assert.Equal(1, id);
        Assert.Single(writeStore.Saved);
        Assert.Equal(700m, writeStore.Saved[0].Total);
    }

    [Fact]
    public async Task Command_validation_rejects_empty_items()
    {
        var handler = new PlaceOrderHandler(new InMemoryWriteStore());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(new PlaceOrderCommand(1, Array.Empty<(string, int, decimal)>()), default));
    }

    [Fact]
    public async Task Query_handler_returns_summary_from_read_store()
    {
        var readStore = new InMemoryReadStore();
        readStore.Summaries[1] = new OrderSummaryView(1, "Alex", 700m, 2);

        var handler = new OrderSummaryHandler(readStore);
        var view = await handler.HandleAsync(new GetOrderSummaryQuery(1), default);

        Assert.NotNull(view);
        Assert.Equal("Alex", view!.CustomerName);
        Assert.Equal(700m, view.Total);
    }

    [Fact]
    public async Task Query_handler_returns_null_for_missing_order()
    {
        var handler = new OrderSummaryHandler(new InMemoryReadStore());
        var view = await handler.HandleAsync(new GetOrderSummaryQuery(999), default);
        Assert.Null(view);
    }

    [Fact]
    public async Task Read_and_write_stores_are_independent()
    {
        // The write side persisting an order doesn't auto-populate the read side.
        // In production a projection / event handler would update the read store
        // asynchronously — eventual consistency.
        var write = new InMemoryWriteStore();
        var read = new InMemoryReadStore();
        var place = new PlaceOrderHandler(write);
        var query = new OrderSummaryHandler(read);

        var id = await place.HandleAsync(new PlaceOrderCommand(1, new[] { ("X", 1, 10m) }), default);

        Assert.Single(write.Saved);
        Assert.Null(await query.HandleAsync(new GetOrderSummaryQuery(id), default));
    }
}
