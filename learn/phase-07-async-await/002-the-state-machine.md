---
id: "phase-07/002-the-state-machine"
title: "The State Machine the Compiler Writes for You"
phase: 7
sequence: 2
difficulty: "advanced"
tags: ["async", "state-machine", "compiler", "il"]
prerequisites: ["phase-07/001-what-await-really-does"]
estimated_minutes: 15
---

## Concept

`async` is not a runtime feature. The compiler rewrites your method into a **struct**
implementing `IAsyncStateMachine`, with:

- an `int` **state field** — `-1` while running, `-2` when done, and `0, 1, 2…` naming each
  suspension point;
- an **`AsyncTaskMethodBuilder<T>`** that owns the returned Task;
- an **awaiter field** per await site;
- a **field per local** that must survive an await (the compiler *hoists* them, because the
  stack frame will be gone);
- a `MoveNext()` method containing your whole body inside a `switch` on the state.

Your original method becomes a stub: allocate the struct, call `builder.Start(ref sm)` —
which calls `MoveNext()` synchronously — and return `builder.Task`.

`MoveNext()` is then called once per resumption. Each call runs from the last suspension
point to the next one, and returns.

## Key Insight

> Each `await` is a `case` label. `MoveNext()` is called once per resumption point, and the
> `switch` on the state field is how control lands back in the middle of your method.

:::visual async-state-machine

## Experiment

```csharp
using System.Reflection;
using System.Runtime.CompilerServices;

var m = typeof(Demo).GetMethod(nameof(Demo.TwoAwaitsAsync))!;
var attr = m.GetCustomAttribute<AsyncStateMachineAttribute>()!;
Console.WriteLine($"state machine type: {attr.StateMachineType.Name}");
Console.WriteLine($"is a struct       : {attr.StateMachineType.IsValueType}");

foreach (var f in attr.StateMachineType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
    Console.WriteLine($"  {f.FieldType.Name,-40} {f.Name}");

// Allocation cost of suspending vs not.
var demo = new Demo();
var before = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 10_000; i++) demo.Plain(i);
Console.WriteLine($"\nsync method   : {GC.GetTotalAllocatedBytes(precise: true) - before,9:N0} bytes");

before = GC.GetTotalAllocatedBytes(precise: true);
for (var i = 0; i < 10_000; i++) await demo.TwoAwaitsAsync(i);
Console.WriteLine($"async method  : {GC.GetTotalAllocatedBytes(precise: true) - before,9:N0} bytes");

class Demo
{
    public async Task<int> TwoAwaitsAsync(int seed)
    {
        var local = seed * 2;              // hoisted: it must survive the awaits
        await Task.Yield();
        local += 1;
        await Task.Delay(1);
        return local;
    }

    public int Plain(int seed) => seed * 2 + 1;
}
```

## Expected Output

```
state machine type: <TwoAwaitsAsync>d__0
is a struct       : True
  Int32                                    <>1__state
  AsyncTaskMethodBuilder`1                 <>t__builder
  Int32                                    seed
  Int32                                    <local>5__2
  YieldAwaiter                             <>u__1
  TaskAwaiter                              <>u__2

sync method   :        24 bytes
async method  : 2,818,160 bytes
```

Every element of the concept is visible: the state field, the builder, the hoisted `local`,
and one awaiter field per await site — two here, because the two awaits have different
awaiter types. The parameter `seed` became a field too: parameters are hoisted exactly like
locals. (Add a field to `Demo` and read it after the first `await`, and a `<>4__this` field
appears as well — the compiler only captures `this` when the body needs it.)

## Challenge

1. Add a third `await` and re-run. Exactly one field appears. Then make two awaits use the
   *same* awaiter type — does the compiler add one field or two? What does it reuse?
2. Declare a local *after* the last `await` and use it only there. Is it hoisted? Explain in
   terms of what has to survive.
3. Wrap the awaits in a `try/finally` and inspect the fields again. Where did the compiler
   put the state needed to run the `finally` correctly across a suspension?

## Deep Dive

**The struct-then-box design is the key optimisation.** The state machine is a struct, so a
method that completes synchronously — every `await` hits its fast path — never allocates it
on the heap at all. It lives in the caller's frame and dies there. Only when an `await`
genuinely suspends does `AwaitUnsafeOnCompleted` box the struct so it can outlive the frame.
Async methods that usually complete synchronously are therefore nearly free.

`ExecutionContext` is captured at each suspension and restored before `MoveNext` resumes,
which is what carries `AsyncLocal` values, the ambient `Activity`, and impersonation across
awaits. If a `SynchronizationContext` is present, the awaiter also captures it and posts the
continuation there — the subject of the next kata.

You can read all of it yourself: build in Release and open the assembly in
[sharplab.io](https://sharplab.io) or ILSpy with "decompile async methods" turned off. The
generated `MoveNext` is only about forty lines and repays reading once — every async
behaviour you will ever debug is visible in it.

## Common Mistakes

- **Thinking `async` implies a thread.** The struct has no thread field. The scheduler
  decides who calls `MoveNext`, and for pure I/O nobody waits in the meantime.
- **Adding `async`/`await` to a method that just returns another task.** `return DoAsync();`
  skips the whole state machine. Only keep `await` when you need `try/finally`, `using`, or
  post-processing around it.
- **Very large async methods.** Every hoisted local is a field kept alive for the whole
  operation. A big array local held across a long await is a real memory cost.
- **Assuming exceptions propagate normally.** They are captured by the builder and placed on
  the Task.
