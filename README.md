# dotnet-katas

Two learning tracks over C# and the .NET runtime, served by one **Blazor Server** site
(`src/Katas.Web`). The landing page offers both.

## 1. Core & Advanced — `learn/`

An ordered ladder of **12 phases / 48 katas**, from what the CLR does with your IL up to
lock-free concurrency, with the threading, async, and parallelism phases covered in depth.
Read front to back. The question it answers is *"how does this actually work?"*

Each kata is one idea: a **Concept**, a **Key Insight**, an **Experiment** you can paste into
a console app, the **Expected Output** it produces, plus **Challenge**, **Deep Dive**, and
**Common Mistakes**.

Where runtime behaviour is the point, the kata embeds an **interactive visualizer** you step
through — the thread pool starving under `.Result`, the state machine an `await` compiles
into, a race condition losing an increment, store buffers reordering your writes, a bounded
channel applying backpressure. Twenty-two of them, written as Blazor components — including a step-through flow diagram
of what `await` compiles into, and the thread lifecycle with its one-way doors.

| Phase | | Phase | |
|---|---|---|---|
| 00 | The .NET Runtime | 06 | Tasks & the TPL |
| 01 | The C# Type System | 07 | async / await |
| 02 | Objects, Interfaces & Generics | 08 | Synchronization & Coordination |
| 03 | Collections, LINQ & Iterators | 09 | Data Parallelism |
| 04 | Memory, Spans & the GC | 10 | Concurrent Collections & Channels |
| 05 | Threads & the Thread Pool | 11 | Diagnostics & Performance |

## 2. Interview Katas — `katas/`

Interview-oriented .NET katas sourced from real technical interview questions asked at top
product and service companies (Microsoft, Amazon, Razorpay, Flipkart, Swiggy, Zomato, Paytm,
Infosys, TCS, and others — India and abroad). The question it answers is *"what would I say
on the spot?"*

Each kata:

- **Framed** as an interview-style problem (often paraphrased from a reported round).
- **Solved** with an idiomatic, production-quality C# reference implementation.
- **Explained** technically — what the compiler, CLR, or framework actually does.
- **Compared** against alternatives, with tradeoffs, follow-up questions, and common mistakes.

The site filters this catalog by topic / difficulty / company / tag / **skill tier**, and runs
each kata's xUnit test suite on demand via a sandboxed `dotnet test` process.

## Routes

| Route | |
|---|---|
| `/` | landing page — pick a track |
| `/learn` | Core & Advanced index |
| `/learn/<phase>/<slug>` | a Core & Advanced kata |
| `/interview` | Interview Katas overview + skill tiers |
| `/catalog` | filterable catalog |
| `/kata/<topic>/<slug>` | an interview kata, with **Run tests** |
| `/companies`, `/about` | |

## Layout

```
dotnet-katas/
├── src/
│   ├── Katas.Core/         domain + catalog loader (Markdig, YamlDotNet)
│   ├── Katas.Runner/       sandboxed `dotnet test` executor
│   └── Katas.Web/          Blazor Server site
├── tests/
│   └── Katas.Web.Tests/    catalog loader + content integrity tests
├── learn/                  CONTENT — Core & Advanced track (markdown only)
│   ├── phase-00-the-dotnet-runtime/
│   ├── phase-01-the-type-system/
│   ├── …
│   └── phase-11-diagnostics-and-perf/
├── katas/                  CONTENT — Interview Katas, one folder per kata
│   ├── core/               C# / CLR / async / LINQ / collections / GC / reflection
│   ├── web-api/            ASP.NET Core middleware, DI, auth, caching, errors, rate-limit
│   ├── data/               EF Core change tracking, transactions, migrations, Dapper
│   └── patterns-dsa-perf/  patterns, DSA, concurrency, perf
├── scripts/
│   └── publish-oss.sh      OSS sync (strips CLAUDE.md, scripts/, todo.md)
├── global.json             pins .NET 9 SDK
├── Directory.Build.props   shared csproj settings
├── dotnet-katas.sln
├── LICENSE                 AGPL-3.0
└── setup.md                install + bootstrap commands
```

## Topic buckets

| Folder              | Focus                                                              |
| ------------------- | ------------------------------------------------------------------ |
| `core/`             | Language + CLR, OOP, async, LINQ, GC, reflection, equality, types  |
| `web-api/`          | Middleware, DI, minimal APIs, model binding, auth, caching, errors |
| `data/`             | EF Core change tracking, N+1, transactions, migrations, bulk       |
| `patterns-dsa-perf/`| SOLID, Strategy, Factory, DSA classics, concurrency, perf          |

## Skill tracks

The home page groups katas by experience tier. Each tier card filters the catalog to katas at that depth:

| Tier | Years | Focus |
|---|---|---|
| 🟢 Beginner / Fresher | 0–2 | Syntax, OOP, collections, basic .NET, exception handling, basic SQL |
| 🟡 Junior / Early Mid | 2–4 | ASP.NET Core, EF Core, DI, async/await, REST, unit testing |
| 🟠 Mid / Senior Developer | 4–7 | Advanced LINQ, GC, multithreading, caching, design patterns, security |
| 🔵 Senior / Lead Engineer | 7–10 | System design, microservices, message queues, distributed systems |
| 🔴 Architect / Principal | 10+ | DDD, multi-tenant SaaS, cloud architecture, performance at scale |

## Quickstart

See [setup.md](setup.md) for the full install log.

```bash
cd ~/lab/katas/dotnet-katas
dotnet restore
dotnet build
dotnet test
dotnet run --project src/Katas.Web                # http://localhost:5000
```

For dev work with auto-reload on every `.razor` / `.cs` save:

```bash
dotnet watch --project src/Katas.Web run
```

`dotnet watch` does hot-reload for many Blazor changes (UI tweaks, parameter additions) and full restarts when the change can't be hot-applied (DI registration, new types). The browser refreshes automatically.

## Adding a kata

See [CLAUDE.md](CLAUDE.md) for the authoring guide and voice — it has a separate contract
per track.

### Core & Advanced (`learn/`)

One markdown file. No projects, no tests to write.

```bash
# learn/phase-NN-slug/NNN-my-kata.md, with frontmatter and the sections
#   Concept / Key Insight / Experiment / Expected Output / Challenge /
#   [Deep Dive] / Common Mistakes
# Embed an interactive visualizer with a line: :::visual <key>
dotnet test tests/Katas.Web.Tests       # content integrity tests enforce the shape
./scripts/verify-learn-snippets.sh      # compiles and runs every Experiment snippet
```

Visualizer components live in `src/Katas.Web/Components/Visuals/` and are registered by key
in `VisualHost.razor`. A test fails the build if a kata references an unregistered key, or if
a registered key is never used.

### Interview Katas (`katas/`)

```bash
KATA_DIR=katas/core/0NN-my-new-kata
mkdir -p "$KATA_DIR/Solution" "$KATA_DIR/Tests"
# Write Solution/Solution.csproj, Solution/<Name>.cs
# Write Tests/Tests.csproj, Tests/<Name>Tests.cs
# Write README.md with YAML frontmatter + Problem / Clarifying Questions /
#   Solution / Walkthrough / Tradeoffs / Alternatives / Follow-up Questions /
#   Common Mistakes
```

## OSS publishing

`scripts/publish-oss.sh` mirrors a clean copy of the repo to a public OSS remote, stripping LLM-context files (`CLAUDE.md`, `.claude/`), internal scripts, and planning notes. See `.ossignore` for the full strip list.

```bash
./scripts/publish-oss.sh           # dry run
./scripts/publish-oss.sh --push    # actually push
```

## License

AGPL-3.0 (see [LICENSE](LICENSE)). Reference repos sourced into `references/` retain their own licenses; only original kata content is covered here.
