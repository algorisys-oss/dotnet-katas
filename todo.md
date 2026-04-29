# dotnet-katas — progress

## Completed

- [x] Solution scaffold: `global.json` (pins .NET 9), `Directory.Build.props` (TargetFramework net9.0, Nullable enable), `dotnet-katas.sln` with 4 projects.
- [x] `Katas.Core` library: Models (`Kata`, `Topic`, `Difficulty`, `KataFilter`, `RunResult`), `FrontmatterParser` (YamlDotNet), `KataCatalog` (filesystem scan + cache + query), `MarkdownRenderer` (Markdig).
- [x] `Katas.Runner` library: `DotnetTestRunner` spawns `dotnet test`, streams stdout/stderr line-by-line via `Channel<T>`, timeout + concurrency cap via `SemaphoreSlim`.
- [x] `Katas.Web` Blazor Server site: Home (landing + stats + topic grid), Catalog (filters by topic / difficulty / company / search), KataDetail (markdown render + RunPanel), Companies, About. Dark theme CSS.
- [x] `Katas.Web.Tests` unit tests — 10/10 passing (frontmatter parser + catalog loader).
- [x] 20 interview katas authored, each with README + Solution csproj + Tests csproj:
  - **core/** (5): 001-value-vs-ref, 002-boxing, 003-async-state-machine, 004-configureawait, 005-ienumerable-vs-iqueryable
  - **web-api/** (5): 001-middleware, 002-di-captive, 003-minimal-vs-controller, 004-model-binding, 005-versioning
  - **data/** (5): 001-ef-change-tracking, 002-n-plus-one, 003-transactions-isolation, 004-dapper-vs-efcore, 005-optimistic-concurrency
  - **patterns-dsa-perf/** (5): 001-singleton, 002-lru-cache, 003-channels, 004-span-zero-alloc, 005-solid-refactor
- [x] Install commands captured in `setup.md` for replayable bootstrap.
- [x] `.NET 9 SDK` installed locally at `~/.dotnet` via `dotnet-install.sh` (no sudo).
- [x] `dotnet restore && dotnet build` — clean, zero warnings, zero errors.
- [x] `dotnet test` — **93 / 93 tests green** across 21 projects (catalog + 20 kata test projects).
- [x] Site smoke test at `http://localhost:5000`:
  - `/` → 20 katas, 10 companies, 88 tags
  - `/catalog` → 20 kata cards render
  - `/kata/<slug>` → markdown detail + Run Tests button
  - `/companies` → 10 company links
- [x] Initial commit `004fa1c` on `main`; follow-up fixes committed.
- [x] `.gitignore` excluding `bin/`, `obj/`, `TestResults/`, editor caches.

## Pending

### Coverage — proposed next 10 katas (gap analysis 2026-04-29)

Recommended sequence: CI first, then the three web-api prereqs, then core, then open `microservices/` topic.

- [ ] **CI pipeline** (GitHub Actions): restore → build → test on push. Blocks nothing technically, but every new kata after this is verified automatically.
- [ ] `web-api/006-jwt-auth-policies` [mid] — JWT validation, claims, policy-based authz; in-process via `WebApplicationFactory`. Prereq for service-to-service auth.
- [ ] `web-api/007-httpclientfactory-socket-exhaustion` [mid] — DNS staleness, typed clients, named clients. Prereq for any inter-service HTTP.
- [ ] `web-api/008-polly-retry-circuit-breaker` [senior] — retry+jitter, circuit breaker, timeout, bulkhead. Prereq for saga compensation.
- [ ] `core/006-records-nullable-immutability` [mid] — `record` vs `record struct` vs `class`, value equality, `with`-expressions, NRT flow analysis.
- [ ] `core/007-lock-vs-interlocked-memory-model` [senior] — `volatile`, `Interlocked`, `lock`, double-checked locking, .NET memory model.
- [ ] `patterns-dsa-perf/006-mediatr-cqrs-pipeline` [mid] — `IPipelineBehavior` for validation/logging/transactions; CQRS read vs write split.
- [ ] **Open `microservices/` as 5th top-level topic** — extends `Topic` enum + `TopicExtensions` (slug, display name, parser) in `src/Katas.Core/Models/Topic.cs`; update `CLAUDE.md` allowed-topics list.
- [ ] `microservices/001-outbox-pattern` [senior] — dual-write fix; EF Core + in-memory bus + relay loop.
- [ ] `microservices/002-idempotency-keys` [mid] — `Idempotency-Key` header + dedupe table; classic Razorpay/Paytm question.
- [ ] `microservices/003-distributed-tracing-otel` [senior] — `ActivitySource`, propagation across two in-proc services, in-memory exporter.
- [ ] `microservices/004-saga-orchestration-vs-choreography` [senior] — order saga built both ways + compensation paths.

### Coverage — deferred (need infra)

- [ ] **Testcontainers harness**, gated by Docker presence on the host. Unlocks the katas below.
- [ ] `data/006-redis-cache-stampede` [senior] — single-flight, lock keys, jittered TTL.
- [ ] `microservices/005-rabbitmq-or-kafka` [senior] — MassTransit consumers, retry vs DLQ, outbox-to-broker.
- [ ] `data/007-postgres-advisory-locks` [senior] — pessimistic locking patterns Dapper/EF can't model cleanly.

### Site / runner

- [ ] Server-side syntax highlighting for code blocks (Markdig.SyntaxHighlighting or ColorCode).
- [ ] Copy-to-clipboard button on code blocks.
- [ ] Full-text search across kata body (currently only title / tag / id).
- [ ] Per-session rate limit on Run Tests (avoid a single user saturating `SemaphoreSlim` slots).
- [ ] Stricter runner sandboxing: memory / CPU caps via cgroups or a container wrapper.
- [ ] `/about` page: add links to repo + contributing notes.
- [ ] Unit-test the `DotnetTestRunner` itself with a fake kata fixture.
- [ ] Per-kata difficulty ramp: add "Starter/" folder for katas that benefit from boilerplate.
- [ ] Prism.js integration for client-side highlighting as a lightweight fallback (already has CSS, needs JS).
- [ ] Keyboard nav on catalog (j/k to move, enter to open).
- [ ] Accessibility pass: aria-labels, focus rings, color-contrast audit.

### Ops

- [ ] Deployment: Dockerfile + docker-compose for self-host; or publish to a PaaS.
- [ ] Populate additional katas beyond the seed 20 (60-100 total target).
