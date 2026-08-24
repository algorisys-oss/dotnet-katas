---
id: "phase-05/004-cpu-bound-vs-io-bound"
title: "CPU-Bound and I/O-Bound Need Opposite Tools"
phase: 5
sequence: 4
difficulty: "intermediate"
tags: ["async", "parallelism", "io", "task-run"]
prerequisites: ["phase-05/002-the-thread-pool"]
estimated_minutes: 13
---

## Concept

There are exactly two kinds of slow, and they want opposite treatment.

**CPU-bound** work needs a core. Hashing, parsing, image resizing, sorting a million rows.
The only way to finish sooner is to use more cores — `Parallel.For`, PLINQ, or `Task.Run`.
Scaling stops dead at `Environment.ProcessorCount`.

**I/O-bound** work needs *nothing*. A disk read or an HTTP call is performed by the device
and the kernel; there is no thread doing anything during the wait. Giving it a thread is
pure waste. `async`/`await` exists so the thread returns to the pool while the device works,
and one thread can carry hundreds of in-flight operations.

Get these backwards and you produce the two classic anti-patterns:

- **`Task.Run(() => SomethingAsync())`** — burns a pool thread to start work that was already
  going to be threadless.
- **A synchronous CPU-bound loop inside an async method** — blocks a pool thread for seconds
  while pretending to be async, and no `await` in the method makes it any less blocking.

## Key Insight

> Async is about *not occupying a thread*. Parallel is about *occupying more threads*. Async
> does not make anything faster; it makes it cheaper to wait.

## Experiment

```csharp
using System.Diagnostics;

static long Mix(long seed)                           // CPU-bound, pure managed
{
    long h = seed;
    for (var i = 0; i < 4_000_000; i++) h = (h ^ i) * 0x100000001b3;
    return h;
}

static async Task<int> FetchAsync()                  // I/O-bound (simulated)
{
    await Task.Delay(200);
    return 1;
}

var work = Enumerable.Range(0, 96).Select(i => (long)i).ToArray();
Mix(0);                                              // warm up the JIT

var sw = Stopwatch.StartNew();
foreach (var w in work) Mix(w);
Console.WriteLine($"CPU sequential : {sw.ElapsedMilliseconds,5} ms");

sw.Restart();
Parallel.ForEach(work, w => Mix(w));
Console.WriteLine($"CPU parallel   : {sw.ElapsedMilliseconds,5} ms   (cores: {Environment.ProcessorCount})");

sw.Restart();
for (var i = 0; i < 8; i++) await FetchAsync();
Console.WriteLine($"IO sequential  : {sw.ElapsedMilliseconds,5} ms");

sw.Restart();
await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => FetchAsync()));
Console.WriteLine($"IO concurrent  : {sw.ElapsedMilliseconds,5} ms   (threads: {ThreadPool.ThreadCount})");

sw.Restart();
await Task.WhenAll(Enumerable.Range(0, 500).Select(_ => FetchAsync()));
Console.WriteLine($"500 concurrent : {sw.ElapsedMilliseconds,5} ms   (threads: {ThreadPool.ThreadCount})");
```

## Expected Output

```
CPU sequential :   686 ms
CPU parallel   :   167 ms   (cores: 12)
IO sequential  :  1606 ms
IO concurrent  :   205 ms   (threads: 12)
500 concurrent :   202 ms   (threads: 12)
```

The CPU case got several times faster and is bounded by core count — 800 threads would not
help it at all. The I/O case ran **500 concurrent operations on about a dozen threads**, in
the same wall time as 8 of them. Nothing was waiting; the kernel was. That is the whole
argument for async: concurrency without threads.

## Challenge

1. Change the CPU-parallel run to use 64 threads via
   `new ParallelOptions { MaxDegreeOfParallelism = 64 }`. Is it faster than the default?
   Explain.
2. Swap `Mix` for `SHA256.HashData` in a loop and re-measure the parallel speedup. On Linux
   it collapses, because the managed API delegates to OpenSSL. What does that tell you about
   assuming any CPU-bound-looking work will scale?
3. Wrap `Mix` in `Task.Run` inside an ASP.NET Core controller action and load-test it. Where
   does the thread come from, and what happens to the pool at 200 requests per second?
4. Write `async Task<int> BadAsync() { Thread.Sleep(2000); return 1; }`. It compiles, returns
   a `Task`, and is a lie. Explain exactly which promise it breaks.

## Deep Dive

The honest signature question: **should a CPU-bound method be async?** No. A library method
that does 50 ms of computation should be synchronous and let the *caller* decide whether to
`Task.Run` it. Wrapping it internally forces an allocation and a thread hop on every caller,
including ones that were happy to block. The guideline from the BCL team is "don't expose an
async wrapper over sync work" — and its mirror, "don't expose a sync wrapper over async
work", which is the sync-over-async deadlock from the previous kata.

`Task.Run` in a **desktop UI** app is different and legitimate: there the goal is to get work
*off the UI thread* so the window keeps painting, and the pool thread it consumes is exactly
what you wanted to spend. In a **server** app there is no privileged thread to protect —
every thread is already a pool thread — so `Task.Run` just moves work sideways at the cost
of a queue hop.

`ValueTask` matters here too. An async method whose result is usually already available —
a cache hit, a buffered read — allocates a `Task` on every call for nothing. `ValueTask<T>`
returns the value directly on the synchronous path and only allocates when it genuinely has
to suspend.

## Common Mistakes

- **`Task.Run` around an already-async call.** Adds a thread and a queue hop, removes nothing.
- **`async` on a method with no `await`.** The compiler warns; it means you built a state
  machine for a synchronous method.
- **`Thread.Sleep` in async code.** `await Task.Delay` releases the thread; `Thread.Sleep`
  holds it.
- **Parallelising I/O with `Parallel.ForEach`.** You get one blocked thread per item — the
  worst of both models. Use `Task.WhenAll`, or `Parallel.ForEachAsync` in .NET 6+.
