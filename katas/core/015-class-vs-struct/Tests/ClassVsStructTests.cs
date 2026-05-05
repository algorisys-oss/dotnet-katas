using Solution;
using Xunit;

namespace Tests;

public class ClassVsStructTests
{
    [Fact]
    public void Class_assignment_aliases_so_mutation_through_one_reference_is_visible_through_another()
    {
        var a = new PointClass { X = 1, Y = 2 };
        var b = a;
        b.X = 99;
        Assert.Equal(99, a.X);   // a and b point to the same heap object
    }

    [Fact]
    public void Struct_assignment_copies_so_mutation_is_independent()
    {
        var a = new PointStruct(1, 2);
        var b = a;
        b.X = 99;
        Assert.Equal(1, a.X);    // a is unchanged
        Assert.Equal(99, b.X);
    }

    [Fact]
    public void Struct_passed_by_value_caller_is_untouched()
    {
        var a = new PointStruct(1, 2);
        var returned = CopySemantics.PassByValue(a);
        Assert.Equal(1, a.X);          // caller untouched
        Assert.Equal(999, returned.X); // method's local copy returned
    }

    [Fact]
    public void Struct_passed_by_ref_mutates_caller()
    {
        var a = new PointStruct(1, 2);
        CopySemantics.PassByRef(ref a);
        Assert.Equal(999, a.X);
    }

    [Fact]
    public void Class_default_is_null()
    {
        PointClass? p = default;
        Assert.Null(p);
    }

    [Fact]
    public void Struct_default_is_zeroed_value_not_null()
    {
        PointStruct p = default;
        Assert.Equal(0, p.X);
        Assert.Equal(0, p.Y);
    }

    [Fact]
    public void Readonly_struct_fields_cannot_be_modified()
    {
        var p = new ReadonlyPoint(1, 2);
        // p.X = 5;  // would not compile — fields are init-only.
        Assert.Equal(1, p.X);
        Assert.Equal(2, p.Y);
    }

    [Fact]
    public void Equality_default_class_compares_references()
    {
        var a = new PointClass { X = 1, Y = 2 };
        var b = new PointClass { X = 1, Y = 2 };
        Assert.False(a.Equals(b));     // reference equality (different objects)
        Assert.False(ReferenceEquals(a, b));
    }

    [Fact]
    public void Equality_default_struct_compares_field_values()
    {
        var a = new PointStruct(1, 2);
        var b = new PointStruct(1, 2);
        Assert.True(a.Equals(b));      // value equality (same field values)
    }
}
