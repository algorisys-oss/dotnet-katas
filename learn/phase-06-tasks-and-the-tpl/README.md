---
phase: 6
title: "Tasks & the TPL"
summary: "Task as a promise, schedulers, continuations, combinators, and ValueTask."
---

# Phase 06 — Tasks & the TPL

A `Task` is not a thread. It is a handle to a future result, plus a list of continuations
to run when that result arrives. Separating the two ideas — the work and the promise of a
result — is what makes async .NET make sense.
