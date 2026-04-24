# CLAUDE.md — dotnet-katas authoring guide

This file is your contract when adding or editing katas. It defines *what a kata is here*, *how it reads*, and *how it is verified*.

## Mission

Turn real .NET interview questions from top companies (India + abroad) into self-contained, runnable katas that teach the **reasoning**, not just the answer. A reader who finishes a kata should be able to:

1. **Recognise** this kind of problem in their own code
2. **Explain** what the compiler / CLR / framework is actually doing
3. **Choose** between the canonical answer and the alternatives on tradeoffs

## What a kata looks like on disk

```
katas/<topic>/<NNN-kebab-slug>/
├── README.md        # frontmatter + problem/solution/walkthrough/...
├── Starter/         # optional — starter csproj the reader plays with
├── Solution/        # reference implementation (always present)
└── Tests/           # xUnit tests asserting Solution behaviour
```

`Tests/` references `Solution/`. When the website's Run button is clicked, `Katas.Runner` spawns `dotnet test` in `Tests/` and streams the output back.

## README template (authoritative)

```markdown
---
id: <topic>/<NNN-kebab-slug>
title: "A concrete, interview-style one-line question"
topic: core | web-api | data | patterns-dsa-perf
subtopic: <one-word sub-area, e.g. async, memory-model, middleware>
difficulty: junior | mid | senior
companies: [Microsoft, Amazon, Razorpay, ...]
tags: [keyword, keyword, ...]
estimated_minutes: 15
---

## Problem
One-paragraph statement of the question the way an interviewer would frame it.
Include concrete input/output or a small code snippet the candidate must reason about.

## Clarifying Questions
What a strong candidate asks before writing code. 3–6 bullets.

## Solution
Idiomatic C#. No filler comments. If the implementation spans multiple files,
list them with their relative paths. Readers should be able to copy it into
`Solution/` and the tests pass.

## Walkthrough
What the compiler / CLR / framework actually does — step by step.
Use IL sketches, memory diagrams (ASCII), or sequence diagrams where they help.
Assume the reader has used the feature but has not read the spec.

## Tradeoffs
Why this approach wins on the axes that matter here — allocations, throughput,
readability, safety, testability. Be specific, not generic.

## Alternatives
1–3 other valid approaches, each with pros/cons. If one is clearly worse, say why.

## Follow-up Questions
What the interviewer typically asks next. 2–4 bullets.

## Common Mistakes
Pitfalls that trip candidates up in the live interview or in production.
```

## Voice

- **Concrete over abstract.** "An `await` compiles into a state machine with 3 resumption points" beats "await makes code asynchronous".
- **Show the runtime.** Prefer IL sketches, assembly when relevant, GC heap layouts. Readers come here to see under the hood.
- **No hype words.** Drop "powerful", "elegant", "leverages", "robust". State what is, not how it feels.
- **Short.** Most katas fit in 400–700 lines of markdown + code combined. If a kata swells, split it.
- **Cite only when non-obvious.** Link a spec or blog post only when the point genuinely depends on it.

## Difficulty rubric

| Level  | Years  | Typical depth                                                      |
| ------ | ------ | ------------------------------------------------------------------ |
| junior | 0–2    | Language basics, correct use of stdlib, single-file logic          |
| mid    | 2–5    | Idiomatic patterns, common pitfalls, debugging non-trivial bugs    |
| senior | 5+     | Runtime internals, memory/perf, design tradeoffs, concurrent code  |

## Company tag rules

- Use canonical names: `Microsoft`, `Amazon`, `Google`, `Meta`, `Flipkart`, `Razorpay`, `Swiggy`, `Zomato`, `Paytm`, `Infosys`, `TCS`, `Wipro`, `Accenture`, `Freshworks`, `Zoho`, `Zerodha`, `PhonePe`, `CRED`.
- Only tag a company if the question (or a close variant) was reported for it. If you're adapting a generic problem, leave `companies: []` or tag it `Generic`.

## Verification for each kata

Before committing a new kata:

1. `cd katas/<topic>/<NNN-slug>` — `Solution/` and `Tests/` must both exist, and `Tests/` must reference `Solution/`.
2. `dotnet build` at the repo root must succeed with zero warnings.
3. `dotnet test tests/../katas/<topic>/<NNN-slug>/Tests` must pass.
4. Open the site (`dotnet run --project src/Katas.Web`), navigate to the kata, click **Run Tests**, and confirm green output.

## What NOT to do

- Don't ship a kata without tests — every kata must have at least 3 meaningful tests.
- Don't use `Console.WriteLine` in the Solution unless the problem is about console output. Tests assert return values.
- Don't copy long spec passages; paraphrase and link.
- Don't tag a company unless you've actually seen the question reported there.
- Don't create a `Starter/` folder unless the problem genuinely benefits from one (i.e., there's meaningful boilerplate the reader should start from).
