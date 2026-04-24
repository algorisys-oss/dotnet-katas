namespace Solution;

public sealed class V1_Static
{
    public static readonly V1_Static Instance = new();
    public static int CtorCalls;
    private V1_Static() => Interlocked.Increment(ref CtorCalls);
}

public sealed class V3_Lazy
{
    private static readonly Lazy<V3_Lazy> _lazy = new(() => new V3_Lazy());
    public static V3_Lazy Instance => _lazy.Value;

    public static int CtorCalls;
    private V3_Lazy() => Interlocked.Increment(ref CtorCalls);
}

public sealed class V4_DoubleCheck
{
    private static volatile V4_DoubleCheck? _instance;
    private static readonly object _gate = new();
    public static V4_DoubleCheck Instance
    {
        get
        {
            if (_instance is null)
            {
                lock (_gate)
                {
                    if (_instance is null) _instance = new V4_DoubleCheck();
                }
            }
            return _instance;
        }
    }

    public static int CtorCalls;
    private V4_DoubleCheck() => Interlocked.Increment(ref CtorCalls);
}

public sealed class V5_NestedHolder
{
    public static V5_NestedHolder Instance => Holder.Value;

    public static int CtorCalls;
    private V5_NestedHolder() => Interlocked.Increment(ref CtorCalls);

    private static class Holder
    {
        internal static readonly V5_NestedHolder Value = new();
    }
}
