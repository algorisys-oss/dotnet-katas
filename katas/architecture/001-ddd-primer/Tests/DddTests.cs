using Solution;
using Xunit;

namespace Tests;

public class DddTests
{
    [Fact]
    public void Value_object_equality_is_by_value()
    {
        Assert.Equal(Money.Inr(100), Money.Inr(100));
        Assert.NotEqual(Money.Inr(100), Money.Inr(200));
        Assert.NotEqual(Money.Inr(100), Money.Usd(100));
    }

    [Fact]
    public void Money_addition_validates_currency_match()
    {
        var sum = Money.Inr(100).Add(Money.Inr(50));
        Assert.Equal(Money.Inr(150), sum);

        Assert.Throws<InvalidOperationException>(() => Money.Inr(100).Add(Money.Usd(50)));
    }

    [Fact]
    public void Email_value_object_normalises_and_validates()
    {
        var email = new EmailAddress(" Priya@Example.COM ");
        Assert.Equal("priya@example.com", email.Value);

        Assert.Throws<ArgumentException>(() => new EmailAddress("not-an-email"));
        Assert.Throws<ArgumentException>(() => new EmailAddress(""));
    }

    [Fact]
    public void Entity_equality_is_by_identity()
    {
        var alex1 = new Customer(1, new EmailAddress("a@b.com"), "Alex");
        var alex2 = new Customer(1, new EmailAddress("a@b.com"), "Alex");
        var bob = new Customer(2, new EmailAddress("a@b.com"), "Alex");

        Assert.Equal(alex1, alex2);     // same id
        Assert.NotEqual(alex1, bob);    // different id, same attributes
    }

    [Fact]
    public void Aggregate_root_owns_invariants_for_its_children()
    {
        var order = new Order(id: 1, customerId: 42);

        order.AddItem("SKU-A", quantity: 2, unitPrice: Money.Inr(100));
        order.AddItem("SKU-A", quantity: 3, unitPrice: Money.Inr(100));   // merges
        order.AddItem("SKU-B", quantity: 1, unitPrice: Money.Inr(500));

        Assert.Equal(2, order.Items.Count);
        Assert.Equal(5, order.Items.First(i => i.ProductCode == "SKU-A").Quantity);
        Assert.Equal(Money.Inr(1000), order.Total());   // 5*100 + 1*500
    }

    [Fact]
    public void Aggregate_enforces_state_transitions()
    {
        var order = new Order(1, 42);
        order.AddItem("SKU-A", 1, Money.Inr(100));
        order.Submit();

        Assert.Equal(OrderStatus.Submitted, order.Status);
        Assert.Throws<InvalidOperationException>(() => order.AddItem("SKU-B", 1, Money.Inr(50)));
        Assert.Throws<InvalidOperationException>(() => order.Submit());
    }

    [Fact]
    public void Empty_order_cannot_be_submitted()
    {
        var order = new Order(1, 42);
        Assert.Throws<InvalidOperationException>(() => order.Submit());
    }
}
