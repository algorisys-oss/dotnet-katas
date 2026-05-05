using Solution;
using Xunit;

namespace Tests;

public class StrategyFactoryTests
{
    [Fact]
    public void Strategy_no_discount()
    {
        var calc = new PriceCalculator(new NoDiscount());
        Assert.Equal(1000m, calc.Total(1000m));
    }

    [Fact]
    public void Strategy_flat_discount()
    {
        var calc = new PriceCalculator(new FlatDiscount(100m));
        Assert.Equal(900m, calc.Total(1000m));
    }

    [Fact]
    public void Strategy_percent_discount()
    {
        var calc = new PriceCalculator(new PercentDiscount(10m));
        Assert.Equal(900m, calc.Total(1000m));
    }

    [Fact]
    public void Strategy_can_be_swapped_at_runtime()
    {
        var calc = new PriceCalculator(new NoDiscount());
        Assert.Equal(1000m, calc.Total(1000m));
        calc.SetStrategy(new PercentDiscount(20m));
        Assert.Equal(800m, calc.Total(1000m));
    }

    [Fact]
    public void Flat_discount_floors_at_zero()
    {
        var calc = new PriceCalculator(new FlatDiscount(2000m));
        Assert.Equal(0m, calc.Total(1000m));
    }

    [Fact]
    public void Factory_creates_email_service()
    {
        var svc = NotificationFactory.Create(NotificationKind.Email);
        Assert.IsType<EmailNotificationService>(svc);
        Assert.Equal("email→a@b.com:hello", svc.Send("a@b.com", "hello"));
    }

    [Fact]
    public void Factory_creates_sms_service()
    {
        var svc = NotificationFactory.Create(NotificationKind.Sms);
        Assert.IsType<SmsNotificationService>(svc);
    }

    [Fact]
    public void Factory_creates_push_service()
    {
        var svc = NotificationFactory.Create(NotificationKind.Push);
        Assert.IsType<PushNotificationService>(svc);
    }

    [Fact]
    public void Registry_factory_returns_pre_registered_instance()
    {
        var email = new EmailNotificationService();
        var registry = new RegistryNotificationFactory(new Dictionary<NotificationKind, INotificationService>
        {
            [NotificationKind.Email] = email
        });

        Assert.Same(email, registry.Get(NotificationKind.Email));
        Assert.Throws<ArgumentException>(() => registry.Get(NotificationKind.Sms));
    }
}
