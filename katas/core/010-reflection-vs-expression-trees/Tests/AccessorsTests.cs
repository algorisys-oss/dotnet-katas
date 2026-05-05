using Solution;
using Xunit;

namespace Tests;

public class AccessorsTests
{
    private static Customer Sample => new() { Id = 42, Name = "alex", Created = new DateTime(2024, 1, 1) };

    [Fact]
    public void Reflection_returns_property_value()
    {
        var c = Sample;
        Assert.Equal(42, Accessors.GetByReflection(c, "Id"));
        Assert.Equal("alex", Accessors.GetByReflection(c, "Name"));
    }

    [Fact]
    public void Reflection_throws_on_unknown_property()
    {
        Assert.Throws<ArgumentException>(() => Accessors.GetByReflection(Sample, "Missing"));
    }

    [Fact]
    public void Compiled_getter_returns_property_value()
    {
        var get = Accessors.CompileGetter<Customer>("Id");
        Assert.Equal(42, get(Sample));
    }

    [Fact]
    public void Compiled_getter_works_for_string_and_DateTime()
    {
        var name = Accessors.CompileGetter<Customer>("Name");
        var created = Accessors.CompileGetter<Customer>("Created");
        Assert.Equal("alex", name(Sample));
        Assert.Equal(new DateTime(2024, 1, 1), created(Sample));
    }

    [Fact]
    public void Cached_getter_returns_same_delegate_for_repeated_lookups()
    {
        var d1 = Accessors.GetterCache<Customer>.Get("Id");
        var d2 = Accessors.GetterCache<Customer>.Get("Id");
        Assert.Same(d1, d2);
    }

    [Fact]
    public void Reflection_and_compiled_agree_on_value()
    {
        var c = Sample;
        Assert.Equal(Accessors.GetByReflection(c, "Id"), Accessors.CompileGetter<Customer>("Id")(c));
        Assert.Equal(Accessors.GetByReflection(c, "Name"), Accessors.CompileGetter<Customer>("Name")(c));
    }
}
