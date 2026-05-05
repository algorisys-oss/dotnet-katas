# dotnet-katas

**C#/.NET Interview Katas** — interview-oriented .NET katas sourced from real technical interview questions asked at top product and service companies (Microsoft, Amazon, Razorpay, Flipkart, Swiggy, Zomato, Paytm, Infosys, TCS, and others — India and abroad).

Each kata:

- **Framed** as an interview-style problem (often paraphrased from a reported round).
- **Solved** with an idiomatic, production-quality C# reference implementation.
- **Explained** technically — what the compiler, CLR, or framework actually does.
- **Compared** against alternatives, with tradeoffs, follow-up questions, and common mistakes.

A companion **Blazor Server** site (in `src/Katas.Web`) browses the katas, filters by topic / difficulty / company / tag / **skill tier**, and runs each kata's xUnit test suite on demand via a sandboxed `dotnet test` process.

## Layout

```
dotnet-katas/
├── src/
│   ├── Katas.Core/         domain + catalog loader (Markdig, YamlDotNet)
│   ├── Katas.Runner/       sandboxed `dotnet test` executor
│   └── Katas.Web/          Blazor Server site
├── tests/
│   └── Katas.Web.Tests/    catalog loader unit tests
├── katas/                  CONTENT — one folder per kata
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

See [CLAUDE.md](CLAUDE.md) for the authoring guide and voice. Skeleton:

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
