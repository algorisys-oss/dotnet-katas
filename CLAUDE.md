# CLAUDE.md — dotnet-katas authoring guide

This file is your contract when adding or editing katas. It defines *what a kata is here*, *how it reads*, and *how it is verified*.

## Two tracks

The repo hosts two kinds of content with different shapes and different contracts. Read the section for the one you are writing.

| | **Core & Advanced** (`learn/`) | **Interview Katas** (`katas/`) |
|---|---|---|
| Shape | ordered phases, read front to back | searchable catalog, dip in anywhere |
| Question | "how does this actually work?" | "what would I answer on the spot?" |
| Unit | one markdown file | a folder with `Solution/` + `Tests/` |
| Code | an experiment snippet + its stated output | a runnable project with xUnit tests |
| Visuals | interactive Blazor visualizers | prose, IL sketches, ASCII diagrams |
| Route | `/learn/<phase>/<slug>` | `/kata/<topic>/<slug>` |

Everything from *Mission* down to *What NOT to do* describes **Interview Katas**. The Core & Advanced contract is its own section further down.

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

---

# Core & Advanced track (`learn/`)

A separate, ordered curriculum that teaches the runtime bottom-up. No `Solution/`, no
`Tests/` — the reader pastes the experiment into a console app.

## On disk

```
learn/<phase-NN-kebab-slug>/
├── README.md          # phase frontmatter: phase, title, summary
├── 001-first-kata.md
├── 002-second-kata.md
└── ...
```

- The **folder** owns the phase number. `phase-05-threads-and-the-pool` is phase 5, and the
  loader ignores any `phase:` in a kata's frontmatter.
- Kata files must match `NNN-kebab-slug.md`. Anything else in the folder is ignored.
- Sequence numbers must be **contiguous from 1** within a phase — a test enforces this.

## Phase README frontmatter

```markdown
---
phase: 5
title: "Threads & the Thread Pool"
summary: "One line shown under the phase heading on the track index."
---

# Phase 05 — Threads & the Thread Pool

Two or three sentences on why this rung exists and what it unlocks.
```

## Kata template (authoritative)

```markdown
---
id: "phase-05/002-the-thread-pool"
title: "The Thread Pool, and How It Starves"
phase: 5
sequence: 2
difficulty: beginner | intermediate | advanced
tags: [thread-pool, starvation, concurrency]
prerequisites: ["phase-05/001-what-a-thread-costs"]
estimated_minutes: 16
---

## Concept
The mechanism, not the API surface. Why does the runtime behave this way?
Two to four paragraphs. A small table is fine when the shape is comparative.

## Key Insight
> One sentence, in blockquote form, worth remembering a year from now.

:::visual thread-pool

## Experiment
C# the reader can paste into a console app and run. Self-contained — no NuGet
beyond the BCL, no project setup. Print things that make the point visible.

## Expected Output
A fenced block with the exact output, followed by two or three sentences on
which line is the surprising one and why.

## Challenge
2–3 numbered stretch tasks that change one variable and ask what happened.

## Deep Dive
Optional. The tier below: implementation detail, the BCL's own pattern,
diagnostics, spec links. Only when it genuinely adds a level.

## Common Mistakes
Bulleted. Each one names the shape and why it is wrong.
```

Required sections — a test fails the build without them: **Concept**, **Key Insight**,
**Experiment**, **Expected Output**, **Challenge**, **Common Mistakes**. *Deep Dive* is
optional.

## Running the experiment

Each kata's `## Experiment` C# is extracted by `ExperimentExtractor` and offered in an
editable Run panel under the kata. `SnippetRunner` compiles and executes it **out of
process** — deliberately, because several katas hang, spin, or would kill the host on
purpose, and a child process contains all three. Timeouts and Stop kill the whole process
tree.

Execution is **off** unless the environment is Development *and* every configured URL is
loopback. `Katas:AllowExecution=true` overrides the loopback check; never set it on a shared
host, because this compiles and runs arbitrary C# supplied by the browser.

## Interactive visualizers

A line of the form `:::visual <key>` in the body is replaced, at that point in the page, by
an interactive Blazor component. An optional caption follows a pipe:

```
:::visual thread-pool | Four workers, twelve queued items
```

Components live in `src/Katas.Web/Components/Visuals/` and are registered by key in
`VisualHost.razor`. Two tests enforce the invariants: **every key used in `learn/` must be
registered**, and **every registered key must be used by at least one kata**.

To add one:

1. Write `MyThingVisual.razor` using `<VisualFrame>` — it supplies the step controls,
   play/pause, the step ticks, and the narration strip. You supply `StepCount`, a
   `Narration` array, and a `ChildContent` fragment taking the step index.
2. Model the frames as a `private static readonly Frame[]` array of records. Keep the data
   and the markup separate; the point is that a reader can see the state change per step.
3. Register the key in `VisualHost.razor`.
4. Style with `vz-`-prefixed classes in `wwwroot/css/visuals.css`.

Narration carries the teaching. Each step's line should say *what changed and why it
matters* — not restate what is on screen.

## Voice (Core & Advanced)

Same rules as the interview katas, plus:

- **The experiment must actually produce the stated output.** Run it. A wrong "expected
  output" is worse than no output.
- **Pick the surprising case.** A kata that confirms what the reader assumed teaches
  nothing. Show the lost increment, the hoisted read, the 22-second hang.
- **Every kata is one idea.** If you need two Key Insights, you have two katas.
- **Numbers over adjectives.** "5.5 seconds for 200 ms of work" beats "much slower".

## Verification (Core & Advanced)

```bash
dotnet build dotnet-katas.sln -warnaserror     # zero warnings
dotnet test tests/Katas.Web.Tests              # content integrity tests
./scripts/verify-learn-snippets.sh             # compile + run every Experiment (~4 min)
./scripts/check-contrast.sh                    # WCAG audit of both theme palettes
dotnet run --project src/Katas.Web             # then open /learn and step every visualizer
```

`LearnContentTests` checks: every `NNN-*.md` loads, ids are unique, sequences are contiguous,
required sections are present, code fences are balanced, prerequisites resolve, and visual
keys match the registry.

`verify-learn-snippets.sh` is the one that catches real mistakes. It extracts each
`## Experiment` snippet, compiles it as a standalone top-level program — exactly how a reader
pastes it into `dotnet new console` — runs it, and diffs the result against the kata's
`## Expected Output`. `--write` rewrites the block from the real run. Katas that print
elapsed milliseconds will always report `DIFF`; what matters is `FAIL` (compiles or runs
badly) and any *structural* difference.

Two failure modes it has already caught, both worth knowing:

- **Top-level statements must precede type declarations.** A snippet that declares a class
  before its statements does not compile when pasted, even though it reads fine.
- **An experiment whose output contradicts its own claim.** Timing- and platform-dependent
  behaviour drifts: `SHA256` on Linux serialises through OpenSSL, so it does not demonstrate
  CPU parallelism; PLINQ often *does* return results in input order, so a kata claiming
  otherwise is teaching a falsehood. Run it before you describe it.

`check-contrast.sh` computes WCAG ratios for every foreground/background pair in the dark
**and** light palettes and fails if any text pair drops below 4.5:1 or any interactive-control
border below 3:1. Colours live only as tokens in `site.css` — a hardcoded hex or `rgba()`
anywhere else is a bug, because it cannot flip with the theme.

Neither the tests nor the script check that your *prose is right* — that is on you, and prose
that quotes a number from the output has to be re-read whenever the output changes.

---

## What NOT to do

- Don't ship a kata without tests — every kata must have at least 3 meaningful tests.
- Don't use `Console.WriteLine` in the Solution unless the problem is about console output. Tests assert return values.
- Don't copy long spec passages; paraphrase and link.
- Don't tag a company unless you've actually seen the question reported there.
- Don't create a `Starter/` folder unless the problem genuinely benefits from one (i.e., there's meaningful boilerplate the reader should start from).
- Don't put a `learn/` kata in `katas/` or vice versa. The two loaders scan different roots
  and enforce different contracts.
- Don't add a `:::visual` key without registering it — the build fails.
- Don't write a Core & Advanced kata whose "Expected Output" you have not actually run.
