---
id: "phase-06/005-async-streams"
title: "IAsyncEnumerable: Awaiting Between Elements"
phase: 6
sequence: 5
difficulty: "intermediate"
tags: ["async-streams", "iasyncenumerable", "streaming"]
prerequisites: ["phase-06/004-valuetask-and-allocation"]
estimated_minutes: 12
---

## Concept

`IEnumerable<T>` cannot await. `MoveNext()` returns `bool`, so an iterator that needs to hit
the network between elements has three bad options: block, buffer everything into a
`Task<List<T>>`, or invent a callback protocol.

`IAsyncEnumerable<T>` fixes it by making `MoveNextAsync()` return `ValueTask<bool>`. You
write `async IAsyncEnumerable<T>` with `yield return` inside, and consume with
`await foreach`. The result is a stream that is genuinely lazy *and* genuinely asynchronous:
one element at a time, with a thread-free wait between them.

The shape it replaces is `Task<List<T>>` — which forces the producer to finish everything
before the consumer sees anything, holds the whole result in memory, and cannot be cancelled
partway with any grace.

## Key Insight

> `Task<List<T>>` gives you everything, later. `IAsyncEnumerable<T>` gives you each item as
> soon as it exists, with no thread held in between.

## Experiment

```csharp
using System.Runtime.CompilerServices;
using System.Diagnostics;

static async IAsyncEnumerable<int> PagedAsync(
    [EnumeratorCancellation] CancellationToken ct = default)
{
    for (var page = 0; page < 4; page++)
    {
        await Task.Delay(100, ct);                    // simulate a round trip
        Console.WriteLine($"  [producer] fetched page {page}");
        foreach (var item in Enumerable.Range(page * 3, 3))
            yield return item;
    }
}

var sw = Stopwatch.StartNew();
await foreach (var item in PagedAsync())
{
    if (item == 0) Console.WriteLine($"  [consumer] first item at {sw.ElapsedMilliseconds} ms");
    if (item >= 4) { Console.WriteLine($"  [consumer] enough at item {item}"); break; }
}
Console.WriteLine($"stopped after {sw.ElapsedMilliseconds} ms — page 3 was never fetched");

// Cancellation flows in through WithCancellation thanks to [EnumeratorCancellation].
using var cts = new CancellationTokenSource(150);
try
{
    await foreach (var item in PagedAsync().WithCancellation(cts.Token))
        Console.WriteLine($"  got {item}");
}
catch (OperationCanceledException) { Console.WriteLine("cancelled cleanly"); }

// ConfigureAwait(false) has an async-stream form too.
await foreach (var _ in PagedAsync().ConfigureAwait(false)) break;
```

## Expected Output

```
  [producer] fetched page 0
  [consumer] first item at 126 ms
  [producer] fetched page 1
  [consumer] enough at item 4
stopped after 228 ms — page 3 was never fetched
  [producer] fetched page 0
  got 0
  got 1
  got 2
cancelled cleanly
  [producer] fetched page 0
```

The consumer saw its first item after one round trip, not four, and breaking out of the loop
stopped the producer — pages 2 and 3 were never requested. A `Task<List<int>>` version would
have taken 400 ms and fetched everything regardless.

## Challenge

1. Remove `[EnumeratorCancellation]` from the parameter and re-run the cancellation case. It
   silently stops working — explain what that attribute actually wires up.
2. Add a `finally` block inside the iterator that prints. Confirm it runs when the consumer
   `break`s, and explain which mechanism guarantees that.
3. Implement `Batch(this IAsyncEnumerable<T> src, int size)` returning
   `IAsyncEnumerable<T[]>`. Use it to turn per-item processing into batched writes.

## Deep Dive

`[EnumeratorCancellation]` exists because there are two places a token can enter: the one you
passed to `PagedAsync(ct)` when creating the enumerable, and the one passed to
`WithCancellation(ct)` when enumerating it. The attribute tells the compiler which parameter
should receive the *enumeration-time* token, and the generated `GetAsyncEnumerator` links the
two with a `CreateLinkedTokenSource`. Without it, `WithCancellation` compiles, runs, and does
nothing — a genuinely nasty silent failure.

`await foreach` compiles to a `try/finally` around `DisposeAsync()`, which is why `break`,
`return`, and exceptions all run the iterator's `finally` blocks and dispose whatever it
held. That makes async iterators a safe place to own a connection or a file handle.

`System.Linq.Async` (or .NET 10's built-in operators) provides `WhereAwait`, `SelectAwait`,
`TakeAsync`, and friends. ASP.NET Core will also stream an `IAsyncEnumerable<T>` returned
from an action directly to the response, so rows reach the client as they are read from the
database rather than after the whole result set is buffered.

## Common Mistakes

- **Forgetting `[EnumeratorCancellation]`.** `WithCancellation` becomes a no-op.
- **`await foreach` over a database cursor while writing to the same connection.** Most
  providers do not allow two active operations; buffer, or use a second connection.
- **Returning `IAsyncEnumerable<T>` from a method that already has everything in memory.**
  You added machinery for no laziness. Return the list.
- **Assuming an async stream is parallel.** It is strictly sequential — one `MoveNextAsync`
  at a time.
