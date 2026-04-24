using Solution;
using Xunit;

namespace Tests;

public class CheckoutTests
{
    private sealed class FakePayment : IPaymentGateway
    {
        public decimal LastAmount;
        public bool Succeed = true;
        public Task<PaymentResult> ChargeAsync(decimal amount, PaymentMethod method, CancellationToken ct = default)
        {
            LastAmount = amount;
            return Task.FromResult(Succeed
                ? new PaymentResult(true, "tx-1", null)
                : new PaymentResult(false, null, "declined"));
        }
    }
    private sealed class FakeRepo : IOrderRepository
    {
        public Order? Saved;
        public Task SaveAsync(Order order, CancellationToken ct = default) { Saved = order; return Task.CompletedTask; }
    }
    private sealed class FakeNotifier : IOrderNotifier
    {
        public int Calls;
        public Task NotifyAsync(Order order, CancellationToken ct = default) { Calls++; return Task.CompletedTask; }
    }

    private static CheckoutService Build(out FakePayment pay, out FakeRepo repo, out FakeNotifier notif,
                                          IEnumerable<IDiscountRule>? rules = null)
    {
        rules ??= new IDiscountRule[] { new LoyaltyDiscount(), new CouponDiscount(), new BulkBuyDiscount() };
        var pricing = new PricingCalculator(rules);
        pay = new FakePayment();
        repo = new FakeRepo();
        notif = new FakeNotifier();
        return new CheckoutService(new CartValidator(), pricing, pay, repo, notif);
    }

    [Fact]
    public async Task Empty_cart_is_rejected_no_payment()
    {
        var svc = Build(out var pay, out var repo, out var notif);
        var r = await svc.CheckoutAsync(new Cart(), PaymentMethod.UPI);
        Assert.IsType<CheckoutResult.RejectedR>(r);
        Assert.Equal(0m, pay.LastAmount);
        Assert.Null(repo.Saved);
        Assert.Equal(0, notif.Calls);
    }

    [Fact]
    public async Task Happy_path_saves_and_notifies()
    {
        var svc = Build(out var pay, out var repo, out var notif);
        var cart = new Cart { LoyaltyTier = 0 };
        cart.Items.Add(new CartItem("A", 100m, 1));

        var r = await svc.CheckoutAsync(cart, PaymentMethod.Card);

        Assert.IsType<CheckoutResult.ConfirmedR>(r);
        Assert.Equal(100m, pay.LastAmount);
        Assert.NotNull(repo.Saved);
        Assert.Equal(1, notif.Calls);
    }

    [Fact]
    public async Task Payment_decline_stops_save_and_notify()
    {
        var svc = Build(out var pay, out var repo, out var notif);
        pay.Succeed = false;
        var cart = new Cart();
        cart.Items.Add(new CartItem("A", 100m, 1));

        var r = await svc.CheckoutAsync(cart, PaymentMethod.Card);

        Assert.IsType<CheckoutResult.DeclinedR>(r);
        Assert.Null(repo.Saved);
        Assert.Equal(0, notif.Calls);
    }

    [Fact]
    public async Task Loyalty_and_coupon_stack()
    {
        var svc = Build(out var pay, out _, out _);
        var cart = new Cart { LoyaltyTier = 2, Coupon = "FLAT10" };
        cart.Items.Add(new CartItem("A", 100m, 1));

        await svc.CheckoutAsync(cart, PaymentMethod.UPI);

        // 100 → loyalty 5% off → 95 → coupon -10 → 85
        Assert.Equal(85m, pay.LastAmount);
    }

    [Fact]
    public async Task Bulkbuy_is_added_without_touching_pricing_calculator()
    {
        var rules = new IDiscountRule[] { new BulkBuyDiscount() };
        var pricing = new PricingCalculator(rules);
        var pay = new FakePayment();
        var svc = new CheckoutService(new CartValidator(), pricing, pay, new FakeRepo(), new FakeNotifier());

        var cart = new Cart();
        cart.Items.Add(new CartItem("A", 10m, 10));

        await svc.CheckoutAsync(cart, PaymentMethod.Card);

        // 10 * 10 = 100 → 5% off → 95
        Assert.Equal(95m, pay.LastAmount);
    }
}
