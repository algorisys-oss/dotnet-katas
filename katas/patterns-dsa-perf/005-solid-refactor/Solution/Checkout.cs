namespace Solution;

public sealed record CartItem(string Sku, decimal UnitPrice, int Quantity);
public sealed class Cart
{
    public List<CartItem> Items { get; } = new();
    public string? Coupon { get; set; }
    public int LoyaltyTier { get; set; }
    public decimal Subtotal => Items.Sum(i => i.UnitPrice * i.Quantity);
    public int TotalItems => Items.Sum(i => i.Quantity);
}

public sealed record ValidationResult(bool IsValid, string? Error)
{
    public static readonly ValidationResult Ok = new(true, null);
    public static ValidationResult Fail(string reason) => new(false, reason);
}
public interface ICartValidator { ValidationResult Validate(Cart cart); }

public sealed class CartValidator : ICartValidator
{
    public ValidationResult Validate(Cart cart) =>
        cart.Items.Count == 0 ? ValidationResult.Fail("empty cart") :
        cart.Items.Any(i => i.Quantity <= 0) ? ValidationResult.Fail("bad quantity") :
        ValidationResult.Ok;
}

public interface IDiscountRule { decimal Apply(Cart cart, decimal runningTotal); }
public sealed class LoyaltyDiscount : IDiscountRule
{
    public decimal Apply(Cart cart, decimal running) =>
        cart.LoyaltyTier >= 2 ? running * 0.95m : running;
}
public sealed class CouponDiscount : IDiscountRule
{
    public decimal Apply(Cart cart, decimal running) =>
        cart.Coupon == "FLAT10" ? running - 10m : running;
}
public sealed class BulkBuyDiscount : IDiscountRule
{
    public decimal Apply(Cart cart, decimal running) =>
        cart.TotalItems >= 10 ? running * 0.95m : running;
}

public interface IPricingCalculator { decimal Calculate(Cart cart); }
public sealed class PricingCalculator : IPricingCalculator
{
    private readonly IEnumerable<IDiscountRule> _rules;
    public PricingCalculator(IEnumerable<IDiscountRule> rules) => _rules = rules;

    public decimal Calculate(Cart cart)
    {
        var running = cart.Subtotal;
        foreach (var r in _rules) running = r.Apply(cart, running);
        return Math.Max(0m, Math.Round(running, 2));
    }
}

public enum PaymentMethod { Card, UPI, NetBanking }
public sealed record PaymentResult(bool Success, string? TransactionId, string? Reason);
public interface IPaymentGateway { Task<PaymentResult> ChargeAsync(decimal amount, PaymentMethod method, CancellationToken ct = default); }

public sealed class Order
{
    public Order(Cart cart, decimal total, string transactionId)
    {
        Items = cart.Items.ToList();
        Total = total;
        TransactionId = transactionId;
    }
    public IReadOnlyList<CartItem> Items { get; }
    public decimal Total { get; }
    public string TransactionId { get; }
}

public interface IOrderRepository { Task SaveAsync(Order order, CancellationToken ct = default); }
public interface IOrderNotifier  { Task NotifyAsync(Order order, CancellationToken ct = default); }

public abstract record CheckoutResult
{
    public static CheckoutResult Rejected(string? err) => new RejectedR(err);
    public static CheckoutResult PaymentDeclined(string? err) => new DeclinedR(err);
    public static CheckoutResult Confirmed(Order order) => new ConfirmedR(order);
    public sealed record RejectedR(string? Reason) : CheckoutResult;
    public sealed record DeclinedR(string? Reason) : CheckoutResult;
    public sealed record ConfirmedR(Order Order) : CheckoutResult;
}

public sealed class CheckoutService
{
    private readonly ICartValidator _validator;
    private readonly IPricingCalculator _pricing;
    private readonly IPaymentGateway _payment;
    private readonly IOrderRepository _repo;
    private readonly IOrderNotifier _notifier;

    public CheckoutService(
        ICartValidator validator,
        IPricingCalculator pricing,
        IPaymentGateway payment,
        IOrderRepository repo,
        IOrderNotifier notifier)
    {
        _validator = validator;
        _pricing = pricing;
        _payment = payment;
        _repo = repo;
        _notifier = notifier;
    }

    public async Task<CheckoutResult> CheckoutAsync(Cart cart, PaymentMethod method, CancellationToken ct = default)
    {
        var v = _validator.Validate(cart);
        if (!v.IsValid) return CheckoutResult.Rejected(v.Error);

        var total = _pricing.Calculate(cart);
        var paid = await _payment.ChargeAsync(total, method, ct);
        if (!paid.Success) return CheckoutResult.PaymentDeclined(paid.Reason);

        var order = new Order(cart, total, paid.TransactionId!);
        await _repo.SaveAsync(order, ct);
        await _notifier.NotifyAsync(order, ct);
        return CheckoutResult.Confirmed(order);
    }
}
