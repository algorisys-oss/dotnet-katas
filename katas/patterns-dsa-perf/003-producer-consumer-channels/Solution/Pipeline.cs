using System.Threading.Channels;

namespace Solution;

public sealed class Pipeline : IAsyncDisposable
{
    private readonly Channel<string> _channel;
    private readonly Task _worker;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<string, Task> _handle;

    public int Processed { get; private set; }

    public Pipeline(int capacity, Func<string, Task> handle)
    {
        _handle = handle;
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        _worker = Task.Run(ConsumeAsync);
    }

    public ValueTask EnqueueAsync(string msg, CancellationToken ct = default)
        => _channel.Writer.WriteAsync(msg, ct);

    public bool TryEnqueue(string msg) => _channel.Writer.TryWrite(msg);

    private async Task ConsumeAsync()
    {
        try
        {
            await foreach (var msg in _channel.Reader.ReadAllAsync(_cts.Token))
            {
                await _handle(msg);
                Processed++;
            }
        }
        catch (OperationCanceledException) { /* graceful shutdown */ }
    }

    private int _disposed;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _channel.Writer.TryComplete();
        try { await _worker; } catch { /* swallow */ }
        _cts.Dispose();
    }
}
