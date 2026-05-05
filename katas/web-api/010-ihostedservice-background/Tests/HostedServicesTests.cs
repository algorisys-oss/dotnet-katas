using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Solution;
using Xunit;

namespace Tests;

public class HostedServicesTests
{
    [Fact]
    public async Task IHostedService_StartAsync_and_StopAsync_fire_on_lifecycle()
    {
        var svc = new HeartbeatService();

        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(s => s.AddSingleton<IHostedService>(svc))
            .Build();

        await host.StartAsync();
        Assert.Equal(1, svc.StartCalls);
        Assert.Equal(0, svc.StopCalls);

        await host.StopAsync();
        Assert.Equal(1, svc.StopCalls);
    }

    [Fact]
    public async Task BackgroundService_runs_until_stop_then_observes_cancellation()
    {
        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(s =>
            {
                s.AddSingleton<CounterBackgroundService>();
                s.AddHostedService(sp => sp.GetRequiredService<CounterBackgroundService>());
            })
            .Build();

        var svc = host.Services.GetRequiredService<CounterBackgroundService>();

        await host.StartAsync();
        await Task.Delay(80);                // let it tick a few times
        await host.StopAsync();

        Assert.True(svc.Iterations >= 1, $"iterations = {svc.Iterations}");
        Assert.True(svc.RanGracefulShutdown);
    }

    [Fact]
    public async Task Queue_processor_handles_enqueued_work()
    {
        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(s =>
            {
                s.AddSingleton<TaskQueue>();
                s.AddSingleton<QueueProcessor>();
                s.AddHostedService(sp => sp.GetRequiredService<QueueProcessor>());
            })
            .Build();

        var queue = host.Services.GetRequiredService<TaskQueue>();
        var proc = host.Services.GetRequiredService<QueueProcessor>();

        await host.StartAsync();

        var counter = 0;
        await queue.EnqueueAsync(async _ => { await Task.Yield(); Interlocked.Increment(ref counter); });
        await queue.EnqueueAsync(async _ => { await Task.Yield(); Interlocked.Increment(ref counter); });
        await queue.EnqueueAsync(async _ => { await Task.Yield(); Interlocked.Increment(ref counter); });

        // Wait for items to drain.
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (proc.Processed < 3 && DateTime.UtcNow < deadline) await Task.Delay(20);

        await host.StopAsync();

        Assert.Equal(3, proc.Processed);
        Assert.Equal(3, counter);
    }
}
