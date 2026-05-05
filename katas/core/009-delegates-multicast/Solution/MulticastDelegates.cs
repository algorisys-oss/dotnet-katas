namespace Solution;

public delegate int Op(int x);

public static class MulticastDelegates
{
    public static int InvokeAll(Op chain, int input) => chain(input);

    public static IReadOnlyList<int> InvokeEachInChain(Op chain, int input) =>
        chain.GetInvocationList()
             .Cast<Op>()
             .Select(d => d(input))
             .ToList();

    public static Op BuildChain(params Op[] ops)
    {
        Op? combined = null;
        foreach (var op in ops) combined += op;
        return combined!;
    }

    public static int InvocationCount(Delegate? d) =>
        d?.GetInvocationList().Length ?? 0;

    public static int CountSubscribers<T>(Action<T>? handler) =>
        handler?.GetInvocationList().Length ?? 0;

    public static int RaiseAndCount(Action<int>? handler, int value)
    {
        if (handler is null) return 0;
        int n = 0;
        foreach (Action<int> h in handler.GetInvocationList())
        {
            h(value);
            n++;
        }
        return n;
    }
}
