namespace Solution;

// Cold start mitigations are mostly architecture / config choices, not code.
// This kata's code shows the idempotent-init pattern, which makes warm-start
// safe and cold-start measurable.

public sealed class FunctionContext
{
    public bool IsColdStart { get; init; }
    public TimeSpan StartupDuration { get; init; }
    public DateTimeOffset Now { get; init; }
}

// "Function" — represents a Lambda / Azure Functions handler.
// init runs once per cold start (per process); the handler runs every invocation.
public class StatelessFunction
{
    private static readonly object _initLock = new();
    private static bool _initialised;
    private static DateTimeOffset _initialisedAt;
    private static int _coldStartCount;

    public int InvocationCount { get; private set; }

    // Idempotent init — runs at most once per process. Cold start triggers it;
    // warm invocations skip it and pay only the per-invocation cost.
    public static FunctionContext EnsureInitialised(Func<TimeSpan>? simulateInit = null)
    {
        lock (_initLock)
        {
            if (_initialised)
                return new FunctionContext
                {
                    IsColdStart = false,
                    StartupDuration = TimeSpan.Zero,
                    Now = DateTimeOffset.UtcNow
                };

            var initCost = simulateInit?.Invoke() ?? TimeSpan.FromMilliseconds(500);
            _initialised = true;
            _initialisedAt = DateTimeOffset.UtcNow;
            Interlocked.Increment(ref _coldStartCount);

            return new FunctionContext
            {
                IsColdStart = true,
                StartupDuration = initCost,
                Now = _initialisedAt
            };
        }
    }

    public static int ColdStartCount => Volatile.Read(ref _coldStartCount);

    public static void ResetForTests()
    {
        lock (_initLock) { _initialised = false; _coldStartCount = 0; }
    }

    public string Invoke(string input)
    {
        InvocationCount++;
        return $"processed:{input}";
    }
}
