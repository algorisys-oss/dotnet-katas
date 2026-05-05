namespace Solution;

// Three downstream services, each with its own focused API.
public interface IUserService { Task<UserDto?> GetAsync(int userId, CancellationToken ct); }
public interface IOrderService { Task<List<OrderDto>> GetForUserAsync(int userId, CancellationToken ct); }
public interface IRecommendationService { Task<List<string>> ForUserAsync(int userId, CancellationToken ct); }

public sealed record UserDto(int Id, string Name, string Email, DateTimeOffset JoinedAt);
public sealed record OrderDto(int Id, decimal Total, DateTime PlacedAt);

// What the WEB BFF returns — desktop-shaped, all the data the dashboard needs.
public sealed record WebDashboard(int UserId, string Name, IReadOnlyList<OrderDto> RecentOrders, IReadOnlyList<string> Recommendations);

// What the MOBILE BFF returns — slimmer, fewer fields, optimised for bandwidth.
public sealed record MobileDashboard(int UserId, string FirstName, int OrderCount, decimal LastOrderTotal);

// The Backend-For-Frontend layer. Each client gets its own facade.
// Internally, both call the same downstream services but shape the response differently.
public class WebBff
{
    private readonly IUserService _users;
    private readonly IOrderService _orders;
    private readonly IRecommendationService _recos;

    public WebBff(IUserService users, IOrderService orders, IRecommendationService recos)
    {
        _users = users;
        _orders = orders;
        _recos = recos;
    }

    public async Task<WebDashboard?> GetDashboardAsync(int userId, CancellationToken ct)
    {
        // Parallel fetches — fan out, then aggregate.
        var userTask = _users.GetAsync(userId, ct);
        var ordersTask = _orders.GetForUserAsync(userId, ct);
        var recosTask = _recos.ForUserAsync(userId, ct);

        await Task.WhenAll(userTask, ordersTask, recosTask);

        var user = userTask.Result;
        if (user is null) return null;

        return new WebDashboard(
            UserId: user.Id,
            Name: user.Name,
            RecentOrders: ordersTask.Result.OrderByDescending(o => o.PlacedAt).Take(5).ToList(),
            Recommendations: recosTask.Result);
    }
}

public class MobileBff
{
    private readonly IUserService _users;
    private readonly IOrderService _orders;

    public MobileBff(IUserService users, IOrderService orders)
    {
        _users = users;
        _orders = orders;
    }

    public async Task<MobileDashboard?> GetDashboardAsync(int userId, CancellationToken ct)
    {
        var userTask = _users.GetAsync(userId, ct);
        var ordersTask = _orders.GetForUserAsync(userId, ct);
        await Task.WhenAll(userTask, ordersTask);

        var user = userTask.Result;
        if (user is null) return null;

        var orders = ordersTask.Result;
        var firstName = user.Name.Split(' ')[0];

        return new MobileDashboard(
            UserId: user.Id,
            FirstName: firstName,
            OrderCount: orders.Count,
            LastOrderTotal: orders.OrderByDescending(o => o.PlacedAt).FirstOrDefault()?.Total ?? 0m);
    }
}
