---
id: patterns-dsa-perf/027-mocking-with-moq
title: "Mocking with Moq: AAA, Setup, Verify, and when NOT to mock"
topic: patterns-dsa-perf
subtopic: testing
difficulty: mid
companies: []
tags: [testing, moq, mock, aaa, unit-test, dependency-injection]
estimated_minutes: 18
---

## Problem

Junior interview question:

> "How would you unit test a controller or service that depends on a repository?"

Build:

1. An `OrderShipper` service that depends on `IOrderRepository`, `IShippingApi`, `IClock`.
2. Unit tests using **Moq** that mock each dependency with `Setup` and verify interactions with `Verify`.
3. A simple `DiscountCalculator` test demonstrating the **AAA** pattern (Arrange / Act / Assert) without mocks.

Then explain when **not** to mock, and what to use instead.

## Clarifying Questions

- Are dependencies behind interfaces or concrete classes? Moq mocks interfaces and virtual members; sealed concrete classes are harder.
- Does the SUT have many collaborators or just one? Heavy-mock tests signal a class doing too much.
- Are you testing behaviour (does it call X with the right arg?) or output (does it return Y)? Different test styles.
- Could you use a real implementation (in-memory DB, fake HttpClient handler) instead of a mock? Often simpler and more realistic.

## Solution

```csharp
public class OrderShipper
{
    private readonly IOrderRepository _repo;
    private readonly IShippingApi _shipping;
    private readonly IClock _clock;
    public OrderShipper(IOrderRepository repo, IShippingApi shipping, IClock clock) { ... }

    public async Task<ShipResult> ShipOrderAsync(int orderId, CancellationToken ct) { ... }
}

[Fact]
public async Task ShipOrder_succeeds_when_order_valid_and_carrier_accepts()
{
    // Arrange
    var repo = new Mock<IOrderRepository>();
    var shipping = new Mock<IShippingApi>();
    var clock = new Mock<IClock>();

    repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
        .ReturnsAsync(new Order(1, "Alex", 1500m, false));
    shipping.Setup(s => s.ShipAsync(1, It.IsAny<CancellationToken>()))
        .ReturnsAsync(true);
    clock.SetupGet(c => c.UtcNow)
        .Returns(new DateTimeOffset(2024, 5, 5, 10, 0, 0, TimeSpan.Zero));

    var sut = new OrderShipper(repo.Object, shipping.Object, clock.Object);

    // Act
    var result = await sut.ShipOrderAsync(1, default);

    // Assert
    Assert.True(result.Success);
    repo.Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
}
```

## Walkthrough

### The AAA pattern

Every unit test has three phases:

```text
Arrange: set up inputs and dependencies
Act    : invoke the system under test
Assert : verify the outcome
```

Visual separation (blank lines between phases) makes tests scannable. Test runners care about the assert; humans care about the structure.

```csharp
[Fact]
public void Discount_works()
{
    // Arrange
    var calc = new DiscountCalculator();

    // Act
    var result = calc.Apply(1000m, percent: 10);

    // Assert
    Assert.Equal(900m, result);
}
```

For tests with mocks, Arrange grows (Setup calls); Act stays a single line; Assert can include both result-checks and `Verify(...)` calls.

### Moq fundamentals

```csharp
var repo = new Mock<IOrderRepository>();

// Setup: configure what the mock returns when called.
repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()))
    .ReturnsAsync(new Order(1, "Alex", 1500m, false));

// Pass the mock's underlying object to the SUT.
var sut = new OrderShipper(repo.Object, ...);

// After Act, verify the mock was used as expected.
repo.Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
```

The pieces:

- **`Mock<T>`**: wraps an interface (or virtual class) and provides a fake implementation.
- **`Setup(...)`**: define what happens when a method is called with matching arguments.
- **`Returns` / `ReturnsAsync`**: what the method should return.
- **`It.IsAny<T>()`**: argument matcher; matches any value of that type.
- **`It.Is<T>(predicate)`**: argument matcher with a predicate.
- **`Verify(...)`**: assert the method was called with matching arguments.
- **`Times.Once / Never / Exactly(n) / AtLeast(n)`**: call-count assertions.

### What to assert

The kata's tests show two assertion styles:

```csharp
// Result-based: verify the return value.
Assert.True(result.Success);
Assert.Contains("2024-05-05", result.Message);

// Behaviour-based: verify the right calls were made (or not made).
repo.Verify(r => r.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
shipping.Verify(s => s.ShipAsync(...), Times.Never);
```

Result-based is stronger when the function has a meaningful output. Behaviour-based is necessary when the function's "output" is a side-effect (DB save, HTTP call, message published).

The crucial behaviour-based assertions in the kata:

- "When carrier rejects, no save happens": proves the bug-prevention logic.
- "When already shipped, shipping is never called": proves the early-exit guard.

These are what you can't test with output assertions alone.

### `Mock.Of<T>()` for don't-care collaborators

When a test doesn't care about a collaborator, `Mock.Of<T>()` creates a default-behaviour mock in one expression:

```csharp
var sut = new OrderShipper(repo.Object, Mock.Of<IShippingApi>(), Mock.Of<IClock>());
```

Reads as "give me a fake shipping API; I don't care what it does". Methods on the fake return `default(T)` for all calls.

For tests where the carrier *should* never be called, this is fine because the SUT's logic shouldn't reach it. For tests where the carrier IS called, you need a configured `Mock<T>` with `Setup`.

### Argument matchers

```csharp
// Exact match: only fires on this specific value.
repo.Setup(r => r.GetAsync(1, It.IsAny<CancellationToken>()));

// Any value of the type: fires on any int.
repo.Setup(r => r.GetAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()));

// Predicate: fires only when the predicate is true.
repo.Verify(r => r.AddAsync(It.Is<Order>(o => o.Shipped), It.IsAny<CancellationToken>()),
    Times.Once);
```

The kata's `ShipOrder_succeeds...` test uses `It.Is<Order>(o => o.Shipped)` to verify the order saved was the *modified* one with `Shipped = true`, not the original.

### When NOT to mock: the painful test smell

Heavy mocking is a sign of design problems:

**Smell 1: 5+ mocks per test.**
The class under test has too many collaborators. Split it.

**Smell 2: Tests mostly verify mocks, not behaviour.**
"This calls X then Y then Z" tests are fragile; they break on refactor even when the behaviour is unchanged.

**Smell 3: Tests need to mock implementation details.**
"Mock the EF Core internal X": that's not testable, it's tangled. Refactor to push the dependency to a higher-level interface.

**Smell 4: Tests need `Setup` for every method.**
The class is a coordinator with no logic of its own. Maybe it doesn't need a unit test: exercise it through an integration test instead.

### Use real implementations when possible

For a service that uses `DbContext`:

```csharp
// Don't mock DbContext.
var dbMock = new Mock<MyDbContext>();   // hard, fragile, leaks abstraction.

// Use SQLite in-memory instead.
var options = new DbContextOptionsBuilder<MyDbContext>()
    .UseSqlite("DataSource=:memory:")
    .Options;
await using var db = new MyDbContext(options);
```

SQLite gives real EF Core semantics in tests, no mocking needed. The kata's data and architecture katas use this pattern.

For HttpClient:

```csharp
// Don't mock HttpClient (sealed, hard).
var httpMock = new Mock<HttpClient>();   // breaks on every method override.

// Use a custom HttpMessageHandler.
var handler = new ScriptedHandler(HttpStatusCode.OK);
var client = new HttpClient(handler);
```

The kata `web-api/016-httpclient-resilience-polly` does exactly this.

### Strict vs Loose mocks

Default Moq is **loose**: unconfigured calls return `default(T)`. Some teams prefer **strict**:

```csharp
var repo = new Mock<IOrderRepository>(MockBehavior.Strict);
```

Strict mocks throw if any unconfigured method is called. Pros: catches "I forgot to setup this" early. Cons: every test method must be configured, even unused ones; verbose.

Loose is the common default. Use strict when you want to enforce "no unexpected calls".

### Test naming

Three style schools:

1. **`MethodName_Condition_ExpectedOutcome`**: `ShipOrder_when_already_shipped_returns_false`.
2. **Plain English sentence.** `Already_shipped_orders_are_not_re_shipped`.
3. **Given-When-Then.** `GivenShippedOrder_WhenShipping_ThenReturnsAlreadyShipped`.

Pick one per project. The kata uses style 1 with snake_case. Whatever you pick, the test name should make the failure message readable without opening the test code.

### When unit tests aren't worth writing

- **Trivial property getters / setters.** Covered by the compiler.
- **DI wiring.** Integration tests cover this better.
- **Methods that just delegate to a single dependency.** The test mostly verifies the delegation, which is barely worth it.
- **UI / view code.** Tests are brittle; cover with snapshot or integration tests.

Spend test budget on logic that has branches, edge cases, and meaningful business rules.

### Moq alternatives

- **NSubstitute.** Same shape, fluent syntax: `repo.GetAsync(1).Returns(order)`.
- **FakeItEasy.** Similar to NSubstitute.
- **Hand-rolled fakes.** Sometimes a 5-line `FakeRepo` class is clearer than 3 mock setups.

For .NET, Moq is the most common choice but the alternatives are all viable. NSubstitute reads more naturally to many developers.

## Tradeoffs

The axis that matters is not Moq against its rivals, it is mock against the real thing. A mock gives exact control and an instant test, and it also encodes your belief about how the dependency behaves. When that belief is wrong the test passes and production does not. SQLite in-memory gives real EF Core translation, real constraint violations, and real query semantics for a few milliseconds more per test; a `ScriptedHandler` gives real `HttpClient` behaviour including status-code handling. Mock when the real thing is slow, non-deterministic, or costs money. Otherwise use it.

Behaviour assertions and result assertions cover different ground, so the choice is usually both. `Assert.True(result.Success)` cannot show that the carrier was never called for an already-shipped order, and `Verify(..., Times.Never)` cannot show the returned message was right. The two assertions carrying real weight in this kata are behavioural, because the behaviour under test is a side effect that never reaches the return value. What you pay for them is coupling to structure: a test asserting "calls X then Y then Z" breaks on a refactor that changed nothing observable. Verify the calls with domain meaning, the save that must not happen and the charge that must happen once, and leave the rest alone.

Mock count is a design signal, not a testing decision. Five mocks in one test means the class under test has five collaborators, and no amount of test cleverness fixes that. A class needing `Setup` on every method of every dependency is a coordinator with no logic of its own, and an integration test tells you more about it than a unit test can.

Strict against loose is a smaller, genuine trade. Loose mocks return `default(T)` for anything unconfigured, which keeps tests short and lets an unexpected call slip past as a null. Strict throws on the first unconfigured call, catching exactly that, and charges you a `Setup` line for every method the code touches including ones you do not care about. Loose is the sane default; strict earns its keep in a test that is specifically about what must not be called.

## Alternatives

1. **NSubstitute.** Fluent alternative to Moq.
2. **Hand-rolled fakes.** Sometimes the cleanest.
3. **Integration tests.** When many mocks would be needed.
4. **Property-based testing** (FsCheck): for invariants over input ranges.
5. **Snapshot tests** for output shapes.

## Follow-up Questions

- A method calls 5 collaborators in sequence. Test asserts the order. How brittle is that? (Very, refactors break it.)
- Why is mocking `DbContext` painful but mocking `IRepository` easy?
- How does Moq handle async methods? (`ReturnsAsync` and `ThrowsAsync` shortcuts.)
- A test mocks `ILogger<T>` and asserts `LogInformation` was called. Is that worth doing?
- Three tests share the same Setup. Where does the shared code go? (Constructor, [Theory], or a helper method.)

## Common Mistakes

- **Mocking everything** including value types and DTOs.
- **Verify after Setup with no Act.** The test passes for the wrong reason.
- **Strict mocks in trivial tests.** Verbose with no benefit.
- **Tests that verify the *order* of calls**: fragile to refactor.
- **Mocking sealed concrete classes.** Moq can't; refactor or use real instances.
- **Heavy mock setup repeated across tests.** Extract to a helper or use a builder.
