using Solution;
using Xunit;

namespace Tests;

public class EventsTests
{
    [Fact]
    public void Aggregate_emits_OrderPlaced_on_creation()
    {
        var order = new Order(Guid.NewGuid(), "alex@example.com", 1500m);
        Assert.Single(order.Events);
        Assert.IsType<OrderPlaced>(order.Events[0]);
    }

    [Fact]
    public void Aggregate_emits_OrderCancelled_on_cancel()
    {
        var order = new Order(Guid.NewGuid(), "alex@example.com", 1500m);
        order.Cancel("user request");
        Assert.Equal(2, order.Events.Count);
        Assert.IsType<OrderCancelled>(order.Events[1]);
    }

    [Fact]
    public async Task Domain_dispatcher_invokes_subscribers_in_process()
    {
        var dispatcher = new DomainEventDispatcher();
        var seen = new List<OrderPlaced>();
        dispatcher.Subscribe<OrderPlaced>((e, ct) => { seen.Add(e); return Task.CompletedTask; });

        var order = new Order(Guid.NewGuid(), "x@y.com", 100m);
        await dispatcher.DispatchAsync(order.Events, default);

        Assert.Single(seen);
        Assert.Equal(order.Id, seen[0].OrderId);
    }

    [Fact]
    public async Task Bridge_translates_domain_event_to_integration_event()
    {
        var publisher = new FakeIntegrationPublisher();
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "priya@example.com", 1500m);

        var bridge = new OrderPlacedToIntegrationBridge(publisher, _ => order);
        await bridge.HandleAsync((OrderPlaced)order.Events[0], default);

        Assert.Single(publisher.Published);
        var integration = (OrderPlacedIntegration)publisher.Published[0];
        Assert.Equal(orderId, integration.OrderId);
        Assert.Equal("priya@example.com", integration.CustomerEmail);
        Assert.Equal(1500m, integration.Total);
    }

    [Fact]
    public async Task Multiple_domain_handlers_run_for_one_event()
    {
        var dispatcher = new DomainEventDispatcher();
        int handler1Count = 0, handler2Count = 0;
        dispatcher.Subscribe<OrderPlaced>((e, ct) => { handler1Count++; return Task.CompletedTask; });
        dispatcher.Subscribe<OrderPlaced>((e, ct) => { handler2Count++; return Task.CompletedTask; });

        var order = new Order(Guid.NewGuid(), "x@y.com", 100m);
        await dispatcher.DispatchAsync(order.Events, default);

        Assert.Equal(1, handler1Count);
        Assert.Equal(1, handler2Count);
    }

    [Fact]
    public async Task Different_event_types_route_to_their_own_handlers()
    {
        var dispatcher = new DomainEventDispatcher();
        var placedSeen = 0;
        var cancelledSeen = 0;
        dispatcher.Subscribe<OrderPlaced>((e, ct) => { placedSeen++; return Task.CompletedTask; });
        dispatcher.Subscribe<OrderCancelled>((e, ct) => { cancelledSeen++; return Task.CompletedTask; });

        var order = new Order(Guid.NewGuid(), "x@y.com", 100m);
        order.Cancel("test");
        await dispatcher.DispatchAsync(order.Events, default);

        Assert.Equal(1, placedSeen);
        Assert.Equal(1, cancelledSeen);
    }
}
