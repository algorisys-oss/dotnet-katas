---
id: "phase-04/003-disposal-and-finalizers"
title: "IDisposable Is for Things the GC Cannot See"
phase: 4
sequence: 3
difficulty: "intermediate"
tags: ["idisposable", "finalizer", "using", "resources"]
prerequisites: ["phase-04/001-how-the-gc-decides"]
estimated_minutes: 12
---

## Concept

The GC manages **memory**. It knows nothing about file handles, sockets, database
connections, mutexes, or unmanaged buffers. `IDisposable` is the protocol for releasing
those, deterministically, at a point you choose.

A **finalizer** (`~MyClass()`) is the safety net, and it is expensive:

- An object with a finalizer is put on the finalization queue at allocation time.
- When it becomes unreachable, it is *not* collected. It is moved to the freachable queue
  and **promoted a generation**.
- A dedicated finalizer thread runs the finalizer later, at an unspecified time.
- Only the *next* collection of that generation can reclaim the memory.

So a finalizer roughly doubles an object's lifetime and guarantees at least two collections.
`GC.SuppressFinalize(this)` in `Dispose` is what removes that cost when you disposed
properly.

## Key Insight

> `Dispose` is deterministic and you control it. A finalizer is non-deterministic, costs two
> collections, and exists only so a leak becomes a delay instead of a permanent loss.

## Experiment

```csharp
using System.Runtime.CompilerServices;

Console.WriteLine("using block:");
using (var a = new Tracked("a")) { }

Console.WriteLine("using declaration — closes at end of scope:");
{
    using var b = new Tracked("b");
    Console.WriteLine("  ...work...");
}

Console.WriteLine("dispose order is reverse of declaration:");
{
    using var first  = new Tracked("first");
    using var second = new Tracked("second");
}

Console.WriteLine("no using at all:");
Leak();

GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
Console.WriteLine("done");

[MethodImpl(MethodImplOptions.NoInlining)]
static void Leak() { var t = new Tracked("leaked"); GC.KeepAlive(t); }

sealed class Tracked : IDisposable
{
    private readonly string _name;
    private bool _disposed;

    public Tracked(string name) { _name = name; Console.WriteLine($"  open   {_name}"); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Console.WriteLine($"  close  {_name}");
        GC.SuppressFinalize(this);
    }

    ~Tracked() => Console.WriteLine($"  FINALIZED (leaked!) {_name}");
}
```

## Expected Output

```
using block:
  open   a
  close  a
using declaration — closes at end of scope:
  open   b
  ...work...
  close  b
dispose order is reverse of declaration:
  open   first
  open   second
  close  second
  close  first
no using at all:
  open   leaked
  FINALIZED (leaked!) leaked
done
```

Note the reverse disposal order — `using` declarations unwind like a stack, which is what
you want when `second` depends on `first`. And the leaked instance was only cleaned up
because a finalizer existed and a full GC happened to run.

## Challenge

1. Remove `GC.SuppressFinalize(this)` from `Dispose` and re-run. Every properly disposed
   object now also runs its finalizer. Explain the cost in terms of promotion.
2. Implement `IAsyncDisposable` with `DisposeAsync` and use `await using`. When is the async
   version genuinely necessary rather than cosmetic?
3. Inject an `HttpClient` into a class, write `using var http = client;` in a method, and
   describe what breaks on the second call. (This one bites people in production.)

## Deep Dive

The full `Dispose(bool disposing)` pattern exists only for classes that own **unmanaged**
resources directly *and* are not sealed. If your class merely holds other `IDisposable`
fields — the overwhelmingly common case — you need a plain `Dispose()`, no finalizer, and no
`SuppressFinalize`. Prefer `SafeHandle` over a raw `IntPtr` and you almost never need a
finalizer at all: `SafeHandle` has one, is reference-counted, and is hardened against being
released mid-P/Invoke.

`HttpClient` is the standard trap and it fails in both directions. Disposing one you did not
create — or creating one per request — exhausts sockets, because the underlying TCP
connections linger in `TIME_WAIT` after disposal. Making one `static` forever means it never
picks up DNS changes. `IHttpClientFactory` solves both by pooling and rotating the handlers
underneath, so the `HttpClient` you get is cheap and safe to discard.

`ObjectDisposedException` is a contract, not an accident: after `Dispose`, methods should
throw it rather than misbehave. `ObjectDisposedException.ThrowIf(_disposed, this)` in .NET 8
makes the guard a single line.

## Common Mistakes

- **Adding a finalizer "just in case".** You have signed up for two collections per instance
  in exchange for a safety net you probably do not need.
- **Doing real work in a finalizer.** It runs on a dedicated thread, in unspecified order,
  possibly after other objects it references are already finalized, and possibly not at all
  at process exit.
- **Disposing something you were handed by DI.** The container owns its lifetime.
- **Forgetting `using` on a stream and relying on the finalizer.** The file stays locked for
  an unbounded period.
