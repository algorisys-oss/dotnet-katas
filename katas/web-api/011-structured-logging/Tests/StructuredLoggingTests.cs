using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Solution;
using Xunit;

namespace Tests;

public class StructuredLoggingTests
{
    private sealed class TestLog : ILogger
    {
        public List<(LogLevel Level, EventId Id, string Message, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries = new();
        public List<List<object?>> Scopes = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            var props = state as IEnumerable<KeyValuePair<string, object?>>;
            Scopes.Add(props?.Cast<object?>().ToList() ?? new List<object?> { state });
            return new NullDisposable();
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var msg = formatter(state, exception);
            var props = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToList()
                ?? new List<KeyValuePair<string, object?>>();
            Entries.Add((logLevel, eventId, msg, props));
        }

        private sealed class NullDisposable : IDisposable { public void Dispose() { } }
    }

    private sealed class TestLogFactory : ILoggerFactory
    {
        public TestLog Last { get; private set; } = new();
        public ILogger CreateLogger(string categoryName) { Last = new TestLog(); return Last; }
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
    }

    [Fact]
    public void Template_logging_preserves_structured_properties()
    {
        var sink = new TestLog();
        var logger = new SinkLogger<OrderService>(sink);
        var svc = new OrderService(logger);

        svc.PlaceOrder(new OrderPlaced(42, "alex", 1500m));

        var entry = sink.Entries.Single();
        Assert.Contains(entry.State, kv => kv.Key == "OrderId" && Equals(kv.Value, 42));
        Assert.Contains(entry.State, kv => kv.Key == "Customer" && Equals(kv.Value, "alex"));
        Assert.Contains(entry.State, kv => kv.Key == "Amount" && Equals(kv.Value, 1500m));
    }

    [Fact]
    public void Source_generated_logger_emits_typed_event_id()
    {
        var sink = new TestLog();
        var logger = new SinkLogger<OrderService>(sink);
        var svc = new OrderService(logger);

        svc.PlaceOrderHighPerf(new OrderPlaced(7, "priya", 99m));

        var entry = sink.Entries.Single();
        Assert.Equal(1001, entry.Id.Id);
        Assert.Contains("Order placed", entry.Message);
    }

    [Fact]
    public void String_interpolation_logging_loses_property_structure()
    {
        var sink = new TestLog();
        var logger = new SinkLogger<OrderService>(sink);
        var svc = new OrderService(logger);

        svc.PlaceOrderBadLogging(new OrderPlaced(99, "bob", 250m));

        var entry = sink.Entries.Single();
        // The interpolation produced one opaque string; no named OrderId / Customer / Amount.
        var keys = entry.State.Select(kv => kv.Key).ToList();
        Assert.DoesNotContain("OrderId", keys);
        Assert.DoesNotContain("Customer", keys);
    }

    [Fact]
    public void Scope_attaches_properties_to_inner_log_calls()
    {
        var sink = new TestLog();
        var logger = new SinkLogger<OrderService>(sink);
        var svc = new OrderService(logger);

        svc.ProcessBatch(new[]
        {
            new OrderPlaced(1, "a", 10m),
            new OrderPlaced(2, "b", 20m)
        }, "trace-xyz");

        Assert.Equal(2, sink.Entries.Count);
        Assert.Single(sink.Scopes);
        // The scope was opened with TraceId = "trace-xyz".
        var scope = sink.Scopes[0];
        Assert.Contains(scope, p =>
            p is KeyValuePair<string, object?> kv && kv.Key == "TraceId" && Equals(kv.Value, "trace-xyz"));
    }

    private sealed class SinkLogger<T>(TestLog sink) : ILogger<T>
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => sink.BeginScope(state);
        public bool IsEnabled(LogLevel logLevel) => sink.IsEnabled(logLevel);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            sink.Log(logLevel, eventId, state, exception, formatter);
    }
}
