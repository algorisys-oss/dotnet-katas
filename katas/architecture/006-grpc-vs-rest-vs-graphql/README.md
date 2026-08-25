---
id: architecture/006-grpc-vs-rest-vs-graphql
title: "gRPC vs REST vs GraphQL: pick the right protocol for the right job"
topic: architecture
subtopic: api-design
difficulty: senior
companies: []
tags: [grpc, rest, graphql, api-design, architecture]
estimated_minutes: 25
---

## Problem

Architect-level question:

> "Discuss the architectural trade-offs between gRPC, GraphQL, and REST for internal service-to-service communication."

Three protocols. None is universally right. Build tiny illustrative shapes for each and explain when each one is the better answer: for **internal** services and for **public** APIs.

## Clarifying Questions

- Public API (consumed by third parties / browsers) or internal (service-to-service)?
- High throughput / low latency, or moderate scale + high developer experience?
- Polyglot ecosystem or .NET-only?
- Mobile clients with bandwidth constraints?
- Versioning strategy: backwards-compatible required, or rolling deploys OK?

## Solution

Three minimal shapes:

```csharp
// REST: resource + verb + JSON
public Product Get(int id) => _store[id];
public Product Create(Product p) { _store[p.Id] = p; return p; }

// gRPC: typed request/response, contract-first via .proto
public Task<GetProductResponse> GetProductAsync(GetProductRequest req, CancellationToken ct);

// GraphQL: client-shaped response
public Dictionary<string, object?> Query(int id, ISet<string> fieldsToReturn);
```

## Walkthrough

### The three at a glance

| Aspect              | REST                       | gRPC                         | GraphQL                          |
|---------------------|----------------------------|------------------------------|----------------------------------|
| **Wire format**     | JSON over HTTP/1.1 or 2    | Protobuf over HTTP/2         | JSON over HTTP/1.1 or 2          |
| **Contract**        | OpenAPI (often retrofitted)| `.proto` (mandatory, codegen)| SDL schema (mandatory)           |
| **Typing**          | dynamic / typed-by-doc     | strongly typed, code-generated| typed schema                    |
| **Streaming**       | SSE / long-poll workarounds| native bidi / server / client | subscriptions over WebSocket    |
| **Browser support** | first-class                | via grpc-web (extra layer)    | first-class                     |
| **Caching**         | HTTP caching primitives    | minimal                       | per-query (complex)             |
| **Discoverability** | URL conventions, docs      | .proto file is the spec       | introspection query             |
| **Best for**        | public APIs, CRUD          | internal RPC, polyglot fleets | aggregator APIs, mobile/UI BFFs |

### REST: the default

The most common choice. Resources have URLs (`/products/42`); HTTP verbs encode intent (`GET`, `POST`, `PUT`, `DELETE`); JSON is the wire format.

✅ **Universally supported.** Every language, every framework, every browser.
✅ **HTTP-native.** Caching, CDNs, proxies, log analysers all understand it.
✅ **Easy to test.** `curl`, Postman, browser dev tools.
✅ **No code generation step.** Add a route, ship.

❌ **Loose typing.** OpenAPI is bolted on, often drifts from reality. Wrong field name → 200 OK with broken behaviour.
❌ **Over-fetch / under-fetch.** Mobile clients pull 5 KB to render 200 bytes; or make 5 sequential calls (waterfall) when one would do.
❌ **Versioning is awkward.** `/v2/` URL paths, header-based, content negotiation: all valid, all annoying.

REST is the right answer when:

- Your API is public-ish and consumed by unknown clients.
- The shape is mostly CRUD.
- The team values simplicity over throughput.

### gRPC: the typed RPC

Contract-first: define services and messages in a `.proto` file, generate client + server code in any language. Wire format is binary protobuf, transport is HTTP/2.

```proto
service ProductService {
  rpc GetProduct(GetProductRequest) returns (GetProductResponse);
  rpc ListProducts(ListProductsRequest) returns (ListProductsResponse);
  rpc StreamPriceUpdates(StreamRequest) returns (stream PriceUpdate);
}

message GetProductRequest { int32 id = 1; }
message Product { int32 id = 1; string name = 2; double price = 3; }
```

✅ **Strong typing across services and languages.** Compiler errors when contracts drift. Ideal for polyglot fleets.
✅ **Smaller payloads.** Binary protobuf is 30–50 % the size of equivalent JSON.
✅ **Faster.** HTTP/2 multiplexing + binary serialisation = 2–3× higher throughput than REST in benchmarks.
✅ **Streaming.** Native support for client-streaming, server-streaming, and bidirectional. No SSE / WebSocket gymnastics.
✅ **Versioning is built in.** Field tags are stable; you can add fields without breaking clients.

❌ **Browser-unfriendly.** Browsers can't speak HTTP/2 frames directly; need `grpc-web` proxy. Doesn't compose with HTTP caching.
❌ **Code-gen required.** Build pipeline now needs `protoc`; PRs that change `.proto` regenerate code in every consuming language.
❌ **Tooling immaturity for some languages.** .NET is well-supported; some niches less so.
❌ **Harder to debug.** Binary on the wire means `tcpdump` doesn't help; `grpcurl` is fine but adds a learning curve.

gRPC is the right answer when:

- Internal service-to-service in a polyglot fleet.
- Throughput / latency matters (5+ services per request, or 100k+ req/s).
- Streaming is a first-class need.

### GraphQL: client-shaped responses

The client describes the response shape; the server fulfils only what's asked.

```graphql
query {
  product(id: 42) {
    id
    name
    # price not requested → not returned
  }
}
```

✅ **No over-fetch / under-fetch.** Mobile clients ask for exactly what they render.
✅ **One endpoint, all queries.** Aggregating data across multiple resources (joins, "give me orders + customer + items") is a single round-trip.
✅ **Strong schema.** SDL describes the entire API; introspection lets tools auto-generate.
✅ **Subscriptions** for real-time pushes (WebSocket-based).

❌ **Complex on the server.** Resolver functions per field; N+1 query problems are the default until you add a DataLoader.
❌ **Caching is hard.** HTTP caching doesn't apply (every query is unique). Per-resolver caching adds complexity.
❌ **Authorisation is per-field.** "Can this user see the `salary` field?" multiplied across hundreds of types.
❌ **Query complexity attacks.** Nested queries can DoS the server. Need depth limits, complexity scoring.

GraphQL is the right answer when:

- You're building a **Backend-for-Frontend** for a UI / mobile app.
- Multiple consumers want different shapes from the same data.
- Aggregating across services is a frequent pattern.

It's the wrong answer for: simple CRUD, public APIs consumed by unknown clients, server-to-server hot paths.

### When the question is "internal service-to-service"

For internal RPC with no browser involvement:

- **gRPC wins on throughput, type safety, and streaming.** This is its happy path.
- **REST is fine** for low-traffic admin or batch APIs where simplicity trumps performance.
- **GraphQL is the wrong fit** internally: it's a client-aggregation pattern, not a service-mesh communication pattern.

Most modern .NET internal architectures pick **gRPC for service-to-service** and **REST for public-facing endpoints**, sometimes with **GraphQL as a Backend-for-Frontend** in front of multiple internal services.

```text
[ React / iOS / Android ]
           │
           ↓  GraphQL
   ┌─────────────────────┐
   │     BFF / Gateway   │ ←── handles aggregation, auth, response shaping
   └─────────────────────┘
           │
           ↓  gRPC (internal)
   ┌─────────────────────┐
   │  OrderService       │
   │  PaymentService     │
   │  InventoryService   │
   └─────────────────────┘
```

### What about OData / SignalR / SOAP?

- **OData.** REST + queryable. Niche; mostly Microsoft / enterprise CRUD.
- **SignalR.** WebSocket abstraction for real-time push. Different problem; complementary, not competitive.
- **SOAP.** XML-based, contract-first, enterprise legacy. Almost never the right new choice.

### Versioning across the three

| Protocol | How                                                                 |
|----------|---------------------------------------------------------------------|
| REST     | URL prefix `/v2/`, header `Accept-Version`, content type `application/vnd.acme.v2+json` |
| gRPC     | New `.proto` package per major version; field tags are forever |
| GraphQL  | Add new fields, deprecate old ones with `@deprecated`. Pure additive. |

GraphQL has the cleanest versioning story in theory: never break, always add. In practice, deprecated fields linger forever and the schema bloats.

### Performance numbers (rough, .NET 9)

For a "get one product" call, end-to-end:

| Protocol      | Latency (P50, local)  | Throughput (single core) |
|---------------|------------------------|---------------------------|
| REST + JSON   | ~3 ms                  | ~30k req/s                |
| gRPC + Protobuf | ~1.5 ms              | ~80k req/s                |
| GraphQL + JSON | ~5 ms (one resolver) | ~20k req/s                |

The differences widen with payload size and call depth. Real-world numbers depend on JIT warm-up, network, serialiser tuning, and consumer count.

### Picking heuristic

Ask in order:

1. **Public API or internal?** Public → REST or GraphQL. Internal → gRPC unless reason not to.
2. **UI/mobile client with diverse needs?** GraphQL.
3. **Polyglot service mesh, throughput-sensitive?** gRPC.
4. **Simple CRUD, public/internal, prefer simplicity?** REST.

Most architectures end up with **two** protocols: REST or GraphQL on the edge, gRPC inside.

## Tradeoffs

The first question is not which is fastest but who is calling. A browser rules gRPC out unless you accept a `grpc-web` proxy in the path. An unknown third-party consumer rules out anything that needs code generated from your `.proto`. Once the caller is a service you own inside a fleet you control, those constraints fall away and throughput and type safety get to decide.

Internally the numbers justify gRPC: roughly 1.5 ms against REST's 3 ms, 80k req/s against 30k on a single core, protobuf payloads at 30-50 % of the JSON equivalent. Those gaps widen with payload size and call depth, so a request fanning out to five services compounds the difference five times. You pay in build pipeline. `protoc` joins the build, every `.proto` change regenerates clients in every consuming language, and binary on the wire means `tcpdump` stops helping you.

REST's advantage was never performance. It is that HTTP caching, CDNs, proxies, log aggregators, `curl`, and every developer already understand it, and adding an endpoint needs no generation step. That is worth more than 2× throughput on an admin API serving 40 requests a minute and worth nothing on a hot internal path. Its real cost is that the contract is a document rather than a compiler check, so a renamed field returns 200 OK with broken behaviour.

GraphQL solves over-fetch, and it is the wrong tool wherever that is not the problem. A mobile client rendering 200 bytes out of a 5 KB response, or a screen needing three resources in one round-trip, is what it was built for. It charges a resolver per field with N+1 as the default until DataLoader is wired, per-field authorisation across every type in the schema, and caching you build yourself because every query is unique. Query-complexity limits are not optional either, since a deeply nested query is a denial-of-service vector.

Versioning divides them in a way that only surfaces in year two. gRPC field tags are permanent, so additive changes never break a client. GraphQL is additive by design with `@deprecated`, which in practice means deprecated fields never leave and the schema accretes. REST has three competing conventions, none of them pleasant, which is why a `/v2/` tends to end up maintained forever alongside `/v1/`.

Most architectures land on two, and that is the answer worth giving: REST or GraphQL at the edge where callers are unknown or browser-shaped, gRPC behind it where they are neither. Forcing one protocol across the whole system means paying its weakness in the half it does not suit.

## Alternatives

1. **JSON-RPC.** REST without the resource ceremony. Niche.
2. **SOAP.** Legacy XML RPC. Avoid in new code.
3. **WebSockets / SignalR.** For full-duplex real-time. Complementary to all three.
4. **Custom binary protocols** (FIX, MQTT): for specific domains (finance, IoT).
5. **Server-Sent Events (SSE)**: one-way streaming over HTTP. Simpler than WebSocket for read-only feeds.

## Follow-up Questions

- Why does HTTP caching not work for GraphQL? (Every query is a unique POST body.)
- Your team has 30 services in 6 languages. Pick one protocol; defend it.
- A mobile client downloads 50 KB to render a 5 KB view. Which protocol fixes this?
- gRPC streaming vs WebSocket: when would you pick each?
- A public API that needs to support browsers and mobile and IoT devices. REST or GraphQL?

## Common Mistakes

- **gRPC for public APIs.** Browsers can't talk it directly; consumers struggle.
- **GraphQL for internal RPC.** Overkill; introduces N+1 problems by default.
- **REST without OpenAPI.** Typing drifts; consumers break in production.
- **Picking based on hype.** GraphQL wave 2018-2020; many teams adopted it for CRUD where REST would have been fine.
- **Mixing protocols within a service.** REST and gRPC on the same server is doable but confusing; each consumer must pick a path.
- **Optimising payload size** when latency is the actual bottleneck (or vice versa).
