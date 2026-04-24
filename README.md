# dotnet-katas

Interview-oriented .NET katas sourced from real technical interview questions asked at top product and service companies (Microsoft, Amazon, Razorpay, Flipkart, Swiggy, Zomato, Paytm, Infosys, TCS, and others — India and abroad).

Each kata is:

- **Framed** as an interview-style problem (often paraphrased from a reported round)
- **Solved** with an idiomatic, production-quality C# reference implementation
- **Explained** technically — what the compiler, CLR, or framework actually does
- **Compared** against alternatives, with tradeoffs, follow-up questions, and common mistakes

A companion **Blazor Server** site (in `src/Katas.Web`) browses the katas, filters by topic / difficulty / company, and runs each kata's xUnit test suite on demand via a sandboxed `dotnet test` process.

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
│   ├── core/               C# / CLR / async / LINQ / collections
│   ├── web-api/            ASP.NET Core
│   ├── data/               EF Core + ADO.NET
│   └── patterns-dsa-perf/  patterns, DSA, perf
├── global.json             pins .NET 9 SDK
├── Directory.Build.props   shared csproj settings
├── dotnet-katas.sln
└── setup.md                install + bootstrap commands
```

## Topic buckets

| Folder              | Focus                                                    |
| ------------------- | -------------------------------------------------------- |
| `core/`             | Language + CLR, async, LINQ, collections, memory, Span   |
| `web-api/`          | ASP.NET Core middleware, DI, minimal APIs, auth          |
| `data/`             | EF Core change tracking, transactions, Dapper tradeoffs  |
| `patterns-dsa-perf/`| SOLID, design patterns, classic DSA, BenchmarkDotNet     |

## Difficulty

- **junior** — 0–2 years; syntax, core types, framework basics
- **mid** — 2–5 years; idiomatic use, common pitfalls, debugging
- **senior** — 5+ years; runtime internals, design tradeoffs, perf

## Quickstart

See [setup.md](setup.md) for the full install log. Short version:

```bash
cd ~/lab/katas/dotnet-katas
dotnet restore
dotnet build
dotnet test
dotnet run --project src/Katas.Web   # http://localhost:5000
```

## Adding a kata

See [CLAUDE.md](CLAUDE.md) for the authoring guide and voice. Skeleton:

```bash
KATA_DIR=katas/core/006-my-new-kata
mkdir -p "$KATA_DIR"
dotnet new classlib -n Solution -o "$KATA_DIR/Solution" -f net9.0
dotnet new classlib -n Starter  -o "$KATA_DIR/Starter"  -f net9.0
dotnet new xunit    -n Tests    -o "$KATA_DIR/Tests"    -f net9.0
dotnet add "$KATA_DIR/Tests/Tests.csproj" reference "$KATA_DIR/Solution/Solution.csproj"
# Write README.md with YAML frontmatter + Problem / Solution / Walkthrough / ...
```
