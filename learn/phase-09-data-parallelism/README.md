---
phase: 9
title: "Data Parallelism"
summary: "Parallel.For/ForEach, PLINQ, partitioning, and the cases where parallel is slower."
---

# Phase 09 — Data Parallelism

Parallelism is about using more cores; concurrency is about dealing with more than one
thing at a time. This phase is strictly the first one — CPU-bound work split across cores,
and the partitioning and aggregation decisions that determine whether you get a speedup at
all.
