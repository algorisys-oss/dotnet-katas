using Microsoft.Extensions.Hosting;

namespace Solution;

// IHostedService — runs alongside the host. StartAsync fires on app start,
// StopAsync on graceful shutdown.
public class HeartbeatService : IHostedService
{
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        StartCalls++;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        return Task.CompletedTask;
    }
}

// BackgroundService — convenience base for long-running work loops.
// Override ExecuteAsync; the framework wires Start/Stop and a stoppingToken.
public class CounterBackgroundService : BackgroundService
{
    public int Iterations { get; private set; }
    public bool RanGracefulShutdown { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                Iterations++;
                await Task.Delay(20, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected — graceful shutdown signal.
        }
        finally
        {
            RanGracefulShutdown = true;
        }
    }
}

// Channel-driven worker — the pattern for "queue work from request handlers,
// process in the background".
public class TaskQueue
{
    private readonly System.Threading.Channels.Channel<Func<CancellationToken, Task>> _queue =
        System.Threading.Channels.Channel.CreateUnbounded<Func<CancellationToken, Task>>();

    public ValueTask EnqueueAsync(Func<CancellationToken, Task> work) =>
        _queue.Writer.WriteAsync(work);

    public IAsyncEnumerable<Func<CancellationToken, Task>> ReadAllAsync(CancellationToken ct) =>
        _queue.Reader.ReadAllAsync(ct);
}

public class QueueProcessor : BackgroundService
{
    private readonly TaskQueue _queue;
    public int Processed { get; private set; }

    public QueueProcessor(TaskQueue queue) => _queue = queue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var work in _queue.ReadAllAsync(stoppingToken))
            {
                await work(stoppingToken);
                Processed++;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // graceful shutdown
        }
    }
}
