using Polly.CircuitBreaker;
using Solution;
using Xunit;

namespace Tests;

public class CircuitBreakerTests
{
    [Fact]
    public async Task Circuit_opens_after_threshold_failures_and_short_circuits_subsequent_calls()
    {
        var svc = new FlakyService { ShouldThrow = true };
        var client = new ResilientClient(svc, failureThreshold: 3, breakSeconds: 1);

        // First 3 calls hit the service and fail.
        for (int i = 0; i < 3; i++)
            await Assert.ThrowsAsync<HttpRequestException>(() => client.CallAsync());

        Assert.Equal(3, svc.Calls);

        // 4th call short-circuits — circuit is open. Polly throws BrokenCircuitException
        // WITHOUT calling the service.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.CallAsync());
        Assert.Equal(3, svc.Calls);   // not incremented — circuit blocked the call
    }

    [Fact]
    public async Task Circuit_half_opens_after_break_duration_and_closes_on_success()
    {
        var svc = new FlakyService { ShouldThrow = true };
        var client = new ResilientClient(svc, failureThreshold: 3, breakSeconds: 1);

        // Trip the breaker.
        for (int i = 0; i < 3; i++)
            await Assert.ThrowsAsync<HttpRequestException>(() => client.CallAsync());
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.CallAsync());

        // Wait out the break duration.
        await Task.Delay(1100);

        // Service has recovered.
        svc.ShouldThrow = false;

        // Next call is allowed (half-open trial). Success closes the circuit.
        var result = await client.CallAsync();
        Assert.Equal("ok", result);
        Assert.Equal(CircuitState.Closed, client.LastObservedState);
    }

    [Fact]
    public async Task Half_open_failure_reopens_the_circuit_immediately()
    {
        var svc = new FlakyService { ShouldThrow = true };
        var client = new ResilientClient(svc, failureThreshold: 3, breakSeconds: 1);

        for (int i = 0; i < 3; i++)
            await Assert.ThrowsAsync<HttpRequestException>(() => client.CallAsync());

        await Task.Delay(1100);

        // Half-open trial fails — service still down.
        await Assert.ThrowsAsync<HttpRequestException>(() => client.CallAsync());
        Assert.Equal(CircuitState.Open, client.LastObservedState);

        // Subsequent call short-circuits again.
        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.CallAsync());
    }

    [Fact]
    public async Task Successful_calls_keep_the_circuit_closed()
    {
        var svc = new FlakyService { ShouldThrow = false };
        var client = new ResilientClient(svc);

        for (int i = 0; i < 10; i++)
            Assert.Equal("ok", await client.CallAsync());

        Assert.Equal(10, svc.Calls);
        Assert.Equal(CircuitState.Closed, client.LastObservedState);
    }
}
