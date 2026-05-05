using Moq;
using Solution;
using Xunit;

namespace Tests;

public class OrderShipperTests
{
    [Fact]
    public async Task ShipOrder_succeeds_when_order_valid_and_carrier_accepts()
    {
        // Arrange
        var repo = new Mock<IOrderRepository>();
        var shipping = new Mock<IShippingApi>();
        var clock = new Mock<IClock>();

        var order = new Order(1, "Alex", 1500m, Shipped: false);
        repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        shipping.Setup(s => s.ShipAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        clock.SetupGet(c => c.UtcNow)
            .Returns(new DateTimeOffset(2024, 5, 5, 10, 0, 0, TimeSpan.Zero));

        var sut = new OrderShipper(repo.Object, shipping.Object, clock.Object);

        // Act
        var result = await sut.ShipOrderAsync(1, default);

        // Assert
        Assert.True(result.Success);
        Assert.Contains("2024-05-05", result.Message);

        // Verify the collaborators were called as expected.
        shipping.Verify(s => s.ShipAsync(1, It.IsAny<CancellationToken>()), Times.Once);
        repo.Verify(r => r.AddAsync(It.Is<Order>(o => o.Shipped), It.IsAny<CancellationToken>()), Times.Once);
        repo.Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ShipOrder_returns_false_when_order_not_found()
    {
        var repo = new Mock<IOrderRepository>();
        repo.Setup(r => r.GetAsync(99, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Order?)null);

        var sut = new OrderShipper(repo.Object, Mock.Of<IShippingApi>(), Mock.Of<IClock>());

        var result = await sut.ShipOrderAsync(99, default);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message);
    }

    [Fact]
    public async Task ShipOrder_does_not_call_shipping_when_already_shipped()
    {
        var repo = new Mock<IOrderRepository>();
        var shipping = new Mock<IShippingApi>();

        repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Order(1, "Alex", 1500m, Shipped: true));

        var sut = new OrderShipper(repo.Object, shipping.Object, Mock.Of<IClock>());

        var result = await sut.ShipOrderAsync(1, default);

        Assert.False(result.Success);
        // Shipping was NEVER called — guard worked.
        shipping.Verify(s => s.ShipAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ShipOrder_does_not_save_when_carrier_rejects()
    {
        var repo = new Mock<IOrderRepository>();
        var shipping = new Mock<IShippingApi>();

        repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Order(1, "Alex", 1500m, false));
        shipping.Setup(s => s.ShipAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var sut = new OrderShipper(repo.Object, shipping.Object, Mock.Of<IClock>());

        var result = await sut.ShipOrderAsync(1, default);

        Assert.False(result.Success);
        Assert.Contains("rejected", result.Message);

        // Crucially: no save when the carrier fails.
        repo.Verify(r => r.AddAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()),
            Times.Never);
        repo.Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ShipOrder_rejects_orders_below_minimum_value()
    {
        var repo = new Mock<IOrderRepository>();
        var shipping = new Mock<IShippingApi>();

        repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Order(1, "Alex", 50m, false));   // below 100 minimum

        var sut = new OrderShipper(repo.Object, shipping.Object, Mock.Of<IClock>());

        var result = await sut.ShipOrderAsync(1, default);

        Assert.False(result.Success);
        Assert.Contains("minimum", result.Message);
        shipping.Verify(s => s.ShipAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Discount_calculation_demonstrates_AAA_pattern()
    {
        // Sample test for "calculate 10% discount" — pure unit test, no mocks needed
        // because the function has no collaborators. Shows the AAA structure clearly.
        var calculator = new DiscountCalculator();

        // Arrange — set up inputs
        var orderTotal = 1000m;

        // Act — invoke the SUT
        var discounted = calculator.Apply(orderTotal, percent: 10);

        // Assert — verify the result
        Assert.Equal(900m, discounted);
    }
}

public class DiscountCalculator
{
    public decimal Apply(decimal total, decimal percent)
    {
        if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException(nameof(percent));
        return total * (1 - percent / 100m);
    }
}
