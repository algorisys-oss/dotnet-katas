using Solution;
using Xunit;

namespace Tests;

public class ExtensionsTests
{
    [Fact]
    public void Instance_method_wins_over_same_name_extension()
    {
        Assert.Equal("hello from instance, world", CallSites.CallHelloOnInstance());
    }

    [Fact]
    public void Extension_can_be_called_via_static_form_explicitly()
    {
        Assert.Equal("hello from extension, world", CallSites.CallHelloAsExtensionExplicitly());
    }

    [Fact]
    public void Extension_method_can_be_invoked_on_a_null_reference()
    {
        // Extension methods are static — `this` binding does not throw on null.
        Assert.Equal(0, CallSites.LengthOrZeroOnNull());
    }

    [Fact]
    public void Generic_extension_infers_type_argument()
    {
        Assert.Equal("[answer]42", CallSites.TaggedInt());
    }

    [Fact]
    public void Static_invocation_form_disambiguates_when_multiple_extensions_apply()
    {
        // Compile-time check — if this compiles, the explicit static form works.
        var s = GreeterExtensions.Tagged(123, "n");
        Assert.Equal("[n]123", s);
    }
}
