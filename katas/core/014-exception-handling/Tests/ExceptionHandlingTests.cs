using Solution;
using Xunit;

namespace Tests;

public class ExceptionHandlingTests
{
    [Fact]
    public void Successful_transfer_updates_both_balances()
    {
        var t = new FundsTransfer(1000m, 500m);
        t.Transfer(300m);
        Assert.Equal(700m, t.SourceBalance);
        Assert.Equal(800m, t.DestBalance);
        Assert.True(t.ResourceClosed);
    }

    [Fact]
    public void Finally_runs_even_when_try_throws()
    {
        var t = new FundsTransfer(100m, 0m);
        Assert.Throws<InsufficientBalanceException>(() => t.Transfer(500m));
        Assert.True(t.ResourceClosed);   // finally fired despite the throw
    }

    [Fact]
    public void Custom_exception_carries_domain_data()
    {
        var t = new FundsTransfer(100m, 0m);
        var ex = Assert.Throws<InsufficientBalanceException>(() => t.Transfer(500m));
        Assert.Equal(500m, ex.RequestedAmount);
        Assert.Equal(100m, ex.AvailableBalance);
    }

    private static void OriginalFailingMethod() =>
        throw new InvalidOperationException("original");

    [Fact]
    public void Throw_preserves_stack_throw_ex_does_not()
    {
        InvalidOperationException badEx = null!;
        InvalidOperationException goodEx = null!;
        try { FundsTransfer.RethrowBad(OriginalFailingMethod); } catch (InvalidOperationException ex) { badEx = ex; }
        try { FundsTransfer.RethrowGood(OriginalFailingMethod); } catch (InvalidOperationException ex) { goodEx = ex; }

        // The "good" path's stack trace includes the original method (OriginalFailingMethod).
        // The "bad" path's stack trace was reset at the `throw ex` line, so it does NOT.
        Assert.Contains("OriginalFailingMethod", goodEx.StackTrace ?? "");
        Assert.DoesNotContain("OriginalFailingMethod", badEx.StackTrace ?? "");
    }

    [Fact]
    public void Wrapping_preserves_cause_in_InnerException()
    {
        Action causeOriginal = () => { throw new InsufficientBalanceException(1, 0); };
        var ex = Assert.Throws<InvalidOperationException>(
            () => FundsTransfer.RethrowWrapped(causeOriginal));
        Assert.IsType<InsufficientBalanceException>(ex.InnerException);
    }

    [Fact]
    public void Exception_filter_runs_only_when_predicate_matches()
    {
        Action smallOverdraw = () => throw new InsufficientBalanceException(500, 100);
        Action bigOverdraw = () => throw new InsufficientBalanceException(2_00_000, 1000);
        Action badArg = () => throw new ArgumentException("bad");

        Assert.Equal("overdraw", FundsTransfer.ClassifyError(smallOverdraw));
        Assert.Equal("high-value-overdraw", FundsTransfer.ClassifyError(bigOverdraw));
        Assert.Equal("bad-input", FundsTransfer.ClassifyError(badArg));
    }
}
