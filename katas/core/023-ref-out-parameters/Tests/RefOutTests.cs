using Solution;
using Xunit;

namespace Tests;

public class RefOutTests
{
    [Fact]
    public void Ref_modifies_callers_variable_in_place()
    {
        int counter = 5;
        RefOut.Increment(ref counter);
        Assert.Equal(6, counter);

        RefOut.Increment(ref counter);
        RefOut.Increment(ref counter);
        Assert.Equal(8, counter);
    }

    [Fact]
    public void Out_assigns_uninitialised_caller_variables()
    {
        RefOut.DivMod(17, 5, out var q, out var r);
        Assert.Equal(3, q);
        Assert.Equal(2, r);
    }

    [Fact]
    public void TryParse_pattern_assigns_out_in_both_success_and_failure_paths()
    {
        Assert.True(RefOut.TryParseTemperature("23.5", out var c1));
        Assert.Equal(23.5, c1);

        Assert.False(RefOut.TryParseTemperature("not-a-number", out var c2));
        Assert.Equal(0, c2);   // out must be assigned even on failure
    }

    [Fact]
    public void Tuple_return_is_cleaner_than_out_for_normal_returns()
    {
        var (q, r) = RefOut.DivModTuple(17, 5);
        Assert.Equal(3, q);
        Assert.Equal(2, r);
    }

    [Fact]
    public void Ref_string_lets_method_REASSIGN_the_caller_variable()
    {
        var s = "hello";
        RefOut.ReplaceWithUpper(ref s);
        Assert.Equal("HELLO", s);
    }

    [Fact]
    public void Without_ref_assignment_in_method_does_not_affect_caller()
    {
        var s = "hello";
        RefOut.TryReplaceWithUpperWithoutRef(s);
        Assert.Equal("hello", s);   // caller's variable untouched (string is immutable + passed by value)
    }

    [Fact]
    public void In_parameter_passes_struct_by_readonly_reference()
    {
        var a = new Point(0, 0);
        var b = new Point(3, 4);
        Assert.Equal(5.0, RefOut.Distance(in a, in b), 5);
        // 'in' makes the caller's struct immutable inside the method — no defensive copy needed.
    }

    [Fact]
    public void Caller_must_initialise_a_ref_variable_before_passing()
    {
        // ref requires initialisation (compiler enforces).
        int x = 10;
        RefOut.Increment(ref x);
        Assert.Equal(11, x);

        // out does NOT require initialisation — assignment happens inside the method.
        // Compile would fail if DivMod didn't assign both q and r before returning.
        RefOut.DivMod(7, 2, out int qq, out int rr);
        Assert.Equal(3, qq);
        Assert.Equal(1, rr);
    }
}
