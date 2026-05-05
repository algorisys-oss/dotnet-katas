using Solution;
using Xunit;

namespace Tests;

public class EqualityTests
{
    [Fact]
    public void Default_class_compares_references_so_two_identical_instances_are_not_equal()
    {
        var a = new CustomerDefault { Id = 1, Email = "x@y.com" };
        var b = new CustomerDefault { Id = 1, Email = "x@y.com" };
        Assert.False(a == b);          // reference compare
        Assert.False(a.Equals(b));
        Assert.False(ReferenceEquals(a, b));
    }

    [Fact]
    public void Default_class_same_reference_is_equal_to_itself()
    {
        var a = new CustomerDefault { Id = 1, Email = "x@y.com" };
        var b = a;
        Assert.True(a == b);
        Assert.True(a.Equals(b));
    }

    [Fact]
    public void Custom_equality_uses_business_key_id()
    {
        var a = new CustomerById { Id = 5, Email = "old@example.com" };
        var b = new CustomerById { Id = 5, Email = "new@example.com" };  // same id, different email
        Assert.True(a == b);           // overridden ==
        Assert.True(a.Equals(b));      // overridden Equals
        Assert.Equal(a.GetHashCode(), b.GetHashCode());   // hash contract holds
    }

    [Fact]
    public void Custom_equality_handles_null_safely()
    {
        CustomerById? a = null;
        CustomerById? b = null;
        var c = new CustomerById { Id = 1, Email = "x" };

        Assert.True(a == b);           // both null → equal
        Assert.False(a == c);          // null != non-null
        Assert.False(c == a);          // symmetric
    }

    [Fact]
    public void Custom_equality_HashSet_dedupes_by_id()
    {
        var set = new HashSet<CustomerById>
        {
            new() { Id = 1, Email = "a@x" },
            new() { Id = 1, Email = "b@x" },     // same id → duplicate
            new() { Id = 2, Email = "c@x" }
        };
        Assert.Equal(2, set.Count);
    }

    [Fact]
    public void Record_provides_value_equality_for_all_properties()
    {
        var a = new CustomerRecord(1, "x@y.com");
        var b = new CustomerRecord(1, "x@y.com");
        var c = new CustomerRecord(1, "z@y.com");

        Assert.True(a == b);           // every property matches
        Assert.False(a == c);          // email differs
    }

    [Fact]
    public void Struct_default_equality_compares_field_values()
    {
        var a = new PointStruct(1, 2);
        var b = new PointStruct(1, 2);
        Assert.True(a.Equals(b));      // built-in value equality
    }
}
