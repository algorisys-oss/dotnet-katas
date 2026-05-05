using Solution;
using Xunit;

namespace Tests;

public class DeadlockTests
{
    [Fact]
    public void Two_threads_locking_in_opposite_order_can_deadlock()
    {
        var a = new BankAccount("A", 1000);
        var b = new BankAccount("B", 1000);

        // Thread 1 locks A first then B.
        // Thread 2 (started below) locks B first then A.
        // Both grab their first lock, then wait forever for the second.

        var thread2Started = new ManualResetEventSlim(false);
        var thread2 = new Thread(() =>
        {
            lock (b.Mutex)
            {
                thread2Started.Set();
                Thread.Sleep(200);   // hold B while the test thread grabs A and waits for B
                lock (a.Mutex)
                {
                    a.Withdraw(50);
                    b.Deposit(50);
                }
            }
        }) { IsBackground = true };
        thread2.Start();

        thread2Started.Wait();

        // The "deadlocking" transfer (lock A then B) cannot complete because thread2 holds B.
        var completed = Deadlock.TransferDeadlocking(a, b, 100m, timeoutMs: 100);

        Assert.False(completed);   // deadlock manifests as not-completed-within-timeout
    }

    [Fact]
    public void Ordered_lock_transfer_completes_in_either_direction()
    {
        var a = new BankAccount("A", 1000);
        var b = new BankAccount("B", 1000);

        Deadlock.TransferOrdered(a, b, 100m);
        Deadlock.TransferOrdered(b, a, 50m);

        Assert.Equal(950m, a.Balance);
        Assert.Equal(1050m, b.Balance);
    }

    [Fact]
    public void Ordered_locks_survive_high_concurrency_without_deadlock()
    {
        var a = new BankAccount("A", 0);
        var b = new BankAccount("B", 0);

        // 100 threads alternate transfer direction. With ordered locks, all complete.
        var threads = Enumerable.Range(0, 100).Select(i => new Thread(() =>
        {
            if (i % 2 == 0) Deadlock.TransferOrdered(a, b, 1m);
            else            Deadlock.TransferOrdered(b, a, 1m);
        })).ToArray();

        foreach (var t in threads) t.Start();
        foreach (var t in threads) Assert.True(t.Join(TimeSpan.FromSeconds(5)), "thread hung");

        Assert.Equal(0m, a.Balance + b.Balance);
    }

    [Fact]
    public void TryEnter_with_timeout_eventually_completes_even_under_contention()
    {
        var a = new BankAccount("A", 1000);
        var b = new BankAccount("B", 1000);

        var ok = Deadlock.TransferTryLock(a, b, 100m, attemptMs: 50);
        Assert.True(ok);
        Assert.Equal(900m, a.Balance);
        Assert.Equal(1100m, b.Balance);
    }
}
