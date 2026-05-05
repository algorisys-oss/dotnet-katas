namespace Solution;

// VALUE OBJECT — defined by its values, not identity. Immutable. Equal by value.
public sealed record Money(decimal Amount, string Currency)
{
    public static Money Inr(decimal amount) => new(amount, "INR");
    public static Money Usd(decimal amount) => new(amount, "USD");

    public Money Add(Money other)
    {
        if (Currency != other.Currency) throw new InvalidOperationException("Cannot add different currencies");
        return new Money(Amount + other.Amount, Currency);
    }
}

public sealed record EmailAddress
{
    public string Value { get; }
    public EmailAddress(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !raw.Contains('@'))
            throw new ArgumentException($"Invalid email: {raw}");
        Value = raw.Trim().ToLowerInvariant();
    }
    public override string ToString() => Value;
}

// ENTITY — has stable identity. Equality by Id, not by attribute values.
public class Customer
{
    public int Id { get; }
    public EmailAddress Email { get; private set; }
    public string Name { get; private set; }

    public Customer(int id, EmailAddress email, string name)
    {
        Id = id;
        Email = email;
        Name = name;
    }

    public void ChangeName(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new ArgumentException("Name required");
        Name = newName;
    }

    public override bool Equals(object? obj) => obj is Customer c && Id == c.Id;
    public override int GetHashCode() => Id.GetHashCode();
}

// AGGREGATE — root entity that owns child entities and value objects.
// Outside code interacts ONLY through the aggregate root; invariants are
// enforced inside.
public class OrderItem
{
    public int Id { get; }
    public string ProductCode { get; }
    public int Quantity { get; private set; }
    public Money UnitPrice { get; }

    public OrderItem(int id, string productCode, int quantity, Money unitPrice)
    {
        if (quantity <= 0) throw new ArgumentException("Quantity must be > 0");
        Id = id;
        ProductCode = productCode;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    internal void IncreaseQuantity(int delta)
    {
        if (delta <= 0) throw new ArgumentException("delta must be > 0");
        Quantity += delta;
    }
}

public class Order   // ← aggregate root
{
    private readonly List<OrderItem> _items = new();
    public int Id { get; }
    public int CustomerId { get; }
    public IReadOnlyList<OrderItem> Items => _items;
    public OrderStatus Status { get; private set; }

    public Order(int id, int customerId)
    {
        Id = id;
        CustomerId = customerId;
        Status = OrderStatus.Draft;
    }

    public void AddItem(string productCode, int quantity, Money unitPrice)
    {
        EnsureMutable();

        var existing = _items.FirstOrDefault(i => i.ProductCode == productCode);
        if (existing is not null)
        {
            existing.IncreaseQuantity(quantity);
            return;
        }
        _items.Add(new OrderItem(_items.Count + 1, productCode, quantity, unitPrice));
    }

    public Money Total()
    {
        if (_items.Count == 0) return new Money(0, "INR");
        var currency = _items[0].UnitPrice.Currency;
        var total = _items.Aggregate(0m, (sum, it) => sum + (it.UnitPrice.Amount * it.Quantity));
        return new Money(total, currency);
    }

    public void Submit()
    {
        EnsureMutable();
        if (_items.Count == 0) throw new InvalidOperationException("Cannot submit empty order");
        Status = OrderStatus.Submitted;
    }

    private void EnsureMutable()
    {
        if (Status != OrderStatus.Draft)
            throw new InvalidOperationException($"Cannot modify a {Status} order");
    }
}

public enum OrderStatus { Draft, Submitted, Shipped, Cancelled }
