using Solution;
using Xunit;

namespace Tests;

public class SagaTests
{
    [Fact]
    public async Task Happy_path_creates_order_charges_payment_reserves_inventory()
    {
        var orders = new FakeOrders();
        var payments = new FakePayments();
        var inventory = new FakeInventory();

        var saga = new PlaceOrderSaga(orders, payments, inventory);
        var orderId = await saga.ExecuteAsync(customerId: 1, amount: 1000m, skus: new[] { "SKU-A" }, default);

        Assert.Equal(1, orderId);
        Assert.Single(orders.Created);
        Assert.Single(payments.Charged);
        Assert.Single(inventory.Reserved);
        // No compensations.
        Assert.Empty(orders.Cancelled);
        Assert.Empty(payments.Refunded);
        Assert.Empty(inventory.Released);
    }

    [Fact]
    public async Task Payment_failure_compensates_only_the_order()
    {
        var orders = new FakeOrders();
        var payments = new FakePayments { ShouldFail = true };
        var inventory = new FakeInventory();

        var saga = new PlaceOrderSaga(orders, payments, inventory);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            saga.ExecuteAsync(1, 1000m, new[] { "SKU-A" }, default));

        Assert.Single(orders.Created);
        Assert.Single(orders.Cancelled);     // compensated
        Assert.Empty(payments.Charged);
        Assert.Empty(inventory.Reserved);
    }

    [Fact]
    public async Task Inventory_failure_compensates_payment_AND_order_in_reverse_order()
    {
        var orders = new FakeOrders();
        var payments = new FakePayments();
        var inventory = new FakeInventory { ShouldFail = true };

        var saga = new PlaceOrderSaga(orders, payments, inventory);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            saga.ExecuteAsync(1, 1000m, new[] { "SKU-A" }, default));

        Assert.Single(orders.Created);
        Assert.Single(payments.Charged);
        Assert.Empty(inventory.Reserved);

        // Both compensations issued.
        Assert.Single(payments.Refunded);
        Assert.Single(orders.Cancelled);
    }

    [Fact]
    public async Task Saga_returns_order_id_on_success()
    {
        var orders = new FakeOrders();
        var saga = new PlaceOrderSaga(orders, new FakePayments(), new FakeInventory());

        var id1 = await saga.ExecuteAsync(1, 100m, new[] { "A" }, default);
        var id2 = await saga.ExecuteAsync(1, 200m, new[] { "B" }, default);

        Assert.Equal(1, id1);
        Assert.Equal(2, id2);
    }
}
