---
phase: 5
title: "Threads & the Thread Pool"
summary: "OS threads, the managed thread pool, starvation, and why 'more threads' is rarely the answer."
---

# Phase 05 — Threads & the Thread Pool

Concurrency starts here. A thread is an OS object with a megabyte of stack and a real
scheduling cost; the pool exists so you stop creating them. The single most common .NET
production incident — a service that stops responding under load with no exception in the
log — is thread-pool starvation, and it is fully explained by this phase.
