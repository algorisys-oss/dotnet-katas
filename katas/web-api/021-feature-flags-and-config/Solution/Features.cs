namespace Solution;

public static class FeatureFlags
{
    public const string NewCheckout = "NewCheckout";
    public const string DiscountedShipping = "DiscountedShipping";
}

public interface IPaymentMode
{
    string Charge(decimal amount);
}

public class RealPaymentMode : IPaymentMode
{
    public string Charge(decimal amount) => $"charged {amount:0.00}";
}
