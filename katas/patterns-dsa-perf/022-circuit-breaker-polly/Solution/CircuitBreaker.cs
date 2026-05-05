using Polly;
using Polly.CircuitBreaker;

namespace Solution;

public class FlakyService
{
    public int Calls { get; private set; }
    public bool ShouldThrow { get; set; } = true;

    public Task<string> CallAsync(CancellationToken ct = default)
    {
        Calls++;
        if (ShouldThrow) throw new HttpRequestException("downstream is down");
        return Task.FromResult("ok");
    }
}

public class ResilientClient
{
    private readonly FlakyService _service;
    private readonly ResiliencePipeline _pipeline;
    public CircuitState LastObservedState { get; private set; } = CircuitState.Closed;

    public ResilientClient(FlakyService service, int failureThreshold = 3, int breakSeconds = 1)
    {
        _service = service;
        _pipeline = new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = 1.0,
                MinimumThroughput = failureThreshold,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = TimeSpan.FromSeconds(breakSeconds),
                ShouldHandle = new PredicateBuilder().Handle<HttpRequestException>(),
                OnOpened = args =>
                {
                    LastObservedState = CircuitState.Open;
                    return ValueTask.CompletedTask;
                },
                OnClosed = args =>
                {
                    LastObservedState = CircuitState.Closed;
                    return ValueTask.CompletedTask;
                },
                OnHalfOpened = args =>
                {
                    LastObservedState = CircuitState.HalfOpen;
                    return ValueTask.CompletedTask;
                }
            })
            .Build();
    }

    public async Task<string> CallAsync(CancellationToken ct = default) =>
        await _pipeline.ExecuteAsync(async token => await _service.CallAsync(token), ct);
}
