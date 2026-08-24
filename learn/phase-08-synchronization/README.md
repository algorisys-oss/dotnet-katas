---
phase: 8
title: "Synchronization & Coordination"
summary: "Atomicity, locks, the memory model, and the async-safe coordination primitives."
---

# Phase 08 — Synchronization & Coordination

Shared mutable state needs a protocol. This phase covers what atomic actually means, what
a lock costs when contended, why the memory model lets the CPU reorder your writes, and
which primitives are safe to use from async code.
