namespace Solution;

// Custom exception — used for domain-specific failures.
public class InsufficientBalanceException : Exception
{
    public decimal RequestedAmount { get; }
    public decimal AvailableBalance { get; }

    public InsufficientBalanceException(decimal requested, decimal available)
        : base($"Cannot withdraw {requested}; only {available} available")
    {
        RequestedAmount = requested;
        AvailableBalance = available;
    }
}

public class FundsTransfer
{
    public decimal SourceBalance { get; private set; }
    public decimal DestBalance { get; private set; }
    public bool ResourceClosed { get; private set; }

    public FundsTransfer(decimal source, decimal dest)
    {
        SourceBalance = source;
        DestBalance = dest;
    }

    public void Transfer(decimal amount)
    {
        try
        {
            if (amount <= 0) throw new ArgumentException("Amount must be positive", nameof(amount));
            if (amount > SourceBalance)
                throw new InsufficientBalanceException(amount, SourceBalance);

            SourceBalance -= amount;
            DestBalance += amount;
        }
        finally
        {
            // finally runs whether the try succeeded, threw, or returned early.
            // Use it to release resources (DB connections, file handles, locks).
            ResourceClosed = true;
        }
    }

    // WRONG way to rethrow — destroys the original stack trace.
    public static void RethrowBad(Action body)
    {
        try { body(); }
        catch (Exception ex) { throw ex; }      // ← stack trace reset to THIS line
    }

    // RIGHT way — preserves original stack trace.
    public static void RethrowGood(Action body)
    {
        try { body(); }
        catch (Exception)
        {
            // log, then rethrow with the original trace intact.
            throw;
        }
    }

    // Throw a new exception WRAPPING the original — preserves cause via InnerException.
    public static void RethrowWrapped(Action body)
    {
        try { body(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Transfer failed", ex);
        }
    }

    // Exception filter (when clause) — only catch when the predicate is true.
    public static string ClassifyError(Action body)
    {
        try { body(); return "ok"; }
        catch (InsufficientBalanceException ex) when (ex.RequestedAmount > 1_00_000) { return "high-value-overdraw"; }
        catch (InsufficientBalanceException) { return "overdraw"; }
        catch (ArgumentException) { return "bad-input"; }
    }
}
