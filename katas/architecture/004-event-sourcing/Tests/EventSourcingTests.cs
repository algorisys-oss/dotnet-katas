using Solution;
using Xunit;

namespace Tests;

public class EventSourcingTests
{
    [Fact]
    public void Open_emits_AccountOpened_event_and_sets_initial_state()
    {
        var acc = BankAccount.Open("alex");

        Assert.NotEqual(Guid.Empty, acc.Id);
        Assert.Equal("alex", acc.Owner);
        Assert.Equal(0m, acc.Balance);
        Assert.False(acc.IsClosed);
        Assert.Single(acc.UncommittedEvents);
        Assert.IsType<AccountOpened>(acc.UncommittedEvents[0]);
    }

    [Fact]
    public void Operations_emit_events_in_order()
    {
        var acc = BankAccount.Open("alex");
        acc.Deposit(1000);
        acc.Withdraw(300);

        Assert.Equal(700m, acc.Balance);
        Assert.Equal(3, acc.UncommittedEvents.Count);
        Assert.IsType<AccountOpened>(acc.UncommittedEvents[0]);
        Assert.IsType<MoneyDeposited>(acc.UncommittedEvents[1]);
        Assert.IsType<MoneyWithdrawn>(acc.UncommittedEvents[2]);
    }

    [Fact]
    public void State_can_be_reconstructed_from_event_history()
    {
        var acc = BankAccount.Open("alex");
        acc.Deposit(500);
        acc.Deposit(300);
        acc.Withdraw(200);

        var events = acc.UncommittedEvents.ToList();
        var rebuilt = BankAccount.FromHistory(events);

        Assert.Equal(acc.Id, rebuilt.Id);
        Assert.Equal(acc.Owner, rebuilt.Owner);
        Assert.Equal(acc.Balance, rebuilt.Balance);   // 600
        Assert.Equal(600m, rebuilt.Balance);
    }

    [Fact]
    public async Task Event_store_persists_and_replays_streams_per_aggregate()
    {
        var store = new InMemoryEventStore();

        var acc1 = BankAccount.Open("alex");
        acc1.Deposit(100);
        await store.AppendAsync(acc1.Id, acc1.UncommittedEvents, default);

        var acc2 = BankAccount.Open("priya");
        acc2.Deposit(500);
        await store.AppendAsync(acc2.Id, acc2.UncommittedEvents, default);

        var loaded1 = BankAccount.FromHistory(await store.ReadAsync(acc1.Id, default));
        var loaded2 = BankAccount.FromHistory(await store.ReadAsync(acc2.Id, default));

        Assert.Equal(100m, loaded1.Balance);
        Assert.Equal(500m, loaded2.Balance);
        Assert.Equal("alex", loaded1.Owner);
        Assert.Equal("priya", loaded2.Owner);
    }

    [Fact]
    public void Withdraw_more_than_balance_throws_and_does_not_emit_event()
    {
        var acc = BankAccount.Open("alex");
        acc.Deposit(100);
        var beforeCount = acc.UncommittedEvents.Count;

        Assert.Throws<InvalidOperationException>(() => acc.Withdraw(500));

        Assert.Equal(beforeCount, acc.UncommittedEvents.Count);   // no event emitted
        Assert.Equal(100m, acc.Balance);
    }

    [Fact]
    public void Closed_account_rejects_further_operations()
    {
        var acc = BankAccount.Open("alex");
        acc.Deposit(100);
        acc.Close("user request");

        Assert.True(acc.IsClosed);
        Assert.Throws<InvalidOperationException>(() => acc.Deposit(50));
        Assert.Throws<InvalidOperationException>(() => acc.Withdraw(50));
        Assert.Throws<InvalidOperationException>(() => acc.Close("again"));
    }

    [Fact]
    public void Audit_history_is_complete_and_immutable()
    {
        var acc = BankAccount.Open("alex");
        acc.Deposit(1000);
        acc.Withdraw(300);
        acc.Deposit(500);
        acc.Close("end of life");

        var events = acc.UncommittedEvents.ToList();

        // 5 events tell the full story; nothing was overwritten.
        // Open + Deposit + Withdraw + Deposit + Close = 5
        Assert.Equal(5, events.Count);
        Assert.Equal(1200m, acc.Balance);   // 1000 - 300 + 500
        Assert.True(acc.IsClosed);
    }
}
