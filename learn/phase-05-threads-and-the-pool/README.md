---
phase: 5
title: "Threads & the Thread Pool"
summary: "OS threads, their lifecycle, the managed pool, starvation, and when a dedicated thread is still right."
---

# Phase 05 — Threads & the Thread Pool

Concurrency starts here. A thread is an OS object with a megabyte of stack and a real
scheduling cost; the pool exists so you stop creating them. The single most common .NET
production incident — a service that stops responding under load with no exception in the
log — is thread-pool starvation, and it is fully explained by this phase.

The first five katas cover what a thread costs, how the pool starves, what "thread-safe"
actually claims, why CPU-bound and I/O-bound work want opposite tools, and how ambient
state survives (or does not survive) an `await`.

The last four go into the `Thread` type itself: its lifecycle and the one-way doors in it,
why an unhandled exception on a thread takes the process with it, which thread runs a timer
callback and when callbacks overlap, and the four cases where `new Thread(...)` is still
the correct answer.
