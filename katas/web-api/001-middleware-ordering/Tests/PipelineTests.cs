using Solution;
using Xunit;

namespace Tests;

public class PipelineTests
{
    [Fact]
    public void Canonical_order_has_no_issues()
    {
        var issues = Pipeline.Validate(Pipeline.Canonical);
        Assert.Empty(issues);
    }

    [Fact]
    public void Detects_exception_handler_at_bottom()
    {
        var order = new[]
        {
            Middleware.HttpsRedirection,
            Middleware.StaticFiles,
            Middleware.Routing,
            Middleware.Authentication,
            Middleware.Authorization,
            Middleware.MapControllers,
            Middleware.ExceptionHandler
        };

        var issues = Pipeline.Validate(order);
        Assert.Contains(issues, i => i.Item == Middleware.ExceptionHandler);
    }

    [Fact]
    public void Detects_authorization_before_authentication()
    {
        var order = new[]
        {
            Middleware.ExceptionHandler,
            Middleware.Routing,
            Middleware.Authorization,
            Middleware.Authentication,
            Middleware.MapControllers
        };

        var issues = Pipeline.Validate(order);
        Assert.Contains(issues, i => i.Item == Middleware.Authorization);
    }

    [Fact]
    public void Detects_routing_after_authorization()
    {
        var order = new[]
        {
            Middleware.ExceptionHandler,
            Middleware.Authentication,
            Middleware.Authorization,
            Middleware.Routing,
            Middleware.MapControllers
        };

        var issues = Pipeline.Validate(order);
        Assert.Contains(issues, i => i.Item == Middleware.Routing);
    }

    [Fact]
    public void Detects_static_files_after_routing()
    {
        var order = new[]
        {
            Middleware.ExceptionHandler,
            Middleware.Routing,
            Middleware.StaticFiles,
            Middleware.Authentication,
            Middleware.Authorization,
            Middleware.MapControllers
        };

        var issues = Pipeline.Validate(order);
        Assert.Contains(issues, i => i.Item == Middleware.StaticFiles);
    }

    [Fact]
    public void Detects_middleware_after_terminal()
    {
        var order = new[]
        {
            Middleware.ExceptionHandler,
            Middleware.Routing,
            Middleware.Authentication,
            Middleware.Authorization,
            Middleware.MapControllers,
            Middleware.Cors
        };

        var issues = Pipeline.Validate(order);
        Assert.Contains(issues, i => i.Item == Middleware.MapControllers);
    }
}
