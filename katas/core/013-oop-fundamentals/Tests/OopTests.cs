using Solution;
using Xunit;

namespace Tests;

public class OopTests
{
    [Fact]
    public void Encapsulation_balance_can_only_change_through_methods()
    {
        var acc = new BankAccount("Priya", 1000m);
        acc.Deposit(500m);
        Assert.Equal(1500m, acc.Balance);
        Assert.True(acc.TryWithdraw(800m));
        Assert.Equal(700m, acc.Balance);
    }

    [Fact]
    public void Encapsulation_validates_inputs_at_method_boundary()
    {
        var acc = new BankAccount("Priya", 1000m);
        Assert.Throws<ArgumentException>(() => acc.Deposit(-1));
        Assert.Throws<ArgumentException>(() => new BankAccount("X", -100));
    }

    [Fact]
    public void Encapsulation_overdraw_returns_false_not_exception()
    {
        var acc = new BankAccount("Priya", 100m);
        Assert.False(acc.TryWithdraw(500m));
        Assert.Equal(100m, acc.Balance);
    }

    [Fact]
    public void Inheritance_base_state_is_shared_subclass_changes_behaviour()
    {
        var ft = new FullTimeEmployee("Arjun", 80000m);
        var ct = new Contractor("Sneha", 1500m) { HoursWorked = 40 };

        Assert.Equal(80000m, ft.CalculateMonthlyPay());
        Assert.Equal(60000m, ct.CalculateMonthlyPay());
        Assert.Equal("Full-Time", ft.Designation());
        Assert.Equal("Contractor", ct.Designation());
    }

    [Fact]
    public void Polymorphism_treat_subclasses_uniformly()
    {
        var staff = new List<Employee>
        {
            new FullTimeEmployee("Arjun", 80000m),
            new FullTimeEmployee("Meera", 90000m),
            new Contractor("Sneha", 1500m) { HoursWorked = 40 }
        };
        Assert.Equal(80000m + 90000m + 60000m, Payroll.TotalPay(staff));
    }

    [Fact]
    public void Abstraction_interface_lets_unrelated_types_be_used_uniformly()
    {
        var order = new Order();
        Assert.True(order.Pay(500m, new UpiPayment("priya@upi")));
        Assert.True(order.Pay(500m, new CardPayment("4242")));
        Assert.False(order.Pay(0m, new UpiPayment("priya@upi")));
    }
}
