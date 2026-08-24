---
phase: 2
title: "Objects, Interfaces & Generics"
summary: "Virtual dispatch, interface dispatch, and what the JIT does with generic instantiations."
---

# Phase 02 — Objects, Interfaces & Generics

Polymorphism is a table lookup. Generics over value types are specialised; over reference
types they are shared. Knowing which is which explains both the performance and the
occasional surprising behaviour.
