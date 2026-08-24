---
phase: 7
title: "async / await"
summary: "The state machine the compiler emits, contexts, cancellation, streams, and the pitfalls."
---

# Phase 07 — async / await

`await` is a compiler transform, not a runtime feature. It rewrites your method into a
state machine whose `MoveNext` is called once per resumption point. Everything confusing
about async — the deadlocks, `async void`, the thread that changes mid-method — falls out
of that one transform.
