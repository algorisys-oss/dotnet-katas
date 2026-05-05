namespace Solution;

public class BankAccount
{
    public string Name { get; }
    public decimal Balance { get; private set; }
    public readonly Lock Mutex = new();

    public BankAccount(string name, decimal balance) { Name = name; Balance = balance; }

    public void Deposit(decimal amount) { Balance += amount; }
    public void Withdraw(decimal amount) { Balance -= amount; }
}

public static class Deadlock
{
    // BROKEN: Two threads, two accounts, locks taken in different orders → deadlock.
    // Returns true if the transfer completed before timeout, false if it deadlocked.
    public static bool TransferDeadlocking(BankAccount from, BankAccount to, decimal amount, int timeoutMs)
    {
        var done = new ManualResetEventSlim(false);
        Exception? error = null;

        var t = new Thread(() =>
        {
            try
            {
                lock (from.Mutex)
                {
                    Thread.Sleep(50);   // pause to let the other thread grab `to`
                    lock (to.Mutex)
                    {
                        from.Withdraw(amount);
                        to.Deposit(amount);
                    }
                }
                done.Set();
            }
            catch (Exception ex) { error = ex; done.Set(); }
        });

        t.IsBackground = true;
        t.Start();
        var completed = done.Wait(timeoutMs);
        if (error is not null) throw error;
        return completed;
    }

    // FIXED: Always lock in a deterministic order — by some stable key (here, account name).
    // No matter which thread starts first, both grab the same lock first → no deadlock.
    public static void TransferOrdered(BankAccount from, BankAccount to, decimal amount)
    {
        var (first, second) = string.CompareOrdinal(from.Name, to.Name) < 0
            ? (from, to)
            : (to, from);

        lock (first.Mutex)
        lock (second.Mutex)
        {
            from.Withdraw(amount);
            to.Deposit(amount);
        }
    }

    // ALTERNATIVE FIX: Monitor.TryEnter with a timeout — back off and retry instead of waiting forever.
    public static bool TransferTryLock(BankAccount from, BankAccount to, decimal amount, int attemptMs)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            bool gotFirst = false;
            bool gotSecond = false;
            try
            {
                gotFirst = Monitor.TryEnter(from.Mutex, attemptMs);
                if (!gotFirst) continue;

                gotSecond = Monitor.TryEnter(to.Mutex, attemptMs);
                if (!gotSecond) { Monitor.Exit(from.Mutex); gotFirst = false; continue; }

                from.Withdraw(amount);
                to.Deposit(amount);
                return true;
            }
            finally
            {
                if (gotSecond) Monitor.Exit(to.Mutex);
                if (gotFirst) Monitor.Exit(from.Mutex);
            }
        }
        return false;   // gave up
    }
}
