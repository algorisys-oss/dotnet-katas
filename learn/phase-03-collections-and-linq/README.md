---
phase: 3
title: "Collections, LINQ & Iterators"
summary: "Pull-based enumeration, deferred execution, and choosing a collection by its cost, not its name."
---

# Phase 03 — Collections, LINQ & Iterators

LINQ is not magic and it is not SQL. It is a chain of iterator objects that pull one
element at a time. Once you can see the pull, deferred execution, multiple enumeration,
and `IEnumerable` vs `IQueryable` all stop being surprising.
