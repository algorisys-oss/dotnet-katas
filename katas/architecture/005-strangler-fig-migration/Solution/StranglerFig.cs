namespace Solution;

// The Strangler Fig pattern: a routing facade in front of legacy + new system.
// Over time, more routes are migrated from legacy to new; eventually legacy
// has zero traffic and can be retired.

public interface IBackend
{
    Task<string> HandleAsync(string path, CancellationToken ct);
}

public class LegacyBackend : IBackend
{
    public List<string> Calls { get; } = new();
    public Task<string> HandleAsync(string path, CancellationToken ct)
    {
        Calls.Add(path);
        return Task.FromResult($"legacy:{path}");
    }
}

public class NewBackend : IBackend
{
    public List<string> Calls { get; } = new();
    public Task<string> HandleAsync(string path, CancellationToken ct)
    {
        Calls.Add(path);
        return Task.FromResult($"new:{path}");
    }
}

// The strangler facade — routes to legacy or new based on configurable rules.
// Migration progresses by changing rules without touching consumers.
public class StranglerRouter
{
    private readonly LegacyBackend _legacy;
    private readonly NewBackend _new;

    // Migration policy: prefix-based, ordered. First match wins.
    private readonly List<(string Prefix, Route Target)> _routes = new();

    public StranglerRouter(LegacyBackend legacy, NewBackend @new)
    {
        _legacy = legacy;
        _new = @new;
    }

    public enum Route { Legacy, New, Mirror }

    public void Migrate(string prefix, Route target) =>
        _routes.Insert(0, (prefix, target));

    public async Task<string> HandleAsync(string path, CancellationToken ct)
    {
        var route = _routes.FirstOrDefault(r => path.StartsWith(r.Prefix)).Target;

        return route switch
        {
            Route.New => await _new.HandleAsync(path, ct),

            Route.Mirror => await MirrorAsync(path, ct),

            _ => await _legacy.HandleAsync(path, ct)        // default: legacy
        };
    }

    // Mirror mode: hit BOTH backends. Return legacy's result; compare new's
    // result asynchronously (logged for verification before flipping fully).
    private async Task<string> MirrorAsync(string path, CancellationToken ct)
    {
        var legacyTask = _legacy.HandleAsync(path, ct);
        var newTask = _new.HandleAsync(path, ct);

        var legacyResult = await legacyTask;
        try
        {
            var newResult = await newTask;
            // In production: log mismatch and emit a metric.
            if (!Equals(legacyResult.Substring(7), newResult.Substring(4)))
                MismatchLog.Add((path, legacyResult, newResult));
        }
        catch (Exception ex)
        {
            // New backend failed — legacy still serves the user. Log + alert.
            ErrorLog.Add((path, ex.Message));
        }

        return legacyResult;
    }

    public List<(string Path, string Legacy, string New)> MismatchLog { get; } = new();
    public List<(string Path, string Error)> ErrorLog { get; } = new();
}
