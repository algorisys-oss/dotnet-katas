namespace Solution;

public enum Middleware
{
    ExceptionHandler,
    HttpsRedirection,
    StaticFiles,
    Routing,
    Cors,
    ResponseCompression,
    Authentication,
    Authorization,
    MapControllers
}

public sealed record PipelineIssue(int Index, Middleware Item, string Reason);

public static class Pipeline
{
    public static readonly IReadOnlyList<Middleware> Canonical = new[]
    {
        Middleware.ExceptionHandler,
        Middleware.HttpsRedirection,
        Middleware.StaticFiles,
        Middleware.Routing,
        Middleware.Cors,
        Middleware.ResponseCompression,
        Middleware.Authentication,
        Middleware.Authorization,
        Middleware.MapControllers
    };

    public static IReadOnlyList<PipelineIssue> Validate(IReadOnlyList<Middleware> order)
    {
        var issues = new List<PipelineIssue>();
        int Ix(Middleware m)
        {
            for (int i = 0; i < order.Count; i++)
                if (order[i] == m) return i;
            return -1;
        }

        var exIdx = Ix(Middleware.ExceptionHandler);
        if (exIdx > 0)
            issues.Add(new PipelineIssue(exIdx, Middleware.ExceptionHandler,
                "ExceptionHandler must be the outermost middleware so it catches everything below."));

        var authNIdx = Ix(Middleware.Authentication);
        var authZIdx = Ix(Middleware.Authorization);
        if (authNIdx >= 0 && authZIdx >= 0 && authZIdx < authNIdx)
            issues.Add(new PipelineIssue(authZIdx, Middleware.Authorization,
                "Authorization must run AFTER Authentication; otherwise HttpContext.User is empty."));

        var routingIdx = Ix(Middleware.Routing);
        if (routingIdx >= 0 && authZIdx >= 0 && routingIdx > authZIdx)
            issues.Add(new PipelineIssue(routingIdx, Middleware.Routing,
                "Routing must run before Authorization so endpoint [Authorize] metadata is visible."));

        var staticIdx = Ix(Middleware.StaticFiles);
        if (staticIdx >= 0 && routingIdx >= 0 && staticIdx > routingIdx)
            issues.Add(new PipelineIssue(staticIdx, Middleware.StaticFiles,
                "StaticFiles should short-circuit before Routing to avoid per-asset pipeline cost."));

        var mapIdx = Ix(Middleware.MapControllers);
        if (mapIdx >= 0 && mapIdx != order.Count - 1)
            issues.Add(new PipelineIssue(mapIdx, Middleware.MapControllers,
                "MapControllers is terminal; nothing meaningful can run after it."));

        return issues;
    }
}
