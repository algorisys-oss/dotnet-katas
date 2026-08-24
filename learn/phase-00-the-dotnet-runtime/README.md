---
phase: 0
title: "The .NET Runtime"
summary: "What actually executes when you press F5 — assemblies, IL, the JIT, and tiered compilation."
---

# Phase 00 — The .NET Runtime

Before any language feature makes sense you need to know who is running your code. C# is
compiled to IL, IL is compiled again at runtime by the JIT, and the JIT keeps recompiling
hot methods while your process runs. Almost every "why is this fast/slow/different in
Release" question bottoms out here.
