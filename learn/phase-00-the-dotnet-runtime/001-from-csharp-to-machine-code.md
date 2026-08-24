---
id: "phase-00/001-from-csharp-to-machine-code"
title: "From C# to Machine Code"
phase: 0
sequence: 1
difficulty: "beginner"
tags: ["runtime", "jit", "il"]
prerequisites: []
estimated_minutes: 10
---

## Concept

C# is compiled twice. `csc` turns your source into **IL** — a stack-based instruction set
stored in a `.dll` alongside metadata describing every type, method, and signature. That
DLL is not machine code and cannot run on its own.

At runtime the CLR loads the assembly and, the first time a method is *called*, hands it to
the **JIT** which compiles that one method to machine code for the actual CPU. The call
site is then patched so subsequent calls jump straight to the compiled code.

This two-stage model is why:

- A `.dll` built on Windows runs unchanged on ARM Linux — the second compile targets the machine you land on.
- The first call to a method is measurably slower than the second. That is JIT cost, not your code.
- The JIT can use instructions your build machine never had, because it compiles on the machine that will run.
- `Release` is faster mostly because the JIT is allowed to inline and elide aggressively once the debugger's guarantees are dropped.

## Key Insight

> Nothing is compiled until it is called. The unit of JIT compilation is one method, and
> "startup cost" is mostly the JIT working through the methods on your startup path.

:::visual compilation-pipeline

## Experiment

```csharp
using System.Diagnostics;

static long Work()
{
    long total = 0;
    for (var i = 0; i < 50_000; i++) total += i;
    return total;
}

for (var round = 1; round <= 3; round++)
{
    var sw = Stopwatch.StartNew();
    Work();
    sw.Stop();
    Console.WriteLine($"round {round}: {sw.Elapsed.TotalMilliseconds:F2} ms");
}
```

## Expected Output

```
round 1: 0.39 ms
round 2: 0.06 ms
round 3: 0.07 ms
```

Round 1 pays to JIT-compile `Work` before it can run a single iteration. Rounds 2 and 3 run
the already-compiled code. The exact numbers vary; the shape — first call much slower —
does not.

## Challenge

1. Add a fourth round that calls `Work()` 100 times in a loop and time the whole thing.
   Divide by 100. Is the per-call cost lower than round 3? That is **tiered compilation**:
   after roughly 30 calls the method is recompiled at a higher optimisation level.
2. Set `<TieredCompilation>false</TieredCompilation>` in the csproj and re-run. Round 1
   gets slower and later rounds stop improving. Explain why in one sentence.
3. Run `dotnet build` and open the output DLL with ILSpy or `ildasm`. Find `Work` and read
   the IL. Count the instructions in the loop body.

## Deep Dive

Tiered compilation is a bet that most methods run a few times and a few methods run
constantly. Tier 0 compiles fast and optimises little, so startup is quick. A per-method
call counter plus a background "call counting" thread promotes hot methods to tier 1, where
the JIT spends real time on inlining, loop hoisting, and vectorisation. Loops get special
treatment via **OSR** (on-stack replacement), which can swap the running code of a
long-lived loop mid-execution — without OSR, a method with a ten-second loop would be stuck
in tier 0 forever.

**ReadyToRun** and **Native AOT** move work earlier: R2R ships pre-JITted code in the
assembly that the runtime can use immediately (and still re-JIT if it goes hot), while
Native AOT compiles everything ahead of time and drops the JIT entirely — trading startup
time and size for the loss of runtime code generation, which is why `Reflection.Emit` and
some serialisers do not work under it.

## Common Mistakes

- **Benchmarking the first call.** Any measurement that includes JIT time is measuring the
  JIT. Warm up, or use BenchmarkDotNet, which does it for you.
- **Assuming Debug and Release perform similarly.** In Debug the JIT keeps every local
  alive for the debugger and disables inlining. Performance conclusions from a Debug build
  are worthless.
- **Thinking IL is optimised code.** `csc` does almost no optimisation. Constant folding,
  inlining, and dead-code elimination are the JIT's job, at runtime.
