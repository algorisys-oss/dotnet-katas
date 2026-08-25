---
id: web-api/014-signalr-realtime
title: "SignalR realtime: broadcast, groups, and the Redis backplane for scale-out"
topic: web-api
subtopic: realtime
difficulty: senior
companies: []
tags: [signalr, websocket, realtime, redis, backplane]
estimated_minutes: 25
---

## Problem

Senior/Lead question:

> "How would you design a real-time notification system using SignalR and Redis backplane?"

Build a `ChatHub`:

- Broadcast a message to every connected client.
- Send to a specific group only (`chai-lovers` room).
- Join / leave groups dynamically.
- Welcome new connections individually.

Then explain why a **Redis backplane** is needed when you scale horizontally, and what alternatives exist.

## Clarifying Questions

- How many concurrent connections: hundreds, thousands, millions?
- One server instance or many?
- Public-facing (browsers) or internal services?
- What's the message rate per connection? Affects whether you need bounded throughput.
- Do messages need durability (survive server restart) or fire-and-forget?

## Solution

```csharp
public class ChatHub : Hub
{
    public Task BroadcastAsync(string user, string message) =>
        Clients.All.SendAsync("ReceiveMessage", user, message);

    public Task SendToRoomAsync(string room, string user, string message) =>
        Clients.Group(room).SendAsync("ReceiveMessage", user, message);

    public Task JoinRoomAsync(string room) =>
        Groups.AddToGroupAsync(Context.ConnectionId, room);

    public Task LeaveRoomAsync(string room) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, room);

    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("Welcome", Context.ConnectionId);
        await base.OnConnectedAsync();
    }
}

// Wire up:
services.AddSignalR();
app.MapHub<ChatHub>("/hubs/chat");
```

## Walkthrough

### What SignalR is

SignalR is .NET's framework for **server-pushed real-time messaging**. Clients (browser JS, .NET, Java, Swift) open a long-lived connection to a Hub; the server can push messages to them at any time without the client polling.

Under the hood, SignalR negotiates the best transport:

1. **WebSocket** (preferred): full-duplex, low-latency, persistent.
2. **Server-Sent Events.** Server-only push; one direction.
3. **Long Polling.** Fallback for environments that block both above.

The framework handles transport negotiation, reconnection, message framing, JSON / MessagePack serialisation. You write hub methods and client handlers.

### Hub: the server-side endpoint

```csharp
public class ChatHub : Hub
{
    public Task BroadcastAsync(string user, string message) =>
        Clients.All.SendAsync("ReceiveMessage", user, message);
}
```

The hub has access to:

- **`Clients.All`**: every connection across all hub instances.
- **`Clients.Caller`**: the connection that invoked this method.
- **`Clients.Group(name)`**: connections subscribed to a named group.
- **`Clients.User(userId)`**: connections owned by a specific user (when authentication is wired).
- **`Clients.AllExcept(connectionIds)`**: broadcast minus listed connections.

The client invokes a hub method (`InvokeAsync("BroadcastAsync", ...)`); the hub method calls back via `Clients.X.SendAsync("ClientHandler", ...)`. Two-way communication.

### Groups: the room model

SignalR's group is a tag attached to connection ids:

```text
Connection abc-123  →  groups: { "chai-lovers", "vip-customers" }
Connection xyz-789  →  groups: { "vip-customers" }

SendAsync to "chai-lovers" → reaches abc-123 only
SendAsync to "vip-customers" → reaches both
```

Groups are **per-hub**; different hubs have separate group namespaces. Groups are **per-server unless you have a backplane**: see below.

The kata's `Group_isolation_only_room_members_get_the_message` test demonstrates: one client joins `chai-lovers` and sends; another client (not in the group) doesn't receive the message.

### When you scale to multiple servers: the backplane

Single-instance SignalR works perfectly for ~1-5k concurrent connections on modest hardware. Beyond that, you scale horizontally: multiple servers behind a load balancer.

Now you have a problem:

```text
[ Load Balancer ]
       │
   ┌───┴───┐
   ↓       ↓
[ Server A ]   [ Server B ]
  Connections:  Connections:
   - alice       - bob
   - carol       - dan
```

Alice (on A) sends a broadcast. Server A's `Clients.All` sees only Alice and Carol. Bob and Dan (on B) don't receive it.

The fix: a **backplane**, a shared message bus that forwards events between server instances.

```text
                Redis (or other backplane)
                  ↑              ↑
              forwards        forwards
                  │              │
[ Server A ]                  [ Server B ]
   Alice broadcasts                 ↓
       ↓                       Bob and Dan get the message via Redis
       Carol gets it locally
```

#### Wire-up: Redis backplane

```csharp
services.AddSignalR()
    .AddStackExchangeRedis(builder.Configuration.GetConnectionString("Redis"));
```

That's it. Every `Clients.All`, `Clients.Group`, etc. now publishes to a Redis pub/sub channel; every server instance subscribes; messages reach connections regardless of which server holds them.

#### Other backplane options

- **Azure SignalR Service.** Managed; handles connections AND backplane in one. Drop in with `services.AddSignalR().AddAzureSignalR(...)`. Connections move from your servers to Azure; you get unlimited scale-out for a price.
- **NATS, RabbitMQ** (via custom backplane): niche.

#### Backplane cost

Every message has an extra hop:

```
Without backplane:  Server → Client (1 hop)
With Redis:         Server → Redis → All servers → Client (2-3 hops)
```

Per-message latency grows by 1-5 ms. Throughput on Redis pub/sub caps around 10-50k messages/sec depending on Redis setup. For very high-fanout, message-heavy workloads (financial tickers, multiplayer games), Azure SignalR Service or sharded backplanes apply.

### Authentication

Hubs respect `[Authorize]` like controllers. The `Context.UserIdentifier` exposes the authenticated user id (after wiring up an `IUserIdProvider`). Authorisation policies can gate specific methods or groups.

```csharp
[Authorize]
public class ChatHub : Hub
{
    [Authorize(Roles = "Admin")]
    public Task BroadcastAsync(string message) => ...;
}
```

For JWT auth, configure the JWT bearer scheme to extract the token from the `?access_token=` query string for WebSocket connections (browsers can't send `Authorization` headers on WebSocket upgrade requests).

### Connection lifecycle

```text
Client connects   → OnConnectedAsync fires → hub knows the connection id
Client invokes    → hub method runs synchronously
Client disconnects → OnDisconnectedAsync fires → groups cleaned up automatically
```

Use `OnConnectedAsync` to register session metadata, send a welcome, log connect events. Use `OnDisconnectedAsync` to update presence ("user X went offline"), clean up server-side state tied to the connection.

The framework reconnects automatically on transient network failures. The reconnected client gets a *new* connection id: your code should treat connection id as ephemeral.

### When NOT to use SignalR

- **One-direction notifications**: server pushes, client doesn't talk back. Server-Sent Events (SSE) is simpler and lighter.
- **High-frequency game-state sync** (real-time multiplayer FPS): SignalR's overhead per message is ~10× a raw UDP gameloop. Use WebRTC / custom protocols.
- **gRPC streaming** for service-to-service real-time. SignalR is browser-shaped; gRPC is service-shaped.
- **Long-running subscriptions to small pieces of data**: a polling endpoint (or GraphQL subscription) may be cheaper.

### Operational concerns

- **Sticky sessions**: with multiple servers and SSE / Long Polling fallback, you need session affinity. WebSocket is fine without (each connection lives on one server).
- **Connection count limits**: each server holds N persistent connections; OS-level limits (open file descriptors) matter at 10k+ per box.
- **Memory per connection**: ~10 KB per SignalR connection. For 100k connections, plan ~1 GB just for state.
- **Pinned messages / replay**: SignalR doesn't store messages. If a client misses one (offline), it stays missed unless you implement application-level persistence.

For "delivered exactly once even across disconnects" semantics, you need a durable queue + replay-on-reconnect on top of SignalR.

## Tradeoffs

SignalR's value is what it hides: transport negotiation across WebSocket, SSE, and long polling, automatic reconnection, message framing, and the group abstraction. You pay in per-message overhead, roughly 10× a raw socket loop, which is invisible for a chat app and disqualifying for a game loop. Dropping to `System.Net.WebSockets` gets that overhead back and costs you all four features.

The backplane is the decision that changes your architecture. One instance handles 1-5k connections and `Clients.All` genuinely means all. Add a second and it means "all on this box", so Alice's broadcast never reaches Bob. Redis pub/sub fixes that for one line of configuration and charges 1-5 ms per message against a ceiling around 10-50k messages/sec. Azure SignalR Service raises the ceiling and moves the connections off your servers, priced accordingly.

Sticky sessions are a deployment constraint hiding inside the transport list. WebSocket connections live on one server for their lifetime, so affinity is irrelevant. The moment SSE or long polling comes in as a fallback, a client's requests must return to the same instance and you need affinity at the load balancer. Deploying WebSocket-only removes the requirement, and removes your fallback for restrictive networks along with it.

Connection count is a memory budget, not just a limit. At roughly 10 KB of state per connection, 100k connections is about 1 GB before your application stores anything of its own, and the OS file-descriptor ceiling shows up around the same scale. That number sets your instance count, and it is per-instance no matter what the backplane does.

The missing feature is durability. SignalR delivers to whoever is connected right now and forgets. A client offline for ten seconds misses those ten seconds, and reconnection hands it a new connection id rather than a replay. Any "delivered even across disconnects" requirement means a durable store plus replay-on-reconnect layered on top, which is a bigger system than the hub.

## Alternatives

1. **Server-Sent Events.** One-way push over plain HTTP. Lighter than SignalR; no client→server channel.
2. **WebSocket directly** (`System.Net.WebSockets`): no framework overhead but no transport negotiation, reconnection, group abstraction.
3. **Azure SignalR Service.** Managed, scale-out friendly, expensive at high scale.
4. **gRPC streaming.** For service-to-service or .NET-only client real-time.
5. **MQTT.** For IoT scale-out scenarios (millions of low-bandwidth connections).
6. **Pulsar / Kafka.** For high-throughput event streaming. Different shape; not for direct browser delivery.

## Follow-up Questions

- A user opens 5 browser tabs. They all want the same notifications. How does SignalR handle that? (5 connections; broadcast to user reaches all.)
- The Redis backplane goes down. What happens to existing connections? (Local-only; cross-server messages stop until Redis returns.)
- For a financial ticker pushing 10k updates/sec to 50k clients, does SignalR scale? (Yes with Azure SignalR or sharded backplane; vanilla Redis backplane struggles.)
- How do you guarantee a message reaches a client that's offline? (You can't, persist outside SignalR; replay on reconnect.)
- What's the difference between `Groups` and `Users` in SignalR's targeting?

## Common Mistakes

- **Single-server SignalR + load balancer.** Half the messages get lost on broadcast. Always include a backplane in multi-server deployments.
- **Missing sticky sessions.** Long Polling fallback breaks; reconnections fail.
- **Using SignalR for service-to-service.** GRPC streaming is the better fit.
- **Storing per-connection state in process memory** without considering reconnect: state is lost on every reconnect.
- **No connection limits / rate limits.** One bad client can DoS by opening unlimited connections.
- **Forgetting to wire up auth for WebSocket transport.** `Authorization` header doesn't work on WebSocket upgrade; use `?access_token=` query string.
