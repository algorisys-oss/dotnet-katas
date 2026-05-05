using Solution;
using Xunit;

namespace Tests;

public class StranglerFigTests
{
    [Fact]
    public async Task Default_routes_to_legacy()
    {
        var legacy = new LegacyBackend();
        var newer = new NewBackend();
        var router = new StranglerRouter(legacy, newer);

        await router.HandleAsync("/orders/42", default);
        await router.HandleAsync("/users/7", default);

        Assert.Equal(2, legacy.Calls.Count);
        Assert.Empty(newer.Calls);
    }

    [Fact]
    public async Task Migrating_a_prefix_routes_matching_paths_to_new_backend()
    {
        var legacy = new LegacyBackend();
        var newer = new NewBackend();
        var router = new StranglerRouter(legacy, newer);

        router.Migrate("/users/", StranglerRouter.Route.New);

        await router.HandleAsync("/users/42", default);     // → new
        await router.HandleAsync("/orders/42", default);    // → legacy

        Assert.Single(legacy.Calls);
        Assert.Equal("/orders/42", legacy.Calls[0]);
        Assert.Single(newer.Calls);
        Assert.Equal("/users/42", newer.Calls[0]);
    }

    [Fact]
    public async Task Mirror_mode_calls_both_returns_legacy_result_and_logs_mismatches()
    {
        var legacy = new LegacyBackend();
        var newer = new NewBackend();
        var router = new StranglerRouter(legacy, newer);

        router.Migrate("/users/", StranglerRouter.Route.Mirror);

        var result = await router.HandleAsync("/users/42", default);

        Assert.StartsWith("legacy:", result);
        Assert.Single(legacy.Calls);
        Assert.Single(newer.Calls);
        // Stub backends agree (both return the same suffix), so no mismatch.
        Assert.Empty(router.MismatchLog);
    }

    [Fact]
    public async Task More_specific_migration_takes_precedence_over_default()
    {
        var legacy = new LegacyBackend();
        var newer = new NewBackend();
        var router = new StranglerRouter(legacy, newer);

        // First migrate /users/ to mirror, then carve out /users/admin/ to legacy.
        router.Migrate("/users/", StranglerRouter.Route.New);
        router.Migrate("/users/admin/", StranglerRouter.Route.Legacy);

        await router.HandleAsync("/users/admin/list", default);
        await router.HandleAsync("/users/42", default);

        Assert.Single(legacy.Calls);
        Assert.Equal("/users/admin/list", legacy.Calls[0]);
        Assert.Single(newer.Calls);
        Assert.Equal("/users/42", newer.Calls[0]);
    }

    [Fact]
    public async Task Migrations_can_be_added_progressively_simulating_phased_cutover()
    {
        var legacy = new LegacyBackend();
        var newer = new NewBackend();
        var router = new StranglerRouter(legacy, newer);

        // Phase 1: nothing migrated.
        await router.HandleAsync("/api/x", default);
        Assert.Equal(1, legacy.Calls.Count);

        // Phase 2: /api/v2/ migrated.
        router.Migrate("/api/v2/", StranglerRouter.Route.New);
        await router.HandleAsync("/api/v2/x", default);
        Assert.Equal(1, newer.Calls.Count);

        // Phase 3: everything else mirrored to verify.
        router.Migrate("/", StranglerRouter.Route.Mirror);
        await router.HandleAsync("/api/x", default);
        Assert.Equal(2, legacy.Calls.Count);   // legacy hit again (mirrored)
        Assert.Equal(2, newer.Calls.Count);    // new hit too
    }
}
