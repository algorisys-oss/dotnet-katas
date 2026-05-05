using Solution;
using Xunit;

namespace Tests;

public class BffTests
{
    private sealed class StubUsers : IUserService
    {
        public UserDto? Sample { get; set; }
        public Task<UserDto?> GetAsync(int userId, CancellationToken ct) => Task.FromResult(Sample);
    }

    private sealed class StubOrders : IOrderService
    {
        public List<OrderDto> Sample { get; set; } = new();
        public Task<List<OrderDto>> GetForUserAsync(int userId, CancellationToken ct) => Task.FromResult(Sample);
    }

    private sealed class StubRecos : IRecommendationService
    {
        public List<string> Sample { get; set; } = new();
        public Task<List<string>> ForUserAsync(int userId, CancellationToken ct) => Task.FromResult(Sample);
    }

    [Fact]
    public async Task Web_BFF_aggregates_user_orders_and_recommendations()
    {
        var users = new StubUsers { Sample = new(1, "Alex Kumar", "a@b.com", DateTimeOffset.UtcNow) };
        var orders = new StubOrders { Sample = Enumerable.Range(1, 10)
            .Select(i => new OrderDto(i, 100m * i, DateTime.UtcNow.AddDays(-i))).ToList() };
        var recos = new StubRecos { Sample = new() { "book-1", "book-2", "book-3" } };

        var bff = new WebBff(users, orders, recos);
        var dashboard = await bff.GetDashboardAsync(1, default);

        Assert.NotNull(dashboard);
        Assert.Equal("Alex Kumar", dashboard!.Name);
        Assert.Equal(5, dashboard.RecentOrders.Count);     // capped at 5
        Assert.Equal(3, dashboard.Recommendations.Count);
    }

    [Fact]
    public async Task Web_BFF_returns_null_when_user_not_found()
    {
        var bff = new WebBff(new StubUsers(), new StubOrders(), new StubRecos());
        Assert.Null(await bff.GetDashboardAsync(99, default));
    }

    [Fact]
    public async Task Mobile_BFF_returns_slimmer_response_shape()
    {
        var users = new StubUsers { Sample = new(1, "Priya Sharma", "p@x.com", DateTimeOffset.UtcNow) };
        var orders = new StubOrders { Sample = new()
        {
            new OrderDto(1, 500m, DateTime.UtcNow.AddDays(-3)),
            new OrderDto(2, 800m, DateTime.UtcNow.AddDays(-1)),
            new OrderDto(3, 200m, DateTime.UtcNow.AddDays(-5))
        }};

        var bff = new MobileBff(users, orders);
        var dashboard = await bff.GetDashboardAsync(1, default);

        Assert.NotNull(dashboard);
        Assert.Equal("Priya", dashboard!.FirstName);     // first name only
        Assert.Equal(3, dashboard.OrderCount);
        Assert.Equal(800m, dashboard.LastOrderTotal);    // most recent order
    }

    [Fact]
    public async Task Mobile_BFF_does_not_call_recommendation_service()
    {
        // The mobile dashboard doesn't need recommendations; the BFF doesn't even depend on it.
        // Demonstrates how each BFF tailors its dependencies to its consumer.
        var users = new StubUsers { Sample = new(1, "X Y", "x@y.com", DateTimeOffset.UtcNow) };
        var bff = new MobileBff(users, new StubOrders { Sample = new() });
        var dashboard = await bff.GetDashboardAsync(1, default);
        Assert.NotNull(dashboard);
    }

    [Fact]
    public async Task Web_BFF_orders_are_returned_newest_first()
    {
        var users = new StubUsers { Sample = new(1, "X Y", "x@y.com", DateTimeOffset.UtcNow) };
        var orders = new StubOrders { Sample = new()
        {
            new OrderDto(1, 100m, DateTime.UtcNow.AddDays(-10)),
            new OrderDto(2, 200m, DateTime.UtcNow.AddDays(-5)),
            new OrderDto(3, 300m, DateTime.UtcNow.AddDays(-1))
        }};
        var recos = new StubRecos { Sample = new() };

        var bff = new WebBff(users, orders, recos);
        var dashboard = await bff.GetDashboardAsync(1, default);

        Assert.NotNull(dashboard);
        Assert.Equal(3, dashboard!.RecentOrders[0].Id);   // newest first
        Assert.Equal(1, dashboard.RecentOrders[2].Id);     // oldest last
    }
}
