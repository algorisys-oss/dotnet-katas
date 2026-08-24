---
phase: 4
title: "Memory, Spans & the GC"
summary: "The generational heap, what makes an allocation cheap, and how Span<T> removes copies."
---

# Phase 04 — Memory, Spans & the GC

Allocation in .NET is a pointer bump; collection is where the cost lands. This phase is
about which objects survive, why survival is the thing that costs, and how to avoid the
allocation entirely.
