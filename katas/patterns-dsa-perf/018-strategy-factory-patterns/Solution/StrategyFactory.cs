namespace Solution;

// ── STRATEGY ─────────────────────────────────────────────────────────────────
// "Pick the algorithm at runtime."

public interface IDiscountStrategy
{
    decimal Apply(decimal originalPrice);
}

public class NoDiscount : IDiscountStrategy
{
    public decimal Apply(decimal originalPrice) => originalPrice;
}

public class FlatDiscount : IDiscountStrategy
{
    public decimal Off { get; }
    public FlatDiscount(decimal off) => Off = off;
    public decimal Apply(decimal originalPrice) => Math.Max(0, originalPrice - Off);
}

public class PercentDiscount : IDiscountStrategy
{
    public decimal Percent { get; }
    public PercentDiscount(decimal percent) => Percent = percent;
    public decimal Apply(decimal originalPrice) => originalPrice * (1 - Percent / 100m);
}

public class PriceCalculator
{
    private IDiscountStrategy _strategy;
    public PriceCalculator(IDiscountStrategy strategy) => _strategy = strategy;
    public void SetStrategy(IDiscountStrategy s) => _strategy = s;
    public decimal Total(decimal price) => _strategy.Apply(price);
}

// ── FACTORY ──────────────────────────────────────────────────────────────────
// "Hide the construction logic behind a method."

public interface INotificationService
{
    string Send(string recipient, string message);
}

public class EmailNotificationService : INotificationService
{
    public string Send(string recipient, string message) => $"email→{recipient}:{message}";
}

public class SmsNotificationService : INotificationService
{
    public string Send(string recipient, string message) => $"sms→{recipient}:{message}";
}

public class PushNotificationService : INotificationService
{
    public string Send(string recipient, string message) => $"push→{recipient}:{message}";
}

public enum NotificationKind { Email, Sms, Push }

// Simple factory — switch on input, return concrete instance.
public static class NotificationFactory
{
    public static INotificationService Create(NotificationKind kind) => kind switch
    {
        NotificationKind.Email => new EmailNotificationService(),
        NotificationKind.Sms => new SmsNotificationService(),
        NotificationKind.Push => new PushNotificationService(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

// DI-friendly factory — returns a registered instance from a dictionary.
// In real apps, the dictionary is built from `IServiceProvider` keyed lookups.
public class RegistryNotificationFactory
{
    private readonly Dictionary<NotificationKind, INotificationService> _registry;

    public RegistryNotificationFactory(IDictionary<NotificationKind, INotificationService> seed)
    {
        _registry = new Dictionary<NotificationKind, INotificationService>(seed);
    }

    public INotificationService Get(NotificationKind kind) =>
        _registry.TryGetValue(kind, out var svc)
            ? svc
            : throw new ArgumentException($"No service registered for {kind}");
}
