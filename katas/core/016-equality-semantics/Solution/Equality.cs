namespace Solution;

// Default class — `==` and `.Equals()` both compare references.
public class CustomerDefault
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
}

// Custom equality — overrides Equals + GetHashCode + ==/!= operators.
// Treat two customers as equal if their Ids match.
public class CustomerById : IEquatable<CustomerById>
{
    public int Id { get; set; }
    public string Email { get; set; } = "";

    public bool Equals(CustomerById? other) =>
        other is not null && Id == other.Id;

    public override bool Equals(object? obj) =>
        obj is CustomerById c && Equals(c);

    public override int GetHashCode() => Id.GetHashCode();

    public static bool operator ==(CustomerById? a, CustomerById? b) =>
        ReferenceEquals(a, b) || (a is not null && a.Equals(b));

    public static bool operator !=(CustomerById? a, CustomerById? b) => !(a == b);
}

// Record — value equality for FREE: == and Equals compare every property.
public record CustomerRecord(int Id, string Email);

// Struct — built-in value equality via reflection. Slow but correct.
public struct PointStruct
{
    public int X;
    public int Y;
    public PointStruct(int x, int y) { X = x; Y = y; }
}
